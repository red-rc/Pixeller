using Avalonia.Media.Imaging;
using SkiaSharp;
using System;

namespace Pixeller.Rendering.Tiles;

// Interpolation modes: nearest, bilinear with mipmaps, cubic over the reduced level chain.
internal static class TileSampling
{
    private const float MitchellB = 1f / 3f;
    private const float MitchellC = 1f / 3f;

    // Interpolating kernel (B = 0) with half of CatmullRom's C: exact at 1:1, less ringing above.
    private const float BaseC = 0.25f;

    public static SKSamplingOptions For(BitmapInterpolationMode mode, float zoom = 1f, int level = 0) => mode switch
    {
        BitmapInterpolationMode.None =>
            new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None),
        BitmapInterpolationMode.HighQuality =>
            new SKSamplingOptions(CubicForZoom(zoom, level)),
        _ =>
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear),
    };

    // One kernel across 1:1; only level selection is discrete and no two levels blend, so alpha stays exact.
    public static SKCubicResampler CubicForZoom(float zoom, int level = 0)
    {
        var t = FractionForZoom(zoom, level);
        var c = BaseC + (MitchellC - BaseC) * t;
        return new SKCubicResampler(MitchellB * t, c);
    }

    public static SKCubicResampler SoftCatmull => new(0f, BaseC);
    public static SKCubicResampler Mitchell => new(MitchellB, MitchellC);

    public static float FractionForZoom(float zoom, int level = 0)
    {
        if (zoom is >= 1f or <= 0f)
            return 0f;

        var exact = MathF.Log2(1f / zoom);
        return Math.Clamp(exact - level, 0f, 1f);
    }

    // Keep the level at or above device resolution so cubic never upscales a coarse level.
    public static int LevelForZoom(float zoom, int levelCount)
    {
        if (zoom >= 1f || levelCount <= 0)
            return 0;

        var exact = MathF.Log2(1f / zoom);
        return exact >= levelCount ? levelCount : (int)MathF.Floor(exact);
    }
}
