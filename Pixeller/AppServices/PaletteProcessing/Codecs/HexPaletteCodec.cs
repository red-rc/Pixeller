using Avalonia.Media;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Pixeller.AppServices.PaletteProcessing.Codecs;

public static class HexPaletteCodec
{
    public static List<Color> Read(byte[] data, int maxColors)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxColors, 1);

        var text = Encoding.UTF8.GetString(data);
        if (text.Length > 0 && text[0] == '\uFEFF')
            text = text[1..];

        var colors = new List<Color>(Math.Min(maxColors, 256));
        foreach (var rawLine in text.AsSpan().EnumerateLines())
        {
            if (colors.Count >= maxColors)
                break;

            var line = rawLine.Trim();
            if (line.Length == 0)
                continue;
            if (line[0] == '#')
                line = line[1..];

            if (line.Length != 6
                || !uint.TryParse(line, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
                throw new InvalidDataException("Invalid HEX palette color entry.");

            colors.Add(Color.FromRgb(
                (byte)(value >> 16),
                (byte)(value >> 8),
                (byte)value));
        }

        return colors.Count == 0 ? throw new InvalidDataException("HEX palette contains no colors.") : colors;
    }

    public static byte[] Write(IReadOnlyList<Color> colors)
    {
        var builder = new StringBuilder();
        foreach (var color in colors)
        {
            builder.Append(color.R.ToString("X2", CultureInfo.InvariantCulture));
            builder.Append(color.G.ToString("X2", CultureInfo.InvariantCulture));
            builder.Append(color.B.ToString("X2", CultureInfo.InvariantCulture));
            builder.Append('\n');
        }

        return new UTF8Encoding(false).GetBytes(builder.ToString());
    }
}
