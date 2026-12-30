using Avalonia.Platform.Storage;
using System.Collections.Generic;

namespace Pixeller.AppServices.PaletteProcessing;

public static class PaletteFileFormats
{
    public const string GplExtension = ".gpl";
    public const string ActExtension = ".act";
    public const string PalExtension = ".pal";
    public const string HexExtension = ".hex";
    public const string AcoExtension = ".aco";
    public const string PngExtension = ".png";
    public const string BmpExtension = ".bmp";
    public const string GifExtension = ".gif";

    public static List<FilePickerFileType> CreateImportFileTypes()
    => [
        new(LocalizationService.Get("SupportedFormats"))
        {
            Patterns = ["*.gpl", "*.act", "*.pal", "*.hex", "*.aco", "*.png", "*.bmp", "*.gif"]
        },
        new("GIMP Palette (*.gpl)") { Patterns = ["*.gpl"] },
        new("Adobe Color Table (*.act)") { Patterns = ["*.act"] },
        new("JASC-PAL (*.pal)") { Patterns = ["*.pal"] },
        new("HEX (*.hex)") { Patterns = ["*.hex"] },
        new("Adobe Color (*.aco)") { Patterns = ["*.aco"] },
        new("PNG (*.png)") { Patterns = ["*.png"] },
        new("Bitmap (*.bmp)") { Patterns = ["*.bmp"] },
        new("GIF (*.gif)") { Patterns = ["*.gif"] }
    ];

    public static List<FilePickerFileType> CreateExportFileTypes()
    => [
        new("GIMP Palette (*.gpl)") { Patterns = ["*.gpl"] },
        new("Adobe Color Table (*.act)") { Patterns = ["*.act"] },
        new("JASC-PAL (*.pal)") { Patterns = ["*.pal"] },
        new("HEX (*.hex)") { Patterns = ["*.hex"] },
        new("Adobe Color (*.aco)") { Patterns = ["*.aco"] }
    ];

    public static string NormalizeExportExtension(string? extension)
    {
        var normalized = extension?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!normalized.StartsWith('.'))
            normalized = "." + normalized;

        return normalized switch
        {
            GplExtension or ActExtension or PalExtension or HexExtension or AcoExtension => normalized,
            _ => GplExtension
        };
    }
}
