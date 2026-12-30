using Avalonia.Media;
using System;
using System.Collections.Generic;
using System.IO;

namespace Pixeller.AppServices.PaletteProcessing.Codecs;

public static class ActPaletteCodec
{
    private const int TableSize = 768;

    public static List<Color> Read(byte[] data, int maxColors)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxColors, 1);

        if (data.Length is not TableSize and not (TableSize + 4))
            throw new InvalidDataException("Adobe Color Table must be 768 or 772 bytes.");

        int count;
        if (data.Length == TableSize + 4)
        {
            count = (data[TableSize] << 8) | data[TableSize + 1];
            if (count is 0 or > 256)
                throw new InvalidDataException("Adobe Color Table color count is invalid.");
        }
        else
            count = 256;

        var colors = new List<Color>(Math.Min(maxColors, 256));
        for (var i = 0; i < count && colors.Count < maxColors; i++)
        {
            var offset = i * 3;
            colors.Add(Color.FromRgb(data[offset], data[offset + 1], data[offset + 2]));
        }

        return colors;
    }

    public static byte[] Write(IReadOnlyList<Color> colors)
    {
        var result = new byte[TableSize];
        var count = Math.Min(colors.Count, 256);
        for (var i = 0; i < count; i++)
        {
            var color = colors[i];
            var offset = i * 3;
            result[offset] = color.R;
            result[offset + 1] = color.G;
            result[offset + 2] = color.B;
        }

        return result;
    }
}
