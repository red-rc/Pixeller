using Avalonia;
using Pixeller.Models.Canvas;
using SkiaSharp;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Vector = System.Numerics.Vector;

namespace Pixeller.Rendering;

/// <summary>
/// Keeps an immutable Skia image for every tile of a layer. Each image carries a
/// border from the neighbouring source pixels so filtered sampling can read
/// across tile seams without a gap. A brush stroke rebuilds only the affected
/// tiles; the staging buffers are temporary, so the cache does not hold a second
/// full copy of the layer in addition to the images.
///
/// Downscaling also uses lazily built level images. Level <c>k</c> covers
/// <c>2^k x 2^k</c> source blocks; the filtered modes average them premultiplied,
/// while nearest keeps one pixel per block so its aliased look survives.
/// Skia's cubic sampler does not widen when minifying, so the cubic mode blends
/// two adjacent levels and uses a small unsharp pass on their images. That keeps
/// detail around 1:1 across zoom levels without evaluating a widening kernel on
/// every frame.
/// </summary>
internal sealed class SkiaLayerCache : IDisposable
{
    public const int TileSize = 512;

    /// <summary>Source pixels kept around a base tile for filtered sampling.</summary>
    public const int TileBorder = 4;

    /// <summary>
    /// Level pixels kept around a reduced tile so the resampling kernel never
    /// reaches past the tile edge. Matches the base tile border.
    /// </summary>
    public const int LevelBorder = 4;

    /// <summary>
    /// Deepest reduction: a reduced tile is still 2 pixels wide here. Keeps the
    /// level image detailed enough that the resampling kernel never needs a
    /// wider border, even for very large images.
    /// </summary>
    public const int MaxLevel = 8;

    private SKImage?[] _images = [];
    private PixelRect[] _imageBounds = [];
    private bool[] _opaque = [];
    private bool[] _opaqueKnown = [];
    private readonly Dictionary<(int Level, bool Nearest, bool Sharp), LevelState> _levelStates = [];
    private readonly List<SKImage> _retiredImages = [];
    private byte[]? _tileBuffer;
    private byte[]? _data;
    private int _width;
    private int _height;
    private int _columns;
    private int _rows;
    private int _generation;

    // Reduced tiles are built on the thread pool: building every visible tile
    // of a new level on the UI thread froze the canvas for ~150 ms on a large
    // layer stack. Until the build lands, the previous level keeps drawing.
    private LevelView _display;
    private bool _displayValid;
    private Task<LevelBuildResult>? _build;
    private List<PixelRect>? _buildDirty;

    // Every layer fills in at the same time, so a shared cap keeps the builds
    // from taking every core away from the UI and the compositor.
    private static readonly SemaphoreSlim BuildSlots = new(Math.Max(1, Environment.ProcessorCount / 2));

    // Level tiles a whole frame may still build on the drawing thread. The rest
    // of a fast zoom or pan comes from the background builder, with the base
    // tiles covering the holes for a frame or two.
    private static int _frameTokens;
    private static int _dirtyTokens;
    private static int _installTokens;

    // A zoom changes the scale every frame; building or switching a level costs
    // tens of milliseconds across the layer stack and makes the zoom stutter.
    // Both wait for a real pause, longer than the gap between wheel notches.
    private const long ScaleSettleMs = 80;
    private static long _scaleChangeTicks = Environment.TickCount64;
    private static double _lastScaleDevice = double.NaN;

    private bool _deferred;
    private LevelView _deferredView;
    private bool _installDeferred;

    // Levels are built ahead of the zoom and then moved into VRAM during idle,
    // so a level switch only samples textures that are already resident.
    private Task<PrefetchResult>? _prefetch;
    private int _prefetchLevel;
    private volatile bool _prefetchWanted;
    private long _lastRequestTicks;
    private bool _lastNearest;
    private bool _lastSharp;


    public static bool IsZooming => !IsScaleSettled;

    /// <summary>Pauses background level work while a batch import is running.</summary>
    public static volatile bool SuspendBuilds;

    private static long _lastPanTicks;
    private static bool IsPanning => Environment.TickCount64 - Volatile.Read(ref _lastPanTicks) < 150;

    public static void NotePanning() => Volatile.Write(ref _lastPanTicks, Environment.TickCount64);

    public static bool IsInteracting => !IsScaleSettled || IsPanning;

    public static void BeginFrame(int syncTiles)
    {
        _frameTokens = syncTiles;

        // Edits get their own budget: a stroke must reach the screen on the next
        // frame even when zoom fills of other layers would use up the shared one.
        _dirtyTokens = 8;

        // One level swap per frame uploads one layer's textures at a time. With
        // six layers that turns a single 70 ms upload stall into a smooth ramp.
        _installTokens = 1;
    }

    public static void NoteScale(double scaleDevice)
    {
        if (scaleDevice <= 0)
            return;

        var now = Environment.TickCount64;
        if (double.IsNaN(_lastScaleDevice) ||
            Math.Abs(Math.Log2(scaleDevice / _lastScaleDevice)) > 0.0015)
        {
            Volatile.Write(ref _scaleChangeTicks, now);
        }

        _lastScaleDevice = scaleDevice;
    }

    private static bool IsScaleSettled =>
        Environment.TickCount64 - Volatile.Read(ref _scaleChangeTicks) >= ScaleSettleMs;

    /// <summary>
    /// True while this cache still has level work queued or is waiting for the
    /// zoom to settle. The canvas uses it to keep rendering frames until the
    /// sharper level is on screen.
    /// </summary>
    public bool HasPendingWork => _build is not null || _deferred || _installDeferred ||
        _prefetch is not null || _prefetchWanted;

    /// <summary>Drops a stale deferred request; every frame re-raises it if needed.</summary>
    public void ClearDeferred() => _deferred = false;

    private static readonly ConditionalWeakTable<LayerModel, SkiaLayerCache> Live = new();

    /// <summary>Registers the cache of a visible layer so a copy can snapshot it.</summary>
    public static void Publish(LayerModel layer, SkiaLayerCache cache) => Live.AddOrUpdate(layer, cache);

    public static void Unpublish(LayerModel layer) => Live.Remove(layer);

    public static bool TryGetLive(LayerModel layer, out SkiaLayerCache cache)
    {
        if (Live.TryGetValue(layer, out var found))
        {
            cache = found;
            return true;
        }

        cache = null!;
        return false;
    }

    public int Width => _width;
    public int Height => _height;
    public int Columns => _columns;
    public int Rows => _rows;
    public SKImage?[] Images => _images;

    /// <summary>
    /// True for a base tile whose pixels all have full alpha. A higher layer with
    /// such a tile hides everything below it, so those tiles are not drawn at all.
    /// </summary>
    public bool[] OpaqueTiles => _opaque;

    public bool HasDisplay => _displayValid;

    /// <summary>
    /// Picks the finest reduction level that is still at least as detailed as the
    /// destination. <paramref name="scale"/> is destination pixels per source
    /// pixel, so the level image is never stretched, only scaled down further.
    /// </summary>
    public static int GetLevelForScale(double scale)
    {
        if (scale <= 0 || scale >= 1)
            return 0;

        return Math.Clamp((int)Math.Floor(Math.Log2(1 / scale)), 0, MaxLevel);
    }

    public bool Ensure(LayerModel layer)
    {
        if (_width != layer.Width || _height != layer.Height)
            Rebuild(layer);

        var full = !ReferenceEquals(_data, layer.Data) || _images.Length == 0;

        if (full)
        {
            InvalidateBase(layer);
            _prefetchLevel = 1;
            _prefetchWanted = true;
        }

        return full;
    }

    public void Update(LayerModel layer, PixelRect rect)
    {
        if (layer.Width <= 0 || layer.Height <= 0)
            return;

        if (_width != layer.Width || _height != layer.Height)
            Rebuild(layer);

        var data = layer.Data;
        if (data.Length < (long)layer.Width * layer.Height * 4)
            return;

        var left = Math.Clamp(rect.X, 0, layer.Width);
        var top = Math.Clamp(rect.Y, 0, layer.Height);
        var right = Math.Clamp(rect.Right, 0, layer.Width);
        var bottom = Math.Clamp(rect.Bottom, 0, layer.Height);
        if (right <= left || bottom <= top)
            return;

        var tileX0 = Math.Max(0, (left - TileBorder) / TileSize);
        var tileX1 = Math.Min(_columns - 1, (right + TileBorder - 1) / TileSize);
        var tileY0 = Math.Max(0, (top - TileBorder) / TileSize);
        var tileY1 = Math.Min(_rows - 1, (bottom + TileBorder - 1) / TileSize);

        for (var tileY = tileY0; tileY <= tileY1; tileY++)
        {
            for (var tileX = tileX0; tileX <= tileX1; tileX++)
            {
                var index = tileY * _columns + tileX;
                var imageBounds = _imageBounds[index];
                if (imageBounds.Width <= 0 || imageBounds.Height <= 0)
                    continue;

                BuildBaseTile(layer, index);
            }
        }

        InvalidateLevels(left, top, right, bottom);
        RecordBuildDirty(left, top, right, bottom);
        _data = data;
    }

    /// <summary>
    /// Remembers the source area that changed while a background build is
    /// running, so the build result is not treated as fresh for those tiles.
    /// </summary>
    private void RecordBuildDirty(int left, int top, int right, int bottom)
    {
        if (_build is null || right <= left || bottom <= top)
            return;

        (_buildDirty ??= []).Add(new PixelRect(left, top, right - left, bottom - top));
    }

    private bool IntersectsDirty(int level, int index, List<PixelRect>? dirty)
    {
        if (dirty is null || dirty.Count == 0)
            return false;

        var margin = LevelBorder << level;
        var tileX = index % _columns;
        var tileY = index / _columns;
        var left = tileX * TileSize - margin;
        var top = tileY * TileSize - margin;
        var right = Math.Min(_width, (tileX + 1) * TileSize) + margin;
        var bottom = Math.Min(_height, (tileY + 1) * TileSize) + margin;

        foreach (var rect in dirty)
        {
            if (rect.X < right && rect.Right > left && rect.Y < bottom && rect.Bottom > top)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Builds the reduced images that the current view needs, but only when the
    /// frame's shared budget can take all of them. A level change or a gap larger
    /// than the budget is left to the background build, so a fast zoom never
    /// blocks a frame on the visible range.
    /// </summary>
    public bool EnsureLevelTiles(
        LayerModel layer,
        int level,
        bool nearest,
        bool sharp,
        int tileX0,
        int tileX1,
        int tileY0,
        int tileY1,
        bool dirtyOnly)
    {
        if (level <= 0 || _columns == 0 || _rows == 0 || tileX1 < tileX0 || tileY1 < tileY0)
            return false;

        tileX0 = Math.Max(0, tileX0);
        tileX1 = Math.Min(_columns - 1, tileX1);
        tileY0 = Math.Max(0, tileY0);
        tileY1 = Math.Min(_rows - 1, tileY1);
        if (tileX1 < tileX0 || tileY1 < tileY0)
            return false;

        var state = GetLevelState(level, nearest, sharp);
        var images = state.Images;
        var pending = CollectPending(state, tileX0, tileX1, tileY0, tileY1, dirtyOnly);
        if (pending is null)
            return false;

        var tokens = dirtyOnly ? _dirtyTokens : _frameTokens;
        if (pending.Count > tokens)
            return true;

        if (dirtyOnly)
            _dirtyTokens -= pending.Count;
        else
            _frameTokens -= pending.Count;

        var count = pending.Count;
        var built = new SKImage?[count];
        var data = layer.Data;
        var width = layer.Width;
        var height = layer.Height;
        var columns = _columns;

        if (count == 1)
        {
            built[0] = CreateLevelImage(data, width, height, columns, level, nearest, sharp, pending[0]);
        }
        else
        {
            Parallel.For(0, count, i =>
                built[i] = CreateLevelImage(data, width, height, columns, level, nearest, sharp, pending[i]));
        }

        // Replacing an image retires the old one, which a queued draw operation
        // from the previous frame may still be sampling.
        for (var i = 0; i < count; i++)
        {
            var index = pending[i];
            var image = built[i];
            if (image is not null)
            {
                if (images[index] is SKImage previous)
                    _retiredImages.Add(previous);

                images[index] = image;
            }

            state.Dirty[index] = false;
        }

        return false;
    }

    private List<int>? CollectPending(LevelState state, int tileX0, int tileX1, int tileY0, int tileY1, bool dirtyOnly = false)
    {
        List<int>? pending = null;
        for (var tileY = tileY0; tileY <= tileY1; tileY++)
        {
            for (var tileX = tileX0; tileX <= tileX1; tileX++)
            {
                var index = tileY * _columns + tileX;
                var include = dirtyOnly
                    ? state.Images[index] is not null && state.Dirty[index]
                    : state.Images[index] is null || state.Dirty[index];
                if (include)
                    (pending ??= []).Add(index);
            }
        }

        return pending;
    }

    /// <summary>
    /// The reduced-image state a frame must draw. Returned by
    /// <see cref="RequestLevel"/>, because the fallback pair may differ from the
    /// one the view asked for while a background build is still running.
    /// <see cref="Level"/> is the fine level, <see cref="CoarseLevel"/> the
    /// neighbouring coarser one the renderer blends towards.
    /// </summary>
    public readonly record struct LevelView(int Level, int CoarseLevel, bool Nearest, bool Sharp)
    {
        public static LevelView Base(bool nearest, bool sharp) => new(0, 0, nearest, sharp);
    }

    /// <summary>
    /// Picks the tile pair that should be drawn this frame. A pair change starts a
    /// background build and keeps the currently displayable pair on screen, so a
    /// zoom never stalls the UI thread. Level 0 means the base tiles.
    /// </summary>
    public LevelView RequestLevel(
        LayerModel layer,
        int level,
        int coarseLevel,
        bool nearest,
        bool sharp,
        int tileX0,
        int tileX1,
        int tileY0,
        int tileY1)
    {
        HarvestBuild();

        Volatile.Write(ref _lastRequestTicks, Environment.TickCount64);
        _lastNearest = nearest;
        _lastSharp = sharp;

        if (_installDeferred && IsScaleSettled)
            ApplyDisplay(_deferredView);

        PumpPrefetch(layer, nearest, sharp);

        if (level <= 0 || _columns == 0 || _rows == 0)
        {
            _deferred = false;
            return LevelView.Base(nearest, sharp);
        }

        coarseLevel = Math.Clamp(coarseLevel, level, MaxLevel);
        var view = new LevelView(level, coarseLevel, nearest, sharp);

        if (_displayValid && _display == view)
        {
            _deferred = false;

            // Edits first, with their own budget: they must reach the screen on
            // the next frame even when the zoom fills of other layers are hungry.
            RebuildDirtyTiles(layer, view, tileX0, tileX1, tileY0, tileY1);

            var buildRunning = _build is not null;
            var missing = false;
            if (!buildRunning)
            {
                missing = EnsureLevelTiles(layer, level, nearest, sharp, tileX0, tileX1, tileY0, tileY1, dirtyOnly: false);
                if (coarseLevel > level)
                {
                    missing |= EnsureLevelTiles(layer, coarseLevel, nearest, sharp, tileX0, tileX1, tileY0, tileY1, dirtyOnly: false);
                }
            }

            if (!buildRunning && missing)
            {
                if (IsScaleSettled)
                {
                    StartBuild(layer, view, tileX0, tileX1, tileY0, tileY1);
                }
                else
                {
                    // Finishing the level mid-zoom would compete with the very
                    // frames the zoom is waiting for; continue after the pause.
                    _deferred = true;
                }
            }

            return _display;
        }

        if (IsScaleSettled || !_displayValid)
            StartBuild(layer, view, tileX0, tileX1, tileY0, tileY1);
        else
            _deferred = true;

        // Whichever pair is on screen right now (the new one after a quick
        // switch, or the old fallback) must show the latest edits immediately.
        if (_displayValid)
            RebuildDirtyTiles(layer, _display, tileX0, tileX1, tileY0, tileY1);

        // The old pair still covers the view, so it is drawn until the new one
        // is ready. Only sharpness is temporary; no base textures are uploaded.
        return _displayValid ? _display : LevelView.Base(nearest, sharp);
    }

    private void RebuildDirtyTiles(
        LayerModel layer,
        LevelView view,
        int tileX0,
        int tileX1,
        int tileY0,
        int tileY1)
    {
        EnsureLevelTiles(layer, view.Level, view.Nearest, view.Sharp, tileX0, tileX1, tileY0, tileY1, dirtyOnly: true);
        if (view.CoarseLevel > view.Level)
        {
            EnsureLevelTiles(layer, view.CoarseLevel, view.Nearest, view.Sharp, tileX0, tileX1, tileY0, tileY1, dirtyOnly: true);
        }
    }

    /// <summary>
    /// Installs a finished background build. Must run on the thread that owns the
    /// cache, since that is also the thread that reads the images for a frame.
    /// </summary>
    private void HarvestBuild()
    {
        var task = _build;
        if (task is null || !task.IsCompleted)
            return;

        _build = null;
        var dirty = _buildDirty;
        _buildDirty = null;

        LevelBuildResult result;
        try
        {
            result = task.Result;
        }
        catch
        {
            return;
        }

        if (result.Generation != _generation)
        {
            DisposeTiles(result);
            return;
        }

        InstallTiles(result.View.Level, result.View.Nearest, result.View.Sharp, result.Tiles, dirty);
        if (result.View.CoarseLevel > result.View.Level)
        {
            InstallTiles(result.View.CoarseLevel, result.View.Nearest, result.View.Sharp, result.CoarseTiles, dirty);
        }

        if (result.Complete)
        {
            ApplyDisplay(result.View);
        }
        else
        {
            // A zoom interrupted the build; the installed tiles are kept and the
            // rest is built after the scale settles again.
            _deferred = true;
        }
    }

    /// <summary>
    /// Switches the displayed pair. The switch makes the next frame upload the new
    /// level's textures, which is a visible hitch for a large layer stack, so it
    /// waits until a zoom stops moving; the old pair keeps drawing until then.
    /// </summary>
    private void ApplyDisplay(LevelView view)
    {
        if (_displayValid && (!IsScaleSettled || _installTokens <= 0))
        {
            _deferredView = view;
            _installDeferred = true;
            return;
        }

        if (_displayValid)
            _installTokens--;

        _display = view;
        _displayValid = true;
        _installDeferred = false;
    }

    private void InstallTiles(
        int level,
        bool nearest,
        bool sharp,
        (int Index, SKImage? Image)[] tiles,
        List<PixelRect>? dirty)
    {
        var state = GetLevelState(level, nearest, sharp);

        foreach (var (index, image) in tiles)
        {
            if (image is null)
                continue;

            if (state.Images[index] is SKImage previous)
                _retiredImages.Add(previous);

            state.Images[index] = image;

            // An edit made while this tile was in flight means the built pixels
            // can be stale. Keep it dirty so it is rebuilt right away.
            state.Dirty[index] = IntersectsDirty(level, index, dirty);
        }
    }

    private void StartBuild(
        LayerModel layer,
        LevelView view,
        int tileX0,
        int tileX1,
        int tileY0,
        int tileY1)
    {
        if (_build is not null || SuspendBuilds)
            return;

        _deferred = false;

        // A small margin means a short pan does not need a new build.
        const int margin = 2;
        tileX0 = Math.Max(0, tileX0 - margin);
        tileX1 = Math.Min(_columns - 1, tileX1 + margin);
        tileY0 = Math.Max(0, tileY0 - margin);
        tileY1 = Math.Min(_rows - 1, tileY1 + margin);
        if (tileX1 < tileX0 || tileY1 < tileY0)
            return;

        var finePending = CollectPending(
            GetLevelState(view.Level, view.Nearest, view.Sharp),
            tileX0, tileX1, tileY0, tileY1);
        var coarsePending = view.CoarseLevel > view.Level
            ? CollectPending(
                GetLevelState(view.CoarseLevel, view.Nearest, view.Sharp),
                tileX0, tileX1, tileY0, tileY1)
            : null;

        if (finePending is null && coarsePending is null)
        {
            ApplyDisplay(view);
            return;
        }

        var fineIndices = finePending?.ToArray() ?? [];
        var coarseIndices = coarsePending?.ToArray() ?? [];
        var data = layer.Data;
        var width = layer.Width;
        var height = layer.Height;
        var columns = _columns;
        var generation = _generation;
        var fineLevel = view.Level;
        var coarseLevel = view.CoarseLevel;
        var nearest = view.Nearest;
        var sharp = view.Sharp;

        _buildDirty = null;
        _build = Task.Run(async () =>
        {
            // Both levels are reduced from the same source blocks; building them
            // in one pass keeps a level change to a single background task.
            await BuildSlots.WaitAsync().ConfigureAwait(false);
            try
            {
                var fineTiles = new List<(int Index, SKImage? Image)>(fineIndices.Length);
                var coarseTiles = new List<(int Index, SKImage? Image)>(coarseIndices.Length);
                var complete = true;

                // A zoom restarted while this build runs; stop before the CPU work
                // steals frames from the interaction. The built tiles are kept.
                foreach (var index in fineIndices)
                {
                    if (!IsScaleSettled)
                    {
                        complete = false;
                        break;
                    }

                    fineTiles.Add((index, CreateLevelImage(data, width, height, columns, fineLevel, nearest, sharp, index)));
                }

                if (complete)
                {
                    foreach (var index in coarseIndices)
                    {
                        if (!IsScaleSettled)
                        {
                            complete = false;
                            break;
                        }

                        coarseTiles.Add((index, CreateLevelImage(data, width, height, columns, coarseLevel, nearest, sharp, index)));
                    }
                }

                return new LevelBuildResult(generation, view, fineTiles.ToArray(), coarseTiles.ToArray(), complete);
            }
            finally
            {
                BuildSlots.Release();
            }
        });
    }

    private static void Retire(SKImage? image)
    {
        if (image is not null)
            ImageRefs.Release(image);
    }

    private static void DisposeTiles(LevelBuildResult result)
    {
        foreach (var (_, image) in result.Tiles)
            Retire(image);

        foreach (var (_, image) in result.CoarseTiles)
            Retire(image);
    }

    private readonly record struct LevelBuildResult(
        int Generation,
        LevelView View,
        (int Index, SKImage? Image)[] Tiles,
        (int Index, SKImage? Image)[] CoarseTiles,
        bool Complete);

    /// <summary>
    /// Creates the cache of a duplicated layer. Every tile and level image is
    /// shared with the source (reference counted), so a copy costs nothing to
    /// build; the first edit rebuilds only the affected tiles in the copy.
    /// </summary>
    public static SkiaLayerCache Fork(SkiaLayerCache source, LayerModel layer)
    {
        var cache = new SkiaLayerCache
        {
            _width = source._width,
            _height = source._height,
            _columns = source._columns,
            _rows = source._rows,
            _data = layer.Data,
            _display = source._display,
            _displayValid = source._displayValid,
            _imageBounds = (PixelRect[])source._imageBounds.Clone(),
            _images = (SKImage?[])source._images.Clone(),
            _opaque = (bool[])source._opaque.Clone(),
            _opaqueKnown = (bool[])source._opaqueKnown.Clone(),
            _prefetchLevel = 1,
            _prefetchWanted = true,
        };

        foreach (var image in cache._images)
        {
            if (image is not null)
                ImageRefs.Add(image);
        }

        foreach (var (key, state) in source._levelStates)
        {
            var copy = new LevelState(state.Images.Length);
            Array.Copy(state.Images, copy.Images, state.Images.Length);
            Array.Copy(state.Dirty, copy.Dirty, state.Dirty.Length);
            cache._levelStates[key] = copy;

            foreach (var image in copy.Images)
            {
                if (image is not null)
                    ImageRefs.Add(image);
            }
        }

        return cache;
    }

    public SKImage?[] GetLevelImages(int level, bool nearest, bool sharp) =>
        GetLevelState(level, nearest, sharp).Images;

    private LevelState GetLevelState(int level, bool nearest, bool sharp)
    {
        if (!_levelStates.TryGetValue((level, nearest, sharp), out var state))
        {
            state = new LevelState(_images.Length);
            _levelStates[(level, nearest, sharp)] = state;
        }

        return state;
    }

    /// <summary>
    /// Releases images replaced during the previous frame. The custom draw
    /// operation from that frame may still be queued in the compositor.
    /// </summary>
    public void ReleaseRetiredImages()
    {
        foreach (var image in _retiredImages)
            Retire(image);

        _retiredImages.Clear();
    }

    /// <summary>
    /// Builds the remaining levels ahead of a zoom, one level at a time, so a
    /// switch only has to sample textures that are already resident. Runs while
    /// the view is idle and stops as soon as the zoom moves again.
    /// </summary>
    private void PumpPrefetch(LayerModel layer, bool nearest, bool sharp)
    {
        if (_columns == 0 || _rows == 0)
            return;

        if (_prefetch is not null)
        {
            if (!_prefetch.IsCompleted)
                return;

            var task = _prefetch;
            _prefetch = null;

            PrefetchResult result;
            try
            {
                result = task.Result;
            }
            catch
            {
                return;
            }

            if (result.Generation != _generation)
            {
                foreach (var (_, image) in result.Tiles)
                    Retire(image);

                return;
            }

            var state = GetLevelState(result.Level, result.Nearest, result.Sharp);
            foreach (var (index, image) in result.Tiles)
            {
                if (image is null)
                    continue;

                if (state.Images[index] is SKImage previous)
                    _retiredImages.Add(previous);

                state.Images[index] = image;
                state.Dirty[index] = false;
            }

            if (result.Complete)
                _prefetchLevel++;
        }

        if (!_prefetchWanted)
            return;

        while (_prefetchLevel <= MaxLevel && AllLevelTilesPresent(_prefetchLevel, nearest, sharp))
            _prefetchLevel++;

        if (_prefetchLevel > MaxLevel)
        {
            _prefetchWanted = false;
            return;
        }

        if (_build is not null || SuspendBuilds || !IsScaleSettled || IsPanning)
            return;

        StartPrefetch(layer, nearest, sharp);
    }

    private void StartPrefetch(LayerModel layer, bool nearest, bool sharp)
    {
        var level = _prefetchLevel;
        var state = GetLevelState(level, nearest, sharp);
        var pending = CollectPending(state, 0, _columns - 1, 0, _rows - 1);
        if (pending is null)
        {
            _prefetchLevel++;
            return;
        }

        var indices = pending.ToArray();
        var data = layer.Data;
        var width = layer.Width;
        var height = layer.Height;
        var columns = _columns;
        var generation = _generation;

        _prefetch = Task.Run(async () =>
        {
            await BuildSlots.WaitAsync().ConfigureAwait(false);
            try
            {
                var tiles = new List<(int Index, SKImage? Image)>(indices.Length);
                var complete = true;

                foreach (var index in indices)
                {
                    // Stop when the view zoomed, the layer is no longer requested
                    // (covered or hidden), or the interpolation mode changed.
                    if (!_prefetchWanted ||
                        !IsScaleSettled ||
                        nearest != _lastNearest ||
                        sharp != _lastSharp ||
                        Environment.TickCount64 - Volatile.Read(ref _lastRequestTicks) > 500)
                    {
                        complete = false;
                        break;
                    }

                    tiles.Add((index, CreateLevelImage(data, width, height, columns, level, nearest, sharp, index)));
                }

                return new PrefetchResult(generation, level, nearest, sharp, tiles.ToArray(), complete);
            }
            finally
            {
                BuildSlots.Release();
            }
        });
    }

    /// <summary>Stops prefetching: the layer is covered or no longer visible.</summary>
    public void CancelPrefetch() => _prefetchWanted = false;

    private bool AllLevelTilesPresent(int level, bool nearest, bool sharp)
    {
        var images = GetLevelState(level, nearest, sharp).Images;
        for (var i = 0; i < images.Length; i++)
        {
            if (images[i] is null)
                return false;
        }

        return true;
    }

    private readonly record struct PrefetchResult(
        int Generation,
        int Level,
        bool Nearest,
        bool Sharp,
        (int Index, SKImage? Image)[] Tiles,
        bool Complete);

    private void InvalidateBase(LayerModel layer)
    {
        var data = layer.Data;
        if (data.Length < (long)layer.Width * layer.Height * 4)
            return;

        for (var i = 0; i < _images.Length; i++)
        {
            if (_images[i] is SKImage image)
                Retire(image);

            _images[i] = null;
            _opaque[i] = false;
            _opaqueKnown[i] = false;
        }

        _data = data;
        InvalidateLevels(0, 0, _width, _height);
        RecordBuildDirty(0, 0, _width, _height);
    }

    /// <summary>
    /// Builds missing base tiles of the visible range on demand. A full build on
    /// open cost one 48 MB copy per layer; now a layer only pays for what it shows.
    /// </summary>
    public int EnsureBaseTiles(LayerModel layer, int tileX0, int tileX1, int tileY0, int tileY1, int budget)
    {
        if (_columns == 0 || _rows == 0 || budget <= 0 || tileX1 < tileX0 || tileY1 < tileY0)
            return 0;

        tileX0 = Math.Max(0, tileX0);
        tileX1 = Math.Min(_columns - 1, tileX1);
        tileY0 = Math.Max(0, tileY0);
        tileY1 = Math.Min(_rows - 1, tileY1);
        if (tileX1 < tileX0 || tileY1 < tileY0)
            return 0;

        var built = 0;
        for (var tileY = tileY0; tileY <= tileY1; tileY++)
        {
            for (var tileX = tileX0; tileX <= tileX1; tileX++)
            {
                var index = tileY * _columns + tileX;
                if (_images[index] is not null)
                    continue;

                if (built >= budget)
                    return built;

                BuildBaseTile(layer, index);
                built++;
            }
        }

        return built;
    }

    private void BuildBaseTile(LayerModel layer, int index)
    {
        var imageBounds = _imageBounds[index];
        if (imageBounds.Width <= 0 || imageBounds.Height <= 0)
            return;

        var pixels = GetTilePixels(layer.Data, layer.Width, imageBounds, out var opaque);
        var info = new SKImageInfo(
            imageBounds.Width,
            imageBounds.Height,
            SKColorType.Bgra8888,
            SKAlphaType.Premul);
        var image = SKImage.FromPixelCopy(info, pixels, imageBounds.Width * 4);
        ImageRefs.Add(image);

        if (_images[index] is SKImage previous)
            _retiredImages.Add(previous);

        _images[index] = image;
        _opaque[index] = opaque;
        _opaqueKnown[index] = true;
    }

    /// <summary>
    /// Opacity of a base tile, read from the layer data when the tile has not been
    /// built yet. Occlusion culling needs it before any tile image exists.
    /// </summary>
    public bool IsTileOpaque(LayerModel layer, int index)
    {
        if (_opaqueKnown[index])
            return _opaque[index];

        _opaqueKnown[index] = true;
        _opaque[index] = ComputeOpaque(layer, index);
        return _opaque[index];
    }

    private bool ComputeOpaque(LayerModel layer, int index)
    {
        if (_columns == 0)
            return false;

        var tileX = index % _columns;
        var tileY = index / _columns;
        var left = tileX * TileSize;
        var top = tileY * TileSize;
        var right = Math.Min(layer.Width, left + TileSize);
        var bottom = Math.Min(layer.Height, top + TileSize);
        var data = layer.Data;
        if (data.Length < (long)layer.Width * layer.Height * 4)
            return false;

        var rowBytes = (right - left) * 4;
        var mask = new Vector<uint>(0xFF000000);
        var opaque = new Vector<uint>(0xFF000000);
        var lanes = Vector<uint>.Count;

        for (var y = top; y < bottom; y++)
        {
            var rowStart = (y * layer.Width + left) * 4;
            var pixels = MemoryMarshal.Cast<byte, uint>(data.AsSpan(rowStart, rowBytes));
            var i = 0;

            if (Vector.IsHardwareAccelerated)
            {
                for (; i <= pixels.Length - lanes; i += lanes)
                {
                    var value = new Vector<uint>(pixels.Slice(i, lanes)) & mask;
                    if (!Vector.EqualsAll(value, opaque))
                        return false;
                }
            }

            for (; i < pixels.Length; i++)
            {
                if ((pixels[i] & 0xFF000000) != 0xFF000000)
                    return false;
            }
        }

        return true;
    }

    private ReadOnlySpan<byte> GetTilePixels(byte[] data, int strideW, PixelRect bounds, out bool opaque)
    {
        opaque = true;
        var length = bounds.Width * bounds.Height * 4;
        if (_tileBuffer is null || _tileBuffer.Length < length)
            _tileBuffer = new byte[length];

        var dst = _tileBuffer.AsSpan(0, length);
        var rowBytes = bounds.Width * 4;

        for (var y = 0; y < bounds.Height; y++)
        {
            var srcOffset = ((bounds.Y + y) * strideW + bounds.X) * 4;
            data.AsSpan(srcOffset, rowBytes).CopyTo(dst.Slice(y * rowBytes, rowBytes));
        }

        // The shaders sample the tile directly, and SkSL child shaders do not
        // premultiply unfiltered images, so the tile has to be stored premultiplied.
        for (var i = 0; i < length; i += 4)
        {
            var alpha = dst[i + 3];
            if (alpha == 255)
                continue;

            opaque = false;
            if (alpha == 0)
            {
                dst[i] = 0;
                dst[i + 1] = 0;
                dst[i + 2] = 0;
                continue;
            }

            dst[i] = (byte)((dst[i] * alpha + 127) / 255);
            dst[i + 1] = (byte)((dst[i + 1] * alpha + 127) / 255);
            dst[i + 2] = (byte)((dst[i + 2] * alpha + 127) / 255);
        }

        return dst;
    }

    /// <summary>
    /// Builds one reduced tile. Every destination pixel is the exact area average
    /// of the source block it covers. Colours are averaged premultiplied so hard
    /// alpha edges do not bleed dark halos into the reduced image. The sharp
    /// variant adds a small unsharp pass for the cubic mode, which displays level
    /// texels at about 1:1 and would otherwise look as soft as a plain mipmap.
    /// </summary>
    private static SKImage? CreateLevelImage(
        byte[] data,
        int width,
        int height,
        int columns,
        int level,
        bool nearest,
        bool sharp,
        int index)
    {
        if (width <= 0 || height <= 0 || data.Length < (long)width * height * 4)
            return null;

        var block = 1 << level;
        var nominal = TileSize >> level;
        var levelW = Math.Max(1, (width + block - 1) >> level);
        var levelH = Math.Max(1, (height + block - 1) >> level);

        var levelX0 = index % columns * nominal;
        var levelY0 = index / columns * nominal;
        var levelX1 = Math.Min(levelW, levelX0 + nominal);
        var levelY1 = Math.Min(levelH, levelY0 + nominal);
        if (levelX1 <= levelX0 || levelY1 <= levelY0)
            return null;

        var x0 = Math.Max(0, levelX0 - LevelBorder);
        var y0 = Math.Max(0, levelY0 - LevelBorder);
        var x1 = Math.Min(levelW, levelX1 + LevelBorder);
        var y1 = Math.Min(levelH, levelY1 + LevelBorder);
        var imageW = x1 - x0;
        var imageH = y1 - y0;
        var length = imageW * imageH * 4;

        var pixels = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            if (nearest)
            {
                // Nearest keeps the aliased look of the base image, it only
                // decimates it so far fewer texels have to reach the GPU.
                BuildLevelNearest(data, width, height, level, x0, y0, x1, y1, imageW, pixels);
            }
            // The band loop reads whole source rows, so it needs the blocks to be
            // fully inside the image. Edge tiles keep the per-block path.
            else if ((x1 << level) <= width && (y1 << level) <= height)
                BuildLevelBands(data, width, height, level, x0, y0, x1, y1, imageW, pixels);
            else
                BuildLevelBlocks(data, width, height, level, x0, y0, x1, y1, imageW, pixels);

            if (sharp && !nearest)
            {
                var sharpened = ArrayPool<byte>.Shared.Rent(length);
                try
                {
                    SharpenLevel(pixels, sharpened, imageW, imageH);
                    return CreateImage(sharpened, imageW, imageH);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(sharpened);
                }
            }

            return CreateImage(pixels, imageW, imageH);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(pixels);
        }
    }

    private static SKImage CreateImage(byte[] pixels, int imageW, int imageH)
    {
        var info = new SKImageInfo(imageW, imageH, SKColorType.Bgra8888, SKAlphaType.Premul);
        var image = SKImage.FromPixelCopy(info, pixels.AsSpan(0, imageW * imageH * 4), imageW * 4);
        ImageRefs.Add(image);
        return image;
    }

    /// <summary>
    /// Adds back the edge contrast that the block average removes. The weights are
    /// a separable 3x3 unsharp mask (centre 78/64, sides -7/64). Alpha is sharpened
    /// together with the premultiplied colour, otherwise a colour-only overshoot
    /// leaves a dark fringe along semi-transparent silhouettes. The outermost
    /// border pixels used by the sampler still see real neighbours, because
    /// <see cref="LevelBorder"/> exceeds the mask radius plus the cubic tap reach.
    /// </summary>
    private static void SharpenLevel(byte[] src, byte[] dst, int width, int height)
    {
        const int centerWeight = 78;
        const int sideWeight = -7;
        const int center = centerWeight * centerWeight;
        const int edge = centerWeight * sideWeight;
        const int corner = sideWeight * sideWeight;

        var stride = width * 4;
        for (var y = 0; y < height; y++)
        {
            var up = (y > 0 ? y - 1 : 0) * stride;
            var row = y * stride;
            var down = (y < height - 1 ? y + 1 : height - 1) * stride;

            for (var x = 0; x < width; x++)
            {
                var left = x > 0 ? x - 1 : 0;
                var right = x < width - 1 ? x + 1 : width - 1;
                var i = row + x * 4;

                for (var c = 0; c < 4; c++)
                {
                    var sum = center * src[i + c]
                        + edge * (src[row + left * 4 + c] + src[row + right * 4 + c] +
                                  src[up + x * 4 + c] + src[down + x * 4 + c])
                        + corner * (src[up + left * 4 + c] + src[up + right * 4 + c] +
                                    src[down + left * 4 + c] + src[down + right * 4 + c]);

                    dst[i + c] = (byte)Math.Clamp((sum + 2048) >> 12, 0, 255);
                }

                var alpha = dst[i + 3];
                if (dst[i] > alpha || dst[i + 1] > alpha || dst[i + 2] > alpha)
                {
                    dst[i] = Math.Min(dst[i], alpha);
                    dst[i + 1] = Math.Min(dst[i + 1], alpha);
                    dst[i + 2] = Math.Min(dst[i + 2], alpha);
                }
            }
        }
    }

    /// <summary>
    /// Builds a reduced tile by taking one pixel per block. Used for nearest
    /// sampling, which must keep the aliased look of the full-size image.
    /// </summary>
    private static void BuildLevelNearest(
        byte[] data,
        int width,
        int height,
        int level,
        int x0,
        int y0,
        int x1,
        int y1,
        int imageW,
        byte[] dst)
    {
        var dstOffset = 0;
        for (var levelY = y0; levelY < y1; levelY++)
        {
            var srcRow = Math.Min(height - 1, levelY << level) * width * 4;
            for (var levelX = x0; levelX < x1; levelX++)
            {
                var srcIdx = srcRow + Math.Min(width - 1, levelX << level) * 4;
                var alpha = data[srcIdx + 3];

                if (alpha == 255)
                {
                    dst[dstOffset] = data[srcIdx];
                    dst[dstOffset + 1] = data[srcIdx + 1];
                    dst[dstOffset + 2] = data[srcIdx + 2];
                    dst[dstOffset + 3] = 255;
                }
                else if (alpha == 0)
                {
                    dst[dstOffset] = 0;
                    dst[dstOffset + 1] = 0;
                    dst[dstOffset + 2] = 0;
                    dst[dstOffset + 3] = 0;
                }
                else
                {
                    dst[dstOffset] = (byte)((data[srcIdx] * alpha + 127) / 255);
                    dst[dstOffset + 1] = (byte)((data[srcIdx + 1] * alpha + 127) / 255);
                    dst[dstOffset + 2] = (byte)((data[srcIdx + 2] * alpha + 127) / 255);
                    dst[dstOffset + 3] = alpha;
                }

                dstOffset += 4;
            }
        }
    }

    /// <summary>
    /// Builds an interior tile a band at a time: the rows of the band are summed
    /// with SIMD, then every block is folded horizontally. Fully opaque blocks are
    /// exact with the plain sum; the rare block that holds transparency falls back
    /// to the alpha weighted average.
    /// </summary>
    private static void BuildLevelBands(
        byte[] data,
        int width,
        int height,
        int level,
        int x0,
        int y0,
        int x1,
        int y1,
        int imageW,
        byte[] dst)
    {
        var block = 1 << level;
        var bandPixels = x1 - x0;
        var bandLength = bandPixels * block * 4;
        var srcX = x0 << level;
        var count = block * block;
        var accum = ArrayPool<int>.Shared.Rent(bandLength);
        try
        {
            for (var levelY = y0; levelY < y1; levelY++)
            {
                var srcY0 = levelY << level;
                Array.Clear(accum, 0, bandLength);

                for (var y = srcY0; y < srcY0 + block; y++)
                    AccumulateRow(accum, data.AsSpan((y * width + srcX) * 4, bandLength));

                var dstOffset = (levelY - y0) * imageW * 4;
                for (var levelX = x0; levelX < x1; levelX++)
                {
                    var offset = (levelX - x0) * block * 4;
                    var sumB = 0;
                    var sumG = 0;
                    var sumR = 0;
                    var sumA = 0;
                    for (var i = 0; i < block; i++)
                    {
                        sumB += accum[offset + i * 4];
                        sumG += accum[offset + i * 4 + 1];
                        sumR += accum[offset + i * 4 + 2];
                        sumA += accum[offset + i * 4 + 3];
                    }

                    if (sumA == count * 255)
                    {
                        dst[dstOffset] = (byte)((sumB + count / 2) / count);
                        dst[dstOffset + 1] = (byte)((sumG + count / 2) / count);
                        dst[dstOffset + 2] = (byte)((sumR + count / 2) / count);
                        dst[dstOffset + 3] = 255;
                    }
                    else if (sumA == 0)
                    {
                        dst[dstOffset] = 0;
                        dst[dstOffset + 1] = 0;
                        dst[dstOffset + 2] = 0;
                        dst[dstOffset + 3] = 0;
                    }
                    else
                    {
                        WriteLevelBlock(data, width, height, level, levelX, levelY, dst, dstOffset);
                    }

                    dstOffset += 4;
                }
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(accum);
        }
    }

    /// <summary>Adds one source row, widened to 32-bit lanes, to the band sums.</summary>
    private static void AccumulateRow(int[] dst, ReadOnlySpan<byte> src)
    {
        var i = 0;
        if (Vector.IsHardwareAccelerated)
        {
            var lanes = Vector<int>.Count;
            var step = Vector<byte>.Count;
            while (i <= src.Length - step)
            {
                var v = new Vector<byte>(src.Slice(i));
                Vector.Widen(v, out var low, out var high);
                Vector.Widen(low, out var l0, out var l1);
                Vector.Widen(high, out var h0, out var h1);

                (new Vector<int>(dst, i) + (Vector<int>)l0).CopyTo(dst, i);
                (new Vector<int>(dst, i + lanes) + (Vector<int>)l1).CopyTo(dst, i + lanes);
                (new Vector<int>(dst, i + lanes * 2) + (Vector<int>)h0).CopyTo(dst, i + lanes * 2);
                (new Vector<int>(dst, i + lanes * 3) + (Vector<int>)h1).CopyTo(dst, i + lanes * 3);
                i += step;
            }
        }

        for (; i < src.Length; i++)
            dst[i] += src[i];
    }

    private static void BuildLevelBlocks(
        byte[] data,
        int width,
        int height,
        int level,
        int x0,
        int y0,
        int x1,
        int y1,
        int imageW,
        byte[] dst)
    {
        var dstOffset = 0;
        for (var levelY = y0; levelY < y1; levelY++)
        {
            for (var levelX = x0; levelX < x1; levelX++)
            {
                WriteLevelBlock(data, width, height, level, levelX, levelY, dst, dstOffset);
                dstOffset += 4;
            }
        }
    }

    /// <summary>
    /// Writes one premultiplied area average. Used for blocks that touch the image
    /// edge or hold transparent pixels, where the plain band sum is not exact.
    /// </summary>
    private static void WriteLevelBlock(
        byte[] data,
        int width,
        int height,
        int level,
        int levelX,
        int levelY,
        byte[] dst,
        int dstOffset)
    {
        var block = 1 << level;
        var srcX0 = levelX << level;
        var srcY0 = levelY << level;
        var srcX1 = Math.Min(width, srcX0 + block);
        var srcY1 = Math.Min(height, srcY0 + block);

        long sumB = 0;
        long sumG = 0;
        long sumR = 0;
        long sumA = 0;
        var count = 0;

        for (var y = srcY0; y < srcY1; y++)
        {
            var offset = (y * width + srcX0) * 4;
            for (var x = srcX0; x < srcX1; x++)
            {
                // Layer data and the tile images are BGRA.
                var alpha = data[offset + 3];
                sumB += data[offset] * alpha;
                sumG += data[offset + 1] * alpha;
                sumR += data[offset + 2] * alpha;
                sumA += alpha;
                count++;
                offset += 4;
            }
        }

        if (count == 0)
        {
            dst[dstOffset] = 0;
            dst[dstOffset + 1] = 0;
            dst[dstOffset + 2] = 0;
            dst[dstOffset + 3] = 0;
            return;
        }

        var dstAlpha = (byte)((sumA + count / 2) / count);
        var weight = (long)count * 255;
        var dstB = (byte)((sumB + weight / 2) / weight);
        var dstG = (byte)((sumG + weight / 2) / weight);
        var dstR = (byte)((sumR + weight / 2) / weight);

        dst[dstOffset] = Math.Min(dstB, dstAlpha);
        dst[dstOffset + 1] = Math.Min(dstG, dstAlpha);
        dst[dstOffset + 2] = Math.Min(dstR, dstAlpha);
        dst[dstOffset + 3] = dstAlpha;
    }

    /// <summary>
    /// Marks the reduced images whose border can see the changed source pixels.
    /// The old image stays in place until the replacement is ready, so a draw
    /// operation that is still queued never finds a hole.
    /// </summary>
    private void InvalidateLevels(int left, int top, int right, int bottom)
    {
        if (_levelStates.Count == 0)
            return;

        foreach (var ((level, _, _), state) in _levelStates)
        {
            var margin = LevelBorder << level;
            var tileX0 = Math.Max(0, (left - margin) / TileSize);
            var tileX1 = Math.Min(_columns - 1, (right + margin - 1) / TileSize);
            var tileY0 = Math.Max(0, (top - margin) / TileSize);
            var tileY1 = Math.Min(_rows - 1, (bottom + margin - 1) / TileSize);
            if (tileX1 < tileX0 || tileY1 < tileY0)
                continue;

            for (var tileY = tileY0; tileY <= tileY1; tileY++)
            {
                for (var tileX = tileX0; tileX <= tileX1; tileX++)
                {
                    var index = tileY * _columns + tileX;
                    if (state.Images[index] is not null)
                        state.Dirty[index] = true;
                }
            }
        }
    }

    private void Rebuild(LayerModel layer)
    {
        DisposeResources();

        _generation++;
        _displayValid = false;

        _width = Math.Max(0, layer.Width);
        _height = Math.Max(0, layer.Height);
        _columns = _width == 0 ? 0 : (_width + TileSize - 1) / TileSize;
        _rows = _height == 0 ? 0 : (_height + TileSize - 1) / TileSize;
        _images = new SKImage?[_columns * _rows];
        _imageBounds = new PixelRect[_columns * _rows];
        _opaque = new bool[_columns * _rows];
        _opaqueKnown = new bool[_columns * _rows];

        for (var row = 0; row < _rows; row++)
        {
            for (var column = 0; column < _columns; column++)
                _imageBounds[row * _columns + column] = GetImageBounds(column, row);
        }

        _data = null;
    }

    private PixelRect GetImageBounds(int column, int row)
    {
        var srcLeft = column * TileSize;
        var srcTop = row * TileSize;
        var srcRight = Math.Min(_width, srcLeft + TileSize);
        var srcBottom = Math.Min(_height, srcTop + TileSize);

        var left = Math.Max(0, srcLeft - TileBorder);
        var top = Math.Max(0, srcTop - TileBorder);
        var right = Math.Min(_width, srcRight + TileBorder);
        var bottom = Math.Min(_height, srcBottom + TileBorder);

        return new PixelRect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    private void DisposeResources()
    {
        foreach (var image in _images)
            Retire(image);

        foreach (var state in _levelStates.Values)
        {
            foreach (var image in state.Images)
                Retire(image);
        }

        _levelStates.Clear();

        foreach (var image in _retiredImages)
            Retire(image);

        _retiredImages.Clear();
    }

    /// <summary>
    /// Reduced images of one level. <see cref="Dirty"/> marks tiles whose source
    /// pixels changed; they keep the previous image until it is rebuilt.
    /// </summary>
    private sealed class LevelState(int tiles)
    {
        public SKImage?[] Images { get; } = new SKImage?[tiles];
        public bool[] Dirty { get; } = new bool[tiles];
    }

    public void Dispose()
    {
        DisposeResources();
        _images = [];
        _imageBounds = [];
        _generation++;
        _displayValid = false;
        _prefetchWanted = false;

        var build = _build;
        _build = null;
        _buildDirty = null;

        if (build is not null)
        {
            build.ContinueWith(
                completed =>
                {
                    if (completed.Status == TaskStatus.RanToCompletion)
                        DisposeTiles(completed.Result);
                },
                TaskScheduler.Default);
        }

        var prefetch = _prefetch;
        _prefetch = null;

        if (prefetch is not null)
        {
            prefetch.ContinueWith(
                completed =>
                {
                    if (completed.Status != TaskStatus.RanToCompletion)
                        return;

                    foreach (var (_, image) in completed.Result.Tiles)
                        Retire(image);
                },
                TaskScheduler.Default);
        }
    }
}
