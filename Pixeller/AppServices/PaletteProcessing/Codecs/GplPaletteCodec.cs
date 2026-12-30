using Avalonia.Media;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Pixeller.AppServices.PaletteProcessing.Codecs;

public static class GplPaletteCodec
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
            if (line.Length == 0 || line[0] == '#')
                continue;
            if (line.StartsWith("GIMP Palette", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("Name:", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("Columns:", StringComparison.OrdinalIgnoreCase))
                continue;

            var rest = line;
            if (!TryNextToken(ref rest, out var rToken)
                || !TryNextToken(ref rest, out var gToken)
                || !TryNextToken(ref rest, out var bToken))
                continue;
            if (!int.TryParse(rToken, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r))
                continue;
            if (!int.TryParse(gToken, NumberStyles.Integer, CultureInfo.InvariantCulture, out var g)
                || !int.TryParse(bToken, NumberStyles.Integer, CultureInfo.InvariantCulture, out var b))
                throw new InvalidDataException("Invalid GIMP palette color entry.");
            if (r is < 0 or > 255 || g is < 0 or > 255 || b is < 0 or > 255)
                throw new InvalidDataException("GIMP palette color channel out of range.");

            colors.Add(Color.FromRgb((byte)r, (byte)g, (byte)b));
        }

        return colors.Count == 0 ? throw new InvalidDataException("GIMP palette contains no colors.") : colors;
    }

    public static byte[] Write(IReadOnlyList<Color> colors)
    {
        var builder = new StringBuilder();
        builder.Append("GIMP Palette\n");
        builder.Append("Name: Pixeller\n");
        builder.Append("Columns: 16\n");
        foreach (var color in colors)
        {
            builder.Append(color.R.ToString(CultureInfo.InvariantCulture)).Append(' ');
            builder.Append(color.G.ToString(CultureInfo.InvariantCulture)).Append(' ');
            builder.Append(color.B.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        return new UTF8Encoding(false).GetBytes(builder.ToString());
    }

    private static bool TryNextToken(ref ReadOnlySpan<char> line, out ReadOnlySpan<char> token)
    {
        var index = 0;
        while (index < line.Length && char.IsWhiteSpace(line[index]))
            index++;
        if (index >= line.Length)
        {
            token = default;
            return false;
        }

        var start = index;
        while (index < line.Length && !char.IsWhiteSpace(line[index]))
            index++;
        token = line[start..index];
        line = line[index..];
        return true;
    }
}
