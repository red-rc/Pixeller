using Avalonia.Media;
using System;
using System.Collections.Generic;
using System.IO;

namespace Pixeller.AppServices.PaletteProcessing.Codecs;

public static class AcoPaletteCodec
{
    private const int EntrySize = 10;

    public static List<Color> Read(byte[] data, int maxColors)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxColors, 1);

        if (data.Length < 4)
            throw new InvalidDataException("Adobe Color file is too small.");

        var version = ReadUInt16BE(data, 0);
        if (version != 1)
            throw new InvalidDataException("Unsupported Adobe Color file version.");

        var count = ReadUInt16BE(data, 2);
        if (count == 0)
            throw new InvalidDataException("Adobe Color file contains no colors.");

        if (count > (data.Length - 4) / EntrySize)
            throw new InvalidDataException("Adobe Color entry table is truncated.");

        var colors = new List<Color>(Math.Min(maxColors, 256));
        for (var i = 0; i < count && colors.Count < maxColors; i++)
        {
            var offset = 4 + i * EntrySize;
            var space = ReadUInt16BE(data, offset);
            var c0 = ReadUInt16BE(data, offset + 2);
            var c1 = ReadUInt16BE(data, offset + 4);
            var c2 = ReadUInt16BE(data, offset + 6);
            var c3 = ReadUInt16BE(data, offset + 8);

            colors.Add(space switch
            {
                0 => Color.FromRgb(ToByte(c0 / 65535.0), ToByte(c1 / 65535.0), ToByte(c2 / 65535.0)),
                1 => HsvToRgb(c0 * 360.0 / 65535.0, c1 / 65535.0, c2 / 65535.0),
                2 => CmykToRgb(c0, c1, c2, c3),
                8 => GrayscaleToRgb(c0),
                _ => throw new InvalidDataException("Unsupported Adobe Color color space.")
            });
        }

        return colors;
    }

    public static byte[] Write(IReadOnlyList<Color> colors)
    {
        var count = Math.Min(colors.Count, 65535);
        var result = new byte[4 + count * EntrySize];
        WriteUInt16BE(result, 0, 1);
        WriteUInt16BE(result, 2, count);

        for (var i = 0; i < count; i++)
        {
            var color = colors[i];
            var offset = 4 + i * EntrySize;
            WriteUInt16BE(result, offset, 0);
            WriteUInt16BE(result, offset + 2, color.R * 257);
            WriteUInt16BE(result, offset + 4, color.G * 257);
            WriteUInt16BE(result, offset + 6, color.B * 257);
            WriteUInt16BE(result, offset + 8, 0);
        }

        return result;
    }

    private static Color HsvToRgb(double h, double s, double v)
    {
        h = (h % 360.0 + 360.0) % 360.0;
        var c = v * s;
        var x = c * (1.0 - Math.Abs(h / 60.0 % 2.0 - 1.0));
        var m = v - c;

        double r1, g1, b1;
        if (h < 60.0) (r1, g1, b1) = (c, x, 0.0);
        else if (h < 120.0) (r1, g1, b1) = (x, c, 0.0);
        else if (h < 180.0) (r1, g1, b1) = (0.0, c, x);
        else if (h < 240.0) (r1, g1, b1) = (0.0, x, c);
        else if (h < 300.0) (r1, g1, b1) = (x, 0.0, c);
        else (r1, g1, b1) = (c, 0.0, x);

        return Color.FromRgb(ToByte(r1 + m), ToByte(g1 + m), ToByte(b1 + m));
    }

    private static Color CmykToRgb(int c0, int c1, int c2, int c3)
    {
        var c = (65535.0 - c0) / 65535.0;
        var m = (65535.0 - c1) / 65535.0;
        var y = (65535.0 - c2) / 65535.0;
        var k = (65535.0 - c3) / 65535.0;

        return Color.FromRgb(
            ToByte((1.0 - c) * (1.0 - k)),
            ToByte((1.0 - m) * (1.0 - k)),
            ToByte((1.0 - y) * (1.0 - k)));
    }

    private static Color GrayscaleToRgb(int c0)
    {
        var gray = ToByte(Math.Clamp(c0, 0, 10000) / 10000.0);
        return Color.FromRgb(gray, gray, gray);
    }

    private static byte ToByte(double value)
        => (byte)Math.Clamp((int)Math.Round(value * 255.0), 0, 255);

    private static int ReadUInt16BE(byte[] data, int offset)
        => (data[offset] << 8) | data[offset + 1];

    private static void WriteUInt16BE(byte[] data, int offset, int value)
    {
        data[offset] = (byte)(value >> 8);
        data[offset + 1] = (byte)value;
    }
}
