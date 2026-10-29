using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Pixeller.AppServices.Canvas;
using Pixeller.Models.Canvas;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Numerics;

namespace Pixeller.Rendering;

/// <summary>
/// Owns the SkSL effect and the per-layer Skia texture caches. One instance is
/// reused by <see cref="UI.Canvas"/> for its whole lifetime.
/// </summary>
internal sealed class PixelCanvasRenderer : IDisposable
{
    private const string ShaderResourceName = "Pixeller.Rendering.PixelCanvasShader.sksl";

    private readonly Dictionary<LayerModel, SkiaLayerCache> _caches = [];
    private readonly List<SkiaLayerCache> _retired = [];
    private readonly SKRuntimeEffect? _effect;
    private Vector2 _lastOffset;
    private double _lastScale;
    private bool _hasLastOffset;
    private long _lastPanTicks;
    private long _lastScaleChangeTicks;
    private long _blendDeferredTicks;
    public bool IsAvailable => _effect is not null;

    /// <summary>
    /// True while any layer still has to swap in a sharper level. The canvas
    /// keeps rendering frames until this settles, since a deferred build would
    /// otherwise wait for the next user input.
    /// </summary>
    public bool HasPendingWork
    {
        get
        {
            // The zoom shortcut draws a single level; keep frames coming until
            // the full two-level blend has replaced it.
            if (Environment.TickCount64 - _blendDeferredTicks < 320)
                return true;

            foreach (var cache in _caches.Values)
            {
                if (cache.HasPendingWork)
                    return true;
            }

            return false;
        }
    }

    public PixelCanvasRenderer() => _effect = LoadEffect(ShaderResourceName);

    public PixelCanvasDrawOperation? CreateOperation(
        IReadOnlyList<LayerModel> layers,
        IReadOnlyDictionary<LayerModel, LayerRenderCache> renderCache,
        PixelModel model,
        Rect viewport,
        double scale,
        Vector2 offset,
        double renderScaling,
        BitmapInterpolationMode interpolation,
        PixelPoint? hoverPixel,
        Color? hoverColor,
        bool gridEnabled,
        Color gridColor,
        int gridMaxSize)
    {
        if (_effect is null || model.Width <= 0 || model.Height <= 0 || scale <= 0)
            return null;

        // Level tiles a frame may build directly; the rest is handed to the
        // background builder so zooming never waits for the visible range.
        SkiaLayerCache.BeginFrame(4);
        SkiaLayerCache.NoteScale(scale * renderScaling);
        DeferredImageDisposal.Flush();

        // While the image is being dragged, drawing one level instead of the
        // two-level blend halves the full-image fills. The blend returns as soon
        // as the pan stops, so only motion frames are affected.
        var now = Environment.TickCount64;
        var scaleChanged = _lastScale <= 0 ||
            Math.Abs(Math.Log2((scale * renderScaling) / _lastScale)) > 0.002;
        if (scaleChanged)
            _lastScaleChangeTicks = now;

        if (_hasLastOffset && !scaleChanged && Vector2.DistanceSquared(offset, _lastOffset) > 0.25f)
            _lastPanTicks = now;
        _lastOffset = offset;
        _lastScale = scale * renderScaling;
        _hasLastOffset = true;
        var panning = now - _lastPanTicks < 120;
        var zooming = now - _lastScaleChangeTicks < 150;
        var interacting = panning || zooming;

        if (interacting)
            _blendDeferredTicks = now;

        if (panning)
            SkiaLayerCache.NotePanning();

        var layout = new PixelCanvasLayout(
            viewport.Size,
            model.Width,
            model.Height,
            scale,
            offset,
            renderScaling);

        // Reconcile caches with the current layer set. Removed layers are kept
        // alive for one more frame because a recorded operation can still draw
        // from their tile images.
        RetireRemovedLayers(layers);

        foreach (var cache in _caches.Values)
        {
            cache.ReleaseRetiredImages();
            cache.ClearDeferred();
        }

        foreach (var layer in layers)
        {
            if (!_caches.TryGetValue(layer, out var cache))
            {
                if (LayerImageSharing.TryTakeCache(layer, out var prebuilt))
                {
                    cache = prebuilt;
                }
                else if (LayerImageSharing.TryGetSource(layer, out var sourceLayer) &&
                    _caches.TryGetValue(sourceLayer, out var sourceCache) &&
                    sourceCache.Width == layer.Width &&
                    sourceCache.Height == layer.Height)
                {
                    cache = SkiaLayerCache.Fork(sourceCache, layer);
                }
                else
                {
                    cache = new SkiaLayerCache();
                    cache.Ensure(layer);
                }

                _caches[layer] = cache;
                SkiaLayerCache.Publish(layer, cache);

                if (renderCache.TryGetValue(layer, out var initialState))
                {
                    initialState.RenderBitmapDirty = false;
                    initialState.DirtyRect = null;
                }

                continue;
            }

            if (!layer.IsVisible)
                cache.CancelPrefetch();

            var full = cache.Ensure(layer);

            if (renderCache.TryGetValue(layer, out var state))
            {
                if (full)
                {
                    // A full refresh already contains the latest data, including
                    // any dirty rectangle that is still queued.
                    state.RenderBitmapDirty = false;
                    state.DirtyRect = null;
                }
                else if (state.RenderBitmapDirty && state.DirtyRect is PixelRect dirtyRect)
                {
                    cache.Update(layer, dirtyRect);
                    state.RenderBitmapDirty = false;
                    state.DirtyRect = null;
                }
            }
        }

        // Per-tile occlusion: an opaque tile of a higher layer hides everything
        // below it, so those layers are neither drawn nor built there. This is
        // what keeps a stack of identical copies cheap.
        var columns = model.Width == 0 ? 0 : (model.Width + SkiaLayerCache.TileSize - 1) / SkiaLayerCache.TileSize;
        var rows = model.Height == 0 ? 0 : (model.Height + SkiaLayerCache.TileSize - 1) / SkiaLayerCache.TileSize;
        var tileCount = columns * rows;
        bool[]?[]? skipTiles = null;
        bool[]? fullyCovered = null;

        if (tileCount > 0 && layers.Count > 1)
        {
            var covered = new bool[tileCount];
            var anyCovered = false;
            skipTiles = new bool[]?[layers.Count];
            fullyCovered = new bool[layers.Count];

            for (var i = 0; i < layers.Count; i++)
            {
                var layer = layers[i];
                if (!layer.IsVisible || layer.Opacity <= 0 ||
                    !_caches.TryGetValue(layer, out var cache) ||
                    cache.Columns != columns || cache.Rows != rows)
                {
                    continue;
                }

                if (cache.OpaqueTiles.Length != tileCount)
                    continue;

                var fully = false;
                if (anyCovered)
                {
                    var mask = new bool[tileCount];
                    Array.Copy(covered, mask, tileCount);
                    skipTiles[i] = mask;

                    fully = true;
                    for (var t = 0; t < tileCount; t++)
                    {
                        if (!covered[t])
                        {
                            fully = false;
                            break;
                        }
                    }

                    fullyCovered![i] = fully;
                }

                if (fully)
                    cache.CancelPrefetch();

                if (layer.Opacity >= 1f && !fully)
                {
                    for (var t = 0; t < tileCount; t++)
                    {
                        if (cache.IsTileOpaque(layer, t))
                            covered[t] = true;
                    }

                    anyCovered = true;
                }
            }
        }

        // Every downscale uses reduced tiles, not only the resampling kernel:
        // the base tiles for a 4000x3000 layer are far more texture than the
        // display needs, and uploading them once per frame is the frame cost.
        // Skia's cubic sampler has no mipmapped variant and its kernel does not
        // widen for minification, so the cubic mode blends the two neighbouring
        // sharpened levels itself instead of picking one floor level.
        var scaleDevice = scale * renderScaling;
        var nearestLevels = interpolation == BitmapInterpolationMode.None;
        var sharpenLevels = interpolation == BitmapInterpolationMode.HighQuality;
        var exactLevel = scaleDevice > 0 ? Math.Log2(1.0 / scaleDevice) : 0;
        var desiredLevel = 0;
        var coarseLevel = 0;

        if (scale < 1 && scaleDevice > 0)
        {
            if (sharpenLevels)
            {
                // Below level 1 the base tiles already sit around 1:1; from level
                // 1 up the pair keeps each displayed level in [0.5, 2) scale.
                desiredLevel = exactLevel < 1
                    ? 0
                    : (int)Math.Floor(Math.Min(exactLevel, SkiaLayerCache.MaxLevel));
                coarseLevel = Math.Min(desiredLevel + 1, SkiaLayerCache.MaxLevel);
            }
            else
            {
                desiredLevel = SkiaLayerCache.GetLevelForScale(scaleDevice);
                coarseLevel = desiredLevel;
            }
        }

        var tileX0 = 0;
        var tileX1 = -1;
        var tileY0 = 0;
        var tileY1 = -1;

        if (model.Width > 0 && model.Height > 0 && scale > 0)
        {
            var srcLeft = (int)Math.Max(0.0, Math.Floor((0 - layout.OriginX) / layout.Scale));
            var srcTop = (int)Math.Max(0.0, Math.Floor((0 - layout.OriginY) / layout.Scale));
            var srcRight = (int)Math.Ceiling((layout.Viewport.Width - layout.OriginX) / layout.Scale);
            var srcBottom = (int)Math.Ceiling((layout.Viewport.Height - layout.OriginY) / layout.Scale);

            tileX0 = srcLeft / SkiaLayerCache.TileSize;
            tileY0 = srcTop / SkiaLayerCache.TileSize;
            tileX1 = srcRight <= 0 ? -1 : (srcRight - 1) / SkiaLayerCache.TileSize;
            tileY1 = srcBottom <= 0 ? -1 : (srcBottom - 1) / SkiaLayerCache.TileSize;
        }

        // Base tiles are built on demand now: the first uncovered layer without a
        // displayed level fills immediately so the document is never blank, other
        // layers get a small fallback budget per frame.
        var baseBudget = scale >= 1 ? int.MaxValue : 8;
        var firstUncovered = true;

        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            if (!layer.IsVisible || layer.Opacity <= 0 ||
                !_caches.TryGetValue(layer, out var baseCache) ||
                (fullyCovered is not null && fullyCovered[i]))
            {
                continue;
            }

            var budget = baseBudget;
            if (scale < 1 && firstUncovered && !baseCache.HasDisplay)
                budget = int.MaxValue;

            var built = baseCache.EnsureBaseTiles(layer, tileX0, tileX1, tileY0, tileY1, budget);
            if (scale < 1)
            {
                baseBudget = Math.Max(0, baseBudget - built);
                firstUncovered = false;
            }
        }

        var snapshots = new List<PixelCanvasLayer>(layers.Count);
        for (var i = layers.Count - 1; i >= 0; i--)
        {
            var layer = layers[i];
            if (!layer.IsVisible || !_caches.TryGetValue(layer, out var cache))
                continue;

            if (fullyCovered is not null && fullyCovered[i])
                continue;

            var view = cache.RequestLevel(
                layer,
                desiredLevel,
                coarseLevel,
                nearestLevels,
                sharpenLevels,
                tileX0,
                tileX1,
                tileY0,
                tileY1);

            var coarseTiles = sharpenLevels && view.CoarseLevel > view.Level
                ? cache.GetLevelImages(view.CoarseLevel, view.Nearest, view.Sharp)
                : null;

            var coarseWeight = 0f;
            if (coarseTiles is not null)
                coarseWeight = (float)Math.Clamp(exactLevel - view.Level, 0, 1);

            var level = view.Level;
            var tiles = level > 0
                ? cache.GetLevelImages(view.Level, view.Nearest, view.Sharp)
                : cache.Images;

            if (interacting && coarseTiles is not null)
            {
                // While the view moves, one level is enough; the two-level blend
                // comes back shortly after the motion stops.
                if (coarseWeight >= 0.5f)
                {
                    level = view.CoarseLevel;
                    tiles = coarseTiles;
                }

                coarseTiles = null;
                coarseWeight = 0;
            }

            snapshots.Add(new PixelCanvasLayer
            {
                Width = cache.Width,
                Height = cache.Height,
                Columns = cache.Columns,
                Rows = cache.Rows,
                Level = level,
                CoarseLevel = view.CoarseLevel,
                CoarseWeight = coarseWeight,
                Tiles = tiles,
                CoarseTiles = coarseTiles,
                BaseTiles = cache.Images,
                SkipTiles = skipTiles?[i],
                Opacity = Math.Clamp(layer.Opacity, 0f, 1f),
            });
        }

        return new PixelCanvasDrawOperation(
            layout,
            snapshots,
            _effect,
            interpolation,
            hoverPixel,
            hoverColor,
            gridEnabled,
            gridColor,
            gridMaxSize);
    }    private void RetireRemovedLayers(IReadOnlyList<LayerModel> layers)
    {
        foreach (var retired in _retired)
            retired.Dispose();
        _retired.Clear();

        if (_caches.Count == 0)
            return;

        List<LayerModel>? removed = null;
        foreach (var layer in _caches.Keys)
        {
            var found = false;
            for (var i = 0; i < layers.Count; i++)
            {
                if (ReferenceEquals(layers[i], layer))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
                (removed ??= []).Add(layer);
        }

        if (removed is null)
            return;

        foreach (var layer in removed)
        {
            SkiaLayerCache.Unpublish(layer);
            _retired.Add(_caches[layer]);
            _caches.Remove(layer);
        }
    }

    public static PixelPoint? GetPixelAt(ICanvasContext context, Point position, double renderScaling)
    {
        if (context.Model is null)
            return null;

        return PixelCanvasLayout.Create(context.Model, context, renderScaling).PixelAt(position);
    }

    private static SKRuntimeEffect? LoadEffect(string resourceName)
    {
        var assembly = typeof(PixelCanvasRenderer).Assembly;
        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            Debug.WriteLine($"Pixel canvas shader resource '{resourceName}' was not found.");
            return null;
        }

        using var reader = new StreamReader(stream);
        var effect = SKRuntimeEffect.CreateShader(reader.ReadToEnd(), out var errors);
        if (effect is null)
            Debug.WriteLine($"Pixel canvas shader '{resourceName}' failed to compile: {errors}");

        return effect;
    }

    public void Dispose()
    {
        foreach (var cache in _caches.Values)
            cache.Dispose();

        foreach (var cache in _retired)
            cache.Dispose();

        _caches.Clear();
        _retired.Clear();
        _effect?.Dispose();
    }
}