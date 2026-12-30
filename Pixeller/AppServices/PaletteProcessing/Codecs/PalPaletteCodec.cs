using Avalonia.Media;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Pixeller.AppServices.PaletteProcessing.Codecs;

public static class PalPaletteCodec
{
    public static List<Color> Read(byte[] data, int maxColors)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxColors, 1);

        return data.Length >= 12
            && data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F'
            && data[8] == (byte)'P' && data[9] == (byte)'A' && data[10] == (byte)'L' && data[11] == (byte)' '
            ? ReadRiff(data, maxColors)
            : ReadJasc(data, maxColors);
    }

    public static byte[] Write(IReadOnlyList<Color> colors)
    {
        var builder = new StringBuilder();
        builder.Append("JASC-PAL\n");
        builder.Append("0100\n");
        builder.Append(colors.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
        foreach (var color in colors)
        {
            builder.Append(color.R.ToString(CultureInfo.InvariantCulture)).Append(' ');
            builder.Append(color.G.ToString(CultureInfo.InvariantCulture)).Append(' ');
            builder.Append(color.B.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        return new UTF8Encoding(false).GetBytes(builder.ToString());
    }

    private static List<Color> ReadRiff(byte[] data, int maxColors)
    {
        var offset = 12;
        while (offset + 8 <= data.Length)
        {
            var isData = data[offset] == (byte)'d' && data[offset + 1] == (byte)'a'
                && data[offset + 2] == (byte)'t' && data[offset + 3] == (byte)'a';
            var size = (uint)(data[offset + 4] | (data[offset + 5] << 8)
                | (data[offset + 6] << 16) | (data[offset + 7] << 24));
            var chunkStart = offset + 8;
            var chunkEnd = (long)chunkStart + size;
            if (chunkEnd > data.Length)
                throw new InvalidDataException("RIFF palette chunk is truncated.");

            if (isData)
                return ReadRiffData(data, chunkStart, (int)size, maxColors);

            var next = chunkEnd + (size & 1u);
            if (next > int.MaxValue)
                throw new InvalidDataException("RIFF palette chunk size is invalid.");
            offset = (int)next;
        }

        throw new InvalidDataException("RIFF palette has no data chunk.");
    }

    private static List<Color> ReadRiffData(byte[] data, int start, int size, int maxColors)
    {
        if (size < 4)
            throw new InvalidDataException("RIFF palette data chunk is too small.");

        var version = ReadUInt16LE(data, start);
        if (version != 0x0300)
            throw new InvalidDataException("Unsupported RIFF palette version.");

        var count = ReadUInt16LE(data, start + 2);
        if (count == 0)
            throw new InvalidDataException("RIFF palette contains no colors.");

        if (4L + (long)count * 4L > size)
            throw new InvalidDataException("RIFF palette color table is truncated.");

        var colors = new List<Color>(Math.Min(maxColors, 256));
        for (var i = 0; i < count && colors.Count < maxColors; i++)
        {
            var entry = start + 4 + i * 4;
            colors.Add(Color.FromRgb(data[entry], data[entry + 1], data[entry + 2]));
        }

        return colors;
    }

    private static List<Color> ReadJasc(byte[] data, int maxColors)
    {
        var text = Encoding.UTF8.GetString(data);
        if (text.Length > 0 && text[0] == '\uFEFF')
            text = text[1..];

        using var reader = new StringReader(text);
        var header = ReadNextNonEmptyLine(reader);
        if (header is null || !header.Equals("JASC-PAL", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid JASC-PAL header.");

        if (ReadNextNonEmptyLine(reader) is null)
            throw new InvalidDataException("Missing JASC-PAL version.");

        var countLine = ReadNextNonEmptyLine(reader);
        if (countLine is null
            || !int.TryParse(countLine, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
            || count < 1 || count > 65536)
            throw new InvalidDataException("Invalid JASC-PAL color count.");

        var colors = new List<Color>(Math.Min(maxColors, 256));
        for (var i = 0; i < count && colors.Count < maxColors; i++)
        {
            var line = ReadNextNonEmptyLine(reader) ?? throw new InvalidDataException("JASC-PAL color table is truncated.");
            var tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 3
                || !TryByte(tokens[0], out var r)
                || !TryByte(tokens[1], out var g)
                || !TryByte(tokens[2], out var b))
                throw new InvalidDataException("Invalid JASC-PAL color entry.");

            colors.Add(Color.FromRgb(r, g, b));
        }

        return colors;
    }

    private static string? ReadNextNonEmptyLine(StringReader reader)
    {
        string? raw;
        while ((raw = reader.ReadLine()) is not null)
        {
            var line = raw.Trim();
            if (line.Length > 0)
                return line;
        }

        return null;
    }

    private static bool TryByte(string token, out byte value)
    {
        if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            && parsed is >= 0 and <= 255)
        {
            value = (byte)parsed;
            return true;
        }

        value = 0;
        return false;
    }

    private static int ReadUInt16LE(byte[] data, int offset)
        => data[offset] | (data[offset + 1] << 8);
}
