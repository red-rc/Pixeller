using SkiaSharp;

namespace Pixeller.TileRasterEngine.Tiles;

// Tile images are immutable; caches and leases are reference counted so a draw never samples a freed image.
public readonly record struct TileImage(SKImage Image, int Width, int Height);

public sealed class MipmappedTileEntry(object? context, TileImage image)
{
    private int _refs = 1; // 1 = stores the cache itself in TileTexture.

    public object? Context { get; } = context;
    public TileImage Image { get; } = image;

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
        if (Interlocked.Decrement(ref _refs) == 0)
            Image.Image?.Dispose();
    }
}

public readonly struct TileImageLease(TileImage image, MipmappedTileEntry? owner) : IDisposable
{
    public TileImage Image { get; } = image;
    public bool HasImage => Image.Image is not null;
    public void Dispose() => owner?.Release();
}

public sealed class TileTexture
{
    public const int ThumbnailSize = 32;

    private readonly Lock _gate = new();

    private MipmappedTileEntry? _mipmapped;
    private object? _mipContext;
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

    internal static SKImage UploadMipmapped(SKImage image, GRContext context)
        => image.ToTextureImage(context, mipmapped: true) ?? image;

    internal TileImageLease AcquireMipmapped(GRContext context)
    {
        lock (_gate)
        {
            if (_disposed)
                return default;

            if (_mipmapped is { } ready && ReferenceEquals(ready.Context, context))
                return ready.Retain() ? new TileImageLease(ready.Image, ready) : default;

            if (ReferenceEquals(_mipContext, context))
                return new TileImageLease(Base, null);

            ReleaseMipmappedLocked();
            _mipContext = context;

            var uploaded = UploadMipmapped(Image, context);
            if (ReferenceEquals(uploaded, Image))
                return new TileImageLease(Base, null);

            var entry = new MipmappedTileEntry(context, new TileImage(uploaded, Width, Height));
            _mipmapped = entry;
            entry.Retain();
            return new TileImageLease(entry.Image, entry);
        }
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
            Image.Dispose();
        }
    }
}
