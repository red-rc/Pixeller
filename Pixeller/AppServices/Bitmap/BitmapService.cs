using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Pixeller.Models.Canvas;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AlphaFormat = Avalonia.Platform.AlphaFormat;

namespace Pixeller.AppServices.Bitmap;

public static class BitmapService
{
    public static byte[] CreateCheckerBoardPixelData(int width, int height)
    {
        var pixelData = new byte[height * width * 4];

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 4;
                var isLight = x % 2 == 0 && y % 2 == 0 || x % 2 == 1 && y % 2 == 1;
                var color = isLight ? new Color(255, 235, 235, 235) : new Color(255, 185, 185, 185);

                pixelData[i + 0] = color.B;
                pixelData[i + 1] = color.G;
                pixelData[i + 2] = color.R;
                pixelData[i + 3] = color.A;
            }
        }

        return pixelData;
    }

    public static unsafe WriteableBitmap CreateBitmap(byte[] data, int width, int height)
    {
        var wb = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);

        if (data.Length < wb.PixelSize.Width * wb.PixelSize.Height * 4)
            throw new ArgumentException(LocalizationService.Get("InvalidPixelData"));

        using var fb = wb.Lock();
        var bytes = width * 4;

        fixed (byte* srcPtr = data)
        {
            for (var y = 0; y < height; y++)
                Buffer.MemoryCopy(srcPtr + (y * wb.PixelSize.Width) * 4, (byte*)fb.Address + y * fb.RowBytes, bytes, bytes);
        }

        return wb;
    }

    public static Color GetCompositePixelColor(IEnumerable<LayerModel> layers, PixelPoint pixel)
    {
        float r = 0, g = 0, b = 0;
        var outA = 0f;

        foreach (var layer in layers.Reverse())
        {
            if (!layer.IsVisible) continue;

            var src = layer.Pixels.ColorAt(pixel);
            var srcA = src.Alpha / 255f * layer.Opacity;
            if (srcA <= 0f) continue;

            var newA = srcA + outA * (1f - srcA);
            if (newA <= 0f) continue;

            b = (src.Blue * srcA + b * outA * (1f - srcA)) / newA;
            g = (src.Green * srcA + g * outA * (1f - srcA)) / newA;
            r = (src.Red * srcA + r * outA * (1f - srcA)) / newA;
            outA = newA;

            if (outA >= 0.999f) break;
        }

        return Color.FromArgb(255, (byte)r, (byte)g, (byte)b);
    }

    public static byte[] ResizePixelData(byte[] src, int srcW, int srcH, int dstW, int dstH)
    {
        var copyWidth = Math.Min(srcW, dstW);
        var copyHeight = Math.Min(srcH, dstH);
        var newData = new byte[dstW * dstH * 4];

        for (var y = 0; y < copyHeight; y++)
        {
            var srcOffset = y * srcW * 4;
            var dstOffset = y * dstW * 4;

            Buffer.BlockCopy(src, srcOffset, newData, dstOffset, copyWidth * 4);
        }

        return newData;
    }

    public static unsafe byte[] ResizePixelDataScaled(byte[] src, int srcW, int srcH, int dstW, int dstH)
    {
        var dst = new byte[dstW * dstH * 4];

        fixed (byte* srcPtr = src)
        fixed (byte* dstPtr = dst)
        {
            for (var y = 0; y < dstH; y++)
            {
                var srcY = Math.Min(srcH - 1, (int)((uint)y * srcH / dstH));
                var srcRow = srcPtr + (nint)srcY * srcW * 4;
                var dstRow = dstPtr + (nint)y * dstW * 4;

                for (var x = 0; x < dstW; x++)
                {
                    var srcX = Math.Min(srcW - 1, (int)((uint)x * srcW / dstW));
                    var s = srcRow + srcX * 4;
                    var d = dstRow + x * 4;

                    d[0] = s[0];
                    d[1] = s[1];
                    d[2] = s[2];
                    d[3] = s[3];
                }
            }
        }

        return dst;
    }

    public static byte[] CenterOnCanvas(byte[] src, int srcW, int srcH, int canvasW, int canvasH)
    {
        var dst = new byte[canvasW * canvasH * 4];

        var offsetX = (canvasW - srcW) / 2;
        var offsetY = (canvasH - srcH) / 2;

        var xStart = Math.Max(0, -offsetX);
        var xEnd = Math.Min(srcW, canvasW - offsetX);
        if (xEnd <= xStart) return dst;

        var rowBytes = (xEnd - xStart) * 4;
        var srcRowOffset = xStart * 4;
        var dstRowOffset = (xStart + offsetX) * 4;

        for (var y = 0; y < srcH; y++)
        {
            var dy = y + offsetY;
            if (dy < 0 || dy >= canvasH) continue;

            var srcOffset = y * srcW * 4 + srcRowOffset;
            var dstOffset = dy * canvasW * 4 + dstRowOffset;

            Buffer.BlockCopy(src, srcOffset, dst, dstOffset, rowBytes);
        }

        return dst;
    }

    public static (int w, int h) FitToCanvas(int srcW, int srcH, int canvasW, int canvasH)
    {
        if (srcW <= canvasW && srcH <= canvasH) return (srcW, srcH);

        var scale = Math.Min((double)canvasW / srcW, (double)canvasH / srcH);
        return (Math.Max(1, (int)(srcW * scale)), Math.Max(1, (int)(srcH * scale)));
    }

    public static unsafe byte[] SwapRB(byte[] data)
    {
        var bgra = new byte[data.Length];

        fixed (byte* srcPtr = data)
        fixed (byte* dstPtr = bgra)
        {
            for (var i = 0; i < data.Length; i += 4)
            {
                dstPtr[i] = srcPtr[i + 2];      // B ← R
                dstPtr[i + 1] = srcPtr[i + 1];  // G
                dstPtr[i + 2] = srcPtr[i];      // R ← B
                dstPtr[i + 3] = srcPtr[i + 3];  // A
            }
        }

        return bgra;
    }

    public static unsafe byte[] QuantizeToPalette(
        byte[] data,
        int width,
        Palette palette,
        IProgress<int>? progress = null,
        CancellationToken token = default)
    {
        if (palette.Colors.Count == 0) return data;

        var hasTransparentInPalette = palette.Colors.Any(c => c.A == 0);
        var result = new byte[data.Length];

        if (!palette.Colors.Any(c => c.A != 0)) return result;

        palette.Cube ??= PaletteLookup.BuildLookupCube(palette);

        var height = data.Length / 4 / width;
        var err = palette.Dither ? new float[width * height * 3] : null;

        fixed (byte* srcPtr = data)
        fixed (byte* dstPtr = result)
        {
            var src = (uint*)srcPtr;
            var dst = (uint*)dstPtr;

            var lastReported = -1;

            for (var y = 0; y < height; y++)
            {
                if (token.IsCancellationRequested) return result;

                var pct = y * 100 / height;
                if (pct != lastReported)
                {
                    lastReported = pct;
                    progress?.Report(pct);
                }

                for (var x = 0; x < width; x++)
                {
                    var i = y * width + x;
                    var a = (byte)((src[i] >> 24) & 0xFF);

                    if (a < 128 && hasTransparentInPalette) { dst[i] = 0; continue; }

                    float b = src[i] & 0xFF;
                    float g = (src[i] >> 8) & 0xFF;
                    float r = (src[i] >> 16) & 0xFF;

                    if (err is not null)
                    {
                        var e = i * 3;
                        b += err[e]; g += err[e + 1]; r += err[e + 2];
                    }

                    var rb = (byte)Math.Clamp((int)MathF.Round(r), 0, 255);
                    var gb = (byte)Math.Clamp((int)MathF.Round(g), 0, 255);
                    var bb = (byte)Math.Clamp((int)MathF.Round(b), 0, 255);

                    var best = PaletteLookup.Lookup(palette.Cube, Color.FromArgb(255, rb, gb, bb));
                    dst[i] = (uint)best.B | ((uint)best.G << 8) | ((uint)best.R << 16) | (255u << 24);

                    if (err is null) continue;

                    var eb = bb - best.B;
                    var eg = gb - best.G;
                    var er = rb - best.R;

                    Spread(err, width, height, x + 1, y, eb, eg, er, 7f / 16);
                    Spread(err, width, height, x - 1, y + 1, eb, eg, er, 3f / 16);
                    Spread(err, width, height, x, y + 1, eb, eg, er, 5f / 16);
                    Spread(err, width, height, x + 1, y + 1, eb, eg, er, 1f / 16);
                }
            }
        }

        return result;
    }

    private static void Spread(float[] err, int w, int h, int x, int y, float eb, float eg, float er, float k)
    {
        if ((uint)x >= (uint)w || (uint)y >= (uint)h) return;

        var i = (y * w + x) * 3;
        err[i] += eb * k;
        err[i + 1] += eg * k;
        err[i + 2] += er * k;
    }

    public static (byte[], Palette palette) GetQuantized(byte[] data, int width, BitDepth bitDepth, Palette? palette, ref Dictionary<uint, int>? histogram)
    {
        var maxColorCount = PaletteService.GetPaletteMaxColorCount(bitDepth);

        byte[] newData;
        if (palette is Palette p && palette.Colors.Count <= maxColorCount)
        {
            newData = QuantizeToPalette(data, width, palette);
            return (newData, p);
        }

        var newPalette = PaletteService.GetPalette(data, maxColorCount, 
            palette?.QuantizationMethod ?? PaletteQuantization.MedianCut, palette?.Dither ?? true, ref histogram);

        newData = QuantizeToPalette(data, width, newPalette);
        return (newData, newPalette);
    }
}