using Avalonia.Media;
using Avalonia.Skia;
using Pixeller.AppServices.Bitmap;
using Pixeller.Models.Canvas;
using SkiaSharp;

namespace Pixeller.AppServices.Tools;

public static class ColorResolver
{
    public static Color Resolve(Color color, ColorMode colorMode, Palette? palette = null, BitDepth? bitDepth = null)
    {
        byte GetLuminance() => (byte)((color.R * 77 + color.G * 150 + color.B * 29) / 256);

        return colorMode switch
        {
            ColorMode.Indexed when palette is not null && bitDepth is BitDepth bd
                => PaletteService.ResolveColorForPalette(color, palette, bd),
            ColorMode.L => Color.FromArgb(255, GetLuminance(), GetLuminance(), GetLuminance()),
            ColorMode.LA => Color.FromArgb(255, GetLuminance(), GetLuminance(), GetLuminance()),
            ColorMode.RGB or ColorMode.BGR => Color.FromArgb(255, color.R, color.G, color.B),
            ColorMode.RG => Color.FromArgb(255, color.R, color.G, 0),
            ColorMode.A => Color.FromArgb(255, 255, 255, 255),
            _ => Color.FromArgb(255, color.R, color.G, color.B)
        };
    }

    public static (SKColor Color, bool erase) ResolveForEraser(ColorMode colorMode, Palette? palette = null, BitDepth? bitDepth = null)
    {
        var transparent = new Color(0, 0, 0, 0);

        var color = colorMode switch
        {
            ColorMode.Indexed when palette is not null && bitDepth is BitDepth bd
                => PaletteService.ResolveColorForPalette(transparent, palette, bd, true),
            ColorMode.L => Color.FromArgb(255, 255, 255, 255),
            ColorMode.LA => Color.FromArgb(0, 0, 0, 0),
            ColorMode.RGB or ColorMode.BGR => Color.FromArgb(255, 255, 255, 255),
            ColorMode.RG => Color.FromArgb(255, 255, 255, 0),
            ColorMode.A => Color.FromArgb(255, 0, 0, 0),
            _ => transparent
        };

        return (color.ToSKColor(), color.A == 0);
    }
}
