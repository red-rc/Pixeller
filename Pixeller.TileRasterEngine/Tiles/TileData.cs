using SkiaSharp;

namespace Pixeller.TileRasterEngine.Tiles;

internal sealed class TileData(TileData.Kind kind, SKColor solid, TileTexture? texture, bool opaque)
{
    public enum Kind { Solid, Textured }
    private int _refs = 1;

    public Kind TileKind { get; } = kind;
    public SKColor SolidColor { get; } = solid;
    public TileTexture? Texture { get; } = texture;
    public bool IsOpaque { get; private set; } = opaque;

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
