using Avalonia.Media;
using Avalonia.Platform.Storage;
using Pixeller.AppServices.ImageProcessing;
using Pixeller.AppServices.PaletteProcessing.Codecs;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace Pixeller.AppServices.PaletteProcessing;

public static class PaletteFileService
{
    private const long MaxFileBytes = 64L * 1024 * 1024;

    public static async Task<List<Color>> ImportAsync(IStorageFile file, int maxColors)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxColors, 1);

        var extension = Path.GetExtension(file.Name).ToLowerInvariant();
        var colors = extension switch
        {
            PaletteFileFormats.GplExtension => GplPaletteCodec.Read(await ReadBytesAsync(file), maxColors),
            PaletteFileFormats.ActExtension => ActPaletteCodec.Read(await ReadBytesAsync(file), maxColors),
            PaletteFileFormats.PalExtension => PalPaletteCodec.Read(await ReadBytesAsync(file), maxColors),
            PaletteFileFormats.HexExtension => HexPaletteCodec.Read(await ReadBytesAsync(file), maxColors),
            PaletteFileFormats.AcoExtension => AcoPaletteCodec.Read(await ReadBytesAsync(file), maxColors),
            PaletteFileFormats.PngExtension or PaletteFileFormats.BmpExtension or PaletteFileFormats.GifExtension => await ImportImageColorsAsync(file, maxColors),
            _ => throw new InvalidDataException("Unsupported palette format."),
        };
        if (colors.Count == 0)
            throw new InvalidDataException("Palette contains no colors.");
        if (colors.Count > maxColors)
            colors.RemoveRange(maxColors, colors.Count - maxColors);

        return colors;
    }

    public static async Task ExportAsync(IStorageFile file, string extension, IReadOnlyList<Color> colors)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(colors);

        var normalized = PaletteFileFormats.NormalizeExportExtension(extension);
        var bytes = normalized switch
        {
            PaletteFileFormats.ActExtension => ActPaletteCodec.Write(colors),
            PaletteFileFormats.PalExtension => PalPaletteCodec.Write(colors),
            PaletteFileFormats.HexExtension => HexPaletteCodec.Write(colors),
            PaletteFileFormats.AcoExtension => AcoPaletteCodec.Write(colors),
            _ => GplPaletteCodec.Write(colors)
        };

        await using var stream = await file.OpenWriteAsync();
        if (stream.CanSeek)
            stream.SetLength(0);
        await stream.WriteAsync(bytes);
        await stream.FlushAsync();
    }

    private static async Task<byte[]> ReadBytesAsync(IStorageFile file)
    {
        await using var source = await file.OpenReadAsync();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(chunk.AsMemory())) > 0)
        {
            if (buffer.Length + read > MaxFileBytes)
                throw new InvalidDataException("Palette file is too large.");
            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static async Task<List<Color>> ImportImageColorsAsync(IStorageFile file, int maxColors)
    {
        var model = await ImageImportService.GetPixelModelFromFile(file, showError: false, errors: []);
        if (model is null || model.Width <= 0 || model.Height <= 0)
            throw new InvalidDataException("Invalid image palette source.");

        var totalPixels = (long)model.Width * model.Height;
        var data = model.Data;
        if (data is null || data.Length < totalPixels * 4)
            throw new InvalidDataException("Invalid image pixel data.");

        var colors = new List<Color>();
        var seen = new HashSet<Color>();
        for (long i = 0; i < totalPixels && colors.Count < maxColors; i++)
        {
            var offset = (int)(i * 4);
            var color = Color.FromArgb(data[offset + 3], data[offset + 2], data[offset + 1], data[offset]);
            if (seen.Add(color))
                colors.Add(color);
        }

        return colors.Count == 0 ? throw new InvalidDataException("Image contains no colors.") : colors;
    }
}
