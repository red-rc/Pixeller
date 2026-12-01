using SkiaSharp;
using System;
using System.Threading;

namespace Pixeller.Rendering.Tiles;

// Tile images are immutable; caches and leases are reference counted so a draw never samples a freed image.
internal readonly record struct TileImage(SKImage Image, int Width, int Height);

internal sealed class TileLevelSet(object context, TileImage[] levels)
{
    private int _refs = 1;

    public object Context { get; } = context;
    public TileImage[] Levels { get; } = levels;
    public int Count => Levels.Length;

    public bool Retain()
    {
        while (true)
        {
            var current = Volatile.Read(ref _refs);
            if (current <= 0)
                return false;

            if (Interlocked.CompareExchange(ref _refs, current + 1, current) == current)
                return true;
        }
    }

    public void Release()
    {
        if (Interlocked.Decrement(ref _refs) != 0)
            return;

        foreach (var level in Levels)
            level.Image.Dispose();
    }
}

internal readonly struct TileImageLease(TileImage image, TileLevelSet? owner) : IDisposable
{
    private readonly TileLevelSet? _owner = owner;

    public TileImage Image { get; } = image;
    public bool HasImage => Image.Image is not null;
    public void Dispose() => _owner?.Release();
}

internal sealed class TileTexture
{
    public const int MaxLevels = 4;
    public const int ThumbnailSize = 32;

    private readonly Lock _gate = new();

    private TileLevelSet? _mipmapped;
    private TileLevelSet? _levels;
    private object? _mipContext;
    private object? _levelContext;
    private int _levelAttempt;
    private SKBitmap? _thumbnail;
    private bool _disposed;

    public TileTexture(SKImage image)
    {
        Image = image;
        Width = image.Width;
        Height = image.Height;
        Base = new TileImage(image, Width, Height);
    }

    public SKImage Image { get; }

    public int Width { get; }
    public int Height { get; }

    public TileImage Base { get; }

    public TileImageLease AcquireMipmapped(GpuTilePipeline pipeline)
    {
        lock (_gate)
        {
            if (_disposed)
                return default;

            if (_mipmapped is { } ready && ReferenceEquals(ready.Context, pipeline.Context))
                return !ready.Retain() ? default : new TileImageLease(ready.Levels[0], ready);

            if (ReferenceEquals(_mipContext, pipeline.Context))
                return new TileImageLease(Base, null);

            ReleaseLevelsLocked();
            ReleaseMipmappedLocked();
            _mipContext = pipeline.Context;

            var uploaded = pipeline.UploadMipmapped(Image);
            if (ReferenceEquals(uploaded, Image))
                return new TileImageLease(Base, null);

            var set = new TileLevelSet(pipeline.Context, [new TileImage(uploaded, Width, Height)]);
            _mipmapped = set;
            set.Retain();
            return new TileImageLease(set.Levels[0], set);
        }
    }

    // A failed or short build is remembered per context and depth; a partial chain stays cached for smaller requests.
    public TileImageLease AcquireLevels(GpuTilePipeline pipeline, int count)
        => AcquireLevels(pipeline.Context, count, pipeline.BuildLevels);

    internal TileImageLease AcquireLevels(object context, int count, Func<TileImage, int, TileImage[]?> build)
    {
        count = Math.Clamp(count, 1, MaxLevels);

        lock (_gate)
        {
            if (_disposed)
                return default;

            if (_levels is { } ready &&
                ReferenceEquals(ready.Context, context) &&
                ready.Count >= count)
            {
                return !ready.Retain() ? default : new TileImageLease(ready.Levels[count - 1], ready);
            }

            if (_levelAttempt >= count && ReferenceEquals(_levelContext, context))
                return default;

            ReleaseLevelsLocked();
            ReleaseMipmappedLocked();
            _levelContext = context;
            _levelAttempt = count;

            var built = build(Base, count);
            if (built is not { Length: > 0 })
                return default;

            var set = new TileLevelSet(context, built);
            _levels = set;
            if (set.Count < count)
                return default;

            set.Retain();
            return new TileImageLease(set.Levels[count - 1], set);
        }
    }

    public void WarmMipmap(GpuTilePipeline pipeline) => AcquireMipmapped(pipeline).Dispose();
    public void WarmLevels(GpuTilePipeline pipeline, int count) => AcquireLevels(pipeline, count).Dispose();

    private void ReleaseLevelsLocked()
    {
        _levels?.Release();
        _levels = null;
        _levelContext = null;
        _levelAttempt = 0;
    }

    private void ReleaseMipmappedLocked()
    {
        _mipmapped?.Release();
        _mipmapped = null;
        _mipContext = null;
    }

    public SKBitmap? GetThumbnailBitmap()
    {
        lock (_gate)
        {
            if (_disposed)
                return null;

            if (_thumbnail is not null)
                return _thumbnail;

            var info = new SKImageInfo(ThumbnailSize, ThumbnailSize, SKColorType.Bgra8888, SKAlphaType.Premul);
            var bitmap = new SKBitmap(info);
            try
            {
                if (!Image.ScalePixels(bitmap.PeekPixels(), new SKSamplingOptions(SKFilterMode.Linear)))
                {
                    bitmap.Dispose();
                    return null;
                }
            }
            catch
            {
                bitmap.Dispose();
                return null;
            }

            _thumbnail = bitmap;
            return _thumbnail;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            _thumbnail?.Dispose();
            _thumbnail = null;
            ReleaseMipmappedLocked();
            ReleaseLevelsLocked();
            Image.Dispose();
        }
    }
}

internal sealed class TileData
{
    public enum Kind { Solid, Textured, }
    private int _refs = 1;

    private TileData(Kind kind, SKColor solid, TileTexture? texture, bool opaque)
    {
        TileKind = kind;
        SolidColor = solid;
        Texture = texture;
        IsOpaque = opaque;
    }

    public Kind TileKind { get; }
    public SKColor SolidColor { get; }
    public TileTexture? Texture { get; }
    public bool IsOpaque { get; private set; }

    // Derived occlusion flag only moves from conservative to proven opaque.
    internal void MarkOpaque() => IsOpaque = true;

    public static TileData Solid(SKColor color)
        => new(Kind.Solid, color, null, color.Alpha == 255);

    public static TileData Textured(TileTexture texture, bool opaque)
        => new(Kind.Textured, default, texture, opaque);

    public bool Retain()
    {
        while (true)
        {
            var current = Volatile.Read(ref _refs);
            if (current <= 0)
                return false;

            if (Interlocked.CompareExchange(ref _refs, current + 1, current) == current)
                return true;
        }
    }

    public void Release()
    {
        if (Interlocked.Decrement(ref _refs) != 0)
            return;

        Texture?.Dispose();
    }
}
