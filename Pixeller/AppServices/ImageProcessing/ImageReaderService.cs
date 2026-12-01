using Pixeller.AppServices.Bitmap;
using Pixeller.AppServices.ImageProcessing.Formats;
using Pixeller.Helpers;
using Pixeller.Models.Canvas;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Metadata;
using SixLabors.ImageSharp.PixelFormats;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Color = Avalonia.Media.Color;

namespace Pixeller.AppServices.ImageProcessing;

public static class ImageReaderService
{
    public record IndexedImageMetadata(Palette Palette, BitDepth BitDepth);

    public static (float dpiX, float dpiY) GetDpi(ImageMetadata meta)
    {
        var x = meta.HorizontalResolution > 0 ? (float)meta.HorizontalResolution : 96f;
        var y = meta.VerticalResolution > 0 ? (float)meta.VerticalResolution : 96f;
        return (x, y);
    }

    // Converts any image into a 32-bit BGRA byte array (native to the UI).
    private static PixelModel ReadAsBgra32(Image image, ColorMode mode, BitDepth bitDepth, AlphaFormat alpha = AlphaFormat.None,
        ColorSpace? colorSpace = null, Palette? palette = null)
    {
        var (dpiX, dpiY) = GetDpi(image.Metadata);
        var rgbaData = new byte[image.Width * image.Height * 4];

        if (image is Image<Rgba32> rgba32)
            rgba32.CopyPixelDataTo(rgbaData);
        else
        {
            using var converted = image.CloneAs<Rgba32>();
            converted.CopyPixelDataTo(rgbaData);
        }

        var icc = image.Metadata.IccProfile?.ToByteArray();
        var effectiveColorSpace = colorSpace ?? ColorSpace.SRgb;

        if (icc is not null && effectiveColorSpace.Family == ColorFamily.Rgb)
        {
            var detected = Detect(icc);
            effectiveColorSpace = detected is null ? ColorSpace.Custom : detected;
        }

        var bgraData = BitmapService.SwapRB(rgbaData);

        return new PixelModel
        {
            Width = image.Width,
            Height = image.Height,
            ColorMode = mode,
            BitDepth = bitDepth,
            AlphaFormat = alpha,
            ColorSpace = effectiveColorSpace,
            SrcColorSpace = effectiveColorSpace,
            Palette = palette,
            DpiX = dpiX,
            DpiY = dpiY,
            Data = bgraData,
            IccProfile = effectiveColorSpace == ColorSpace.Custom ? icc : null,
        };
    }

    private static ColorSpace? Detect(byte[] icc)
    {
        var head = icc.AsSpan(0, Math.Min(icc.Length, 4096));

        static bool Has(ReadOnlySpan<byte> hay, string s)
        {
            var ascii = Encoding.ASCII.GetBytes(s);
            var be = Encoding.BigEndianUnicode.GetBytes(s);
            return hay.IndexOf(ascii) >= 0 || hay.IndexOf(be) >= 0;
        }

        return Has(head, "Adobe RGB")
            ? ColorSpace.AdobeRgb : Has(head, "Display P3") 
            ? ColorSpace.DisplayP3 : Has(head, "sRGB") 
            ? ColorSpace.SRgb : null;
    }

    public static PixelModel ReadRgb24(Image<Rgb24> image)
        => ReadAsBgra32(image, ColorMode.RGB, BitDepth.Bit8, AlphaFormat.None, ColorSpace.SRgb);

    public static PixelModel ReadRgb48(Image<Rgb48> image)
        => ReadAsBgra32(image, ColorMode.RGB, BitDepth.Bit16, AlphaFormat.None, ColorSpace.SRgb);

    public static PixelModel ReadRgba32(Image<Rgba32> image)
        => ReadAsBgra32(image, ColorMode.RGBA, BitDepth.Bit8, AlphaFormat.Straight, ColorSpace.SRgb);

    public static PixelModel ReadRgba64(Image<Rgba64> image)
        => ReadAsBgra32(image, ColorMode.RGBA, BitDepth.Bit16, AlphaFormat.Straight, ColorSpace.SRgb);

    public static PixelModel ReadRgba1010102(Image<Rgba1010102> image)
        => ReadAsBgra32(image, ColorMode.RGBA, BitDepth.Bit1010102, AlphaFormat.Straight, ColorSpace.SRgb);

    public static PixelModel ReadBgr24(Image<Bgr24> image)
        => ReadAsBgra32(image, ColorMode.BGR, BitDepth.Bit8, AlphaFormat.None, ColorSpace.SRgb);

    public static PixelModel ReadBgr565(Image<Bgr565> image)
        => ReadAsBgra32(image, ColorMode.BGR, BitDepth.Bit565, AlphaFormat.None, ColorSpace.SRgb);

    public static PixelModel ReadBgra32(Image<Bgra32> image)
        => ReadAsBgra32(image, ColorMode.BGRA, BitDepth.Bit8, AlphaFormat.None, ColorSpace.SRgb);

    public static PixelModel ReadBgra4444(Image<Bgra4444> image)
        => ReadAsBgra32(image, ColorMode.BGRA, BitDepth.Bit4, AlphaFormat.None, ColorSpace.SRgb);

    public static PixelModel ReadBgra5551(Image<Bgra5551> image)
        => ReadAsBgra32(image, ColorMode.BGRA, BitDepth.Bit5551, AlphaFormat.None, ColorSpace.SRgb);

    public static PixelModel ReadArgb32(Image<Argb32> image)
        => ReadAsBgra32(image, ColorMode.ARGB, BitDepth.Bit8, AlphaFormat.None, ColorSpace.SRgb);

    public static PixelModel ReadAbgr32(Image<Abgr32> image)
        => ReadAsBgra32(image, ColorMode.ABGR, BitDepth.Bit8, AlphaFormat.None, ColorSpace.SRgb);

    public static PixelModel ReadRg32(Image<Rg32> image)
        => ReadAsBgra32(image, ColorMode.RG, BitDepth.Bit16, AlphaFormat.None, ColorSpace.None);

    public static PixelModel ReadA8(Image<A8> image)
        => ReadAsBgra32(image, ColorMode.A, BitDepth.Bit8, AlphaFormat.None, ColorSpace.None);

    public static PixelModel ReadL8(Image<L8> image)
        => ReadAsBgra32(image, ColorMode.L, BitDepth.Bit8, AlphaFormat.None, ColorSpace.GraySRgb);

    public static PixelModel ReadL16(Image<L16> image)
        => ReadAsBgra32(image, ColorMode.L, BitDepth.Bit16, AlphaFormat.None, ColorSpace.GraySRgb);

    public static PixelModel ReadLa16(Image<La16> image)
        => ReadAsBgra32(image, ColorMode.LA, BitDepth.Bit8, AlphaFormat.Straight, ColorSpace.GraySRgb);

    public static PixelModel ReadLa32(Image<La32> image)
        => ReadAsBgra32(image, ColorMode.LA, BitDepth.Bit16, AlphaFormat.Straight, ColorSpace.GraySRgb);

    public static PixelModel? ReadIndexed(Image<Rgba32> image, Palette palette, BitDepth bitDepth)
    {
        return palette.Colors.Count is 0 or > 256
            ? null
            : ReadAsBgra32(image, ColorMode.Indexed, bitDepth, AlphaFormat.Straight, ColorSpace.SRgb, palette);
    }

    // CMYK JPEG: raw ink planes are decoded and converted through the embedded ICC profile (when it has an A2B table);
    // otherwise the RGB that ImageSharp produced is kept. The model keeps the CMYK mode and profile for export.
    public static PixelModel ReadCmyk(Image image, byte[] original)
    {
        var model = ReadAsBgra32(image, ColorMode.CMYK, BitDepth.Bit8, AlphaFormat.None, ColorSpace.Cmyk);
        var icc = image.Metadata.IccProfile?.ToByteArray();

        var orientation = 
            image.Metadata.ExifProfile?.TryGetValue(SixLabors.ImageSharp.Metadata.Profiles.Exif.ExifTag.Orientation, out var o) == true
            ? o.Value : 1;

        var raw = orientation == 1 ? JpegCmykCodec.TryDecode(original) : null;

        if (raw is not null && raw.Width == model.Width && raw.Height == model.Height)
        {
            icc ??= raw.Icc;
            model.Data = CmykConverter.ToBgra(raw.Cmyk, icc);
        }

        model.IccProfile = icc;
        return model;
    }

    public static PixelModel ReadFallback(Image image)
        => ReadAsBgra32(image, ColorMode.RGBA, BitDepth.Bit8, AlphaFormat.Straight, ColorSpace.SRgb);

    public static IndexedImageMetadata? ExtractIndexedMetadata(Image image, MemoryStream ms)
    {
        var pngMeta = image.Metadata.GetPngMetadata();
        if (pngMeta?.ColorType == PngColorType.Palette && pngMeta.ColorTable.HasValue)
        {
            var colorTable = pngMeta.ColorTable.Value;
            var colors = new List<Color>(colorTable.Length);
            for (var i = 0; i < colorTable.Length; i++)
            {
                var rgba = colorTable.Span[i].ToPixel<Rgba32>();
                colors.Add(Color.FromArgb(rgba.A, rgba.R, rgba.G, rgba.B));
            }

            if (colors.Count is > 0 and <= 256)
            {
                var bitDepth = colors.Count switch
                {
                    <= 2 => BitDepth.Bit1,
                    <= 4 => BitDepth.Bit2,
                    <= 16 => BitDepth.Bit4,
                    _ => BitDepth.Bit8
                };
                return new IndexedImageMetadata(new Palette(colors), bitDepth);
            }
        }

        var gifMeta = image.Metadata.GetGifMetadata();
        var gifColorTable = gifMeta?.GlobalColorTable;

        if (!gifColorTable.HasValue && image.Frames.Count > 0)
        {
            var frameMeta = image.Frames.RootFrame.Metadata.GetGifMetadata();
            gifColorTable = frameMeta?.LocalColorTable;
        }

        if (gifColorTable.HasValue)
        {
            var colorTable = gifColorTable.Value;
            var colors = new List<Color>(colorTable.Length);
            for (var i = 0; i < colorTable.Length; i++)
            {
                var rgba = colorTable.Span[i].ToPixel<Rgba32>();
                colors.Add(Color.FromArgb(rgba.A, rgba.R, rgba.G, rgba.B));
            }

            if (colors.Count is > 0 and <= 256)
            {
                var bitDepth = colors.Count <= 16 ? BitDepth.Bit4 : BitDepth.Bit8;
                return new IndexedImageMetadata(new Palette(colors), bitDepth);
            }
        }

        var bmpMeta = image.Metadata.GetBmpMetadata();
        if (bmpMeta.BitsPerPixel is BmpBitsPerPixel.Pixel1 or BmpBitsPerPixel.Pixel2 or BmpBitsPerPixel.Pixel4 or BmpBitsPerPixel.Pixel8)
        {
            var bmpPalette = BmpHelper.ExtractBmpPalette(ms);
            if (bmpPalette.Count is > 0 and <= 256)
            {
                var bitDepth = bmpMeta.BitsPerPixel switch
                {
                    BmpBitsPerPixel.Pixel1 => BitDepth.Bit1,
                    BmpBitsPerPixel.Pixel2 => BitDepth.Bit2,
                    BmpBitsPerPixel.Pixel4 => BitDepth.Bit4,
                    _ => BitDepth.Bit8
                };
                return new IndexedImageMetadata(new Palette(bmpPalette), bitDepth);
            }
        }

        return null;
    }
}