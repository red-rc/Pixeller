using Avalonia.Platform.Storage;
using Pixeller.Models.Canvas;
using System;
using System.Collections.Generic;
using System.IO;

namespace Pixeller.AppServices.ImageProcessing;

public static class ImageFileFormats
{
    public const string PngExtension = ".png";
    public const string JpgExtension = ".jpg";
    public const string JpegExtension = ".jpeg";
    public const string BmpExtension = ".bmp";
    public const string GifExtension = ".gif";
    public const string TifExtension = ".tif";
    public const string TiffExtension = ".tiff";
    public const string SvgExtension = ".svg";
    public const string DdsExtension = ".dds";
    public const string WebpExtension = ".webp";
    public const string AvifExtension = ".avif";
    public const string HeifExtension = ".heif";
    public const string TgaExtension = ".tga";
    public const string PbmExtension = ".pbm";
    public const string QoiExtension = ".qoi";
    public const string DcmExtension = ".dcm";
    public const string DicomExtension = ".dicom";
    public const string PdfExtension = ".pdf";
    public const string IcoExtension = ".ico";

    public const string DefaultExtension = "png";

    private static readonly string[] ImageExtensions =
    [
        PngExtension, JpgExtension, JpegExtension, BmpExtension,
        GifExtension, TifExtension, TiffExtension, SvgExtension,
        DdsExtension, WebpExtension, AvifExtension, HeifExtension,
        TgaExtension, PbmExtension, QoiExtension, DcmExtension,
        DicomExtension, PdfExtension, IcoExtension
    ];

    public static bool IsImageFile(string? fileName)
    {
        var ext = GetFileExtension(fileName);
        if (ext.Length == 0) return false;

        foreach (var imageExt in ImageExtensions)
            if (ext == imageExt) return true;

        return false;
    }

    public static List<FilePickerFileType> CreateImportFileTypes()
    {
        var fileTypes = CreateFormatFileTypes();
        fileTypes.Insert(0, new FilePickerFileType(LocalizationService.Get("SupportedFormats"))
        {
            Patterns = Array.ConvertAll(ImageExtensions, ext => $"*{ext}")
        });
        return fileTypes;
    }

    public static List<FilePickerFileType> CreateExportFileTypes() => CreateFormatFileTypes();

    public static List<FilePickerFileType> FilterExportFileTypes(IReadOnlyList<FilePickerFileType> fileTypes, ColorMode colorMode)
    {
        return colorMode switch
        {
            ColorMode.Indexed => FilterIncluded(fileTypes, [PngExtension, BmpExtension, GifExtension]),
            ColorMode.LA => FilterExcluded(fileTypes, [JpgExtension, JpegExtension, DcmExtension, DicomExtension, PbmExtension]),
            ColorMode.CMYK => FilterIncluded(fileTypes, [JpgExtension, JpegExtension, PdfExtension, TifExtension, TiffExtension]),
            _ => [.. fileTypes]
        };
    }

    public static FilePickerFileType? FindDefaultExportType(IReadOnlyList<FilePickerFileType> fileTypes, string? extension)
    {
        foreach (var fileType in fileTypes)
        {
            if (fileType.Patterns is null) continue;
            foreach (var pattern in fileType.Patterns)
            {
                if (pattern.TrimStart('*', '.').Equals(extension, StringComparison.OrdinalIgnoreCase))
                    return fileType;
            }
        }

        return null;
    }

    public static string GetFileExtension(string? fileName)
        => !string.IsNullOrEmpty(fileName) ? Path.GetExtension(fileName).ToLowerInvariant() : string.Empty;

    public static string NormalizeImportExtension(string? srcExtension, string? detectedExtension)
        => string.IsNullOrEmpty(srcExtension)
            ? (detectedExtension ?? DefaultExtension)
            : srcExtension.TrimStart('.');

    private static List<FilePickerFileType> CreateFormatFileTypes()
    => [
        new($"PNG {LocalizationService.Get("Image")}")              { Patterns = [$"*{PngExtension}"] },
        new($"JPEG {LocalizationService.Get("Image")}")             { Patterns = [$"*{JpgExtension}", $"*{JpegExtension}"] },
        new($"Bitmap {LocalizationService.Get("Image")}")           { Patterns = [$"*{BmpExtension}"] },
        new($"GIF {LocalizationService.Get("Image")}")              { Patterns = [$"*{GifExtension}"] },
        new($"TIFF {LocalizationService.Get("Image")}")             { Patterns = [$"*{TifExtension}", $"*{TiffExtension}"] },
        new($"SVG {LocalizationService.Get("Image")}")              { Patterns = [$"*{SvgExtension}"] },
        new($"WebP {LocalizationService.Get("Image")}")             { Patterns = [$"*{WebpExtension}"] },
        new($"DDS {LocalizationService.Get("Image")}")              { Patterns = [$"*{DdsExtension}"] },
        new($"AVIF {LocalizationService.Get("Image")}")             { Patterns = [$"*{AvifExtension}"] },
        new($"HEIF {LocalizationService.Get("Image")}")             { Patterns = [$"*{HeifExtension}"] },
        new($"TGA {LocalizationService.Get("Image")}")              { Patterns = [$"*{TgaExtension}"] },
        new($"Portable {LocalizationService.Get("Image")}")         { Patterns = [$"*{PbmExtension}"] },
        new($"QOI {LocalizationService.Get("Image")}")              { Patterns = [$"*{QoiExtension}"] },
        new($"DICOM {LocalizationService.Get("Image")}")            { Patterns = [$"*{DcmExtension}", $"*{DicomExtension}"] },
        new($"PDF {LocalizationService.Get("Document")}")           { Patterns = [$"*{PdfExtension}"] },
        new("Icon")                                                { Patterns = [$"*{IcoExtension}"] }
    ];

    private static List<FilePickerFileType> FilterIncluded(IReadOnlyList<FilePickerFileType> fileTypes, string[] extensions)
    {
        var result = new List<FilePickerFileType>();
        foreach (var fileType in fileTypes)
        {
            if (fileType.Patterns is null) continue;
            foreach (var pattern in fileType.Patterns)
            {
                if (MatchesAny(pattern, extensions))
                {
                    result.Add(fileType);
                    break;
                }
            }
        }

        return result;
    }

    private static List<FilePickerFileType> FilterExcluded(IReadOnlyList<FilePickerFileType> fileTypes, string[] extensions)
    {
        var result = new List<FilePickerFileType>();
        foreach (var fileType in fileTypes)
        {
            if (fileType.Patterns is null) continue;
            foreach (var pattern in fileType.Patterns)
            {
                if (!MatchesAny(pattern, extensions))
                {
                    result.Add(fileType);
                    break;
                }
            }
        }

        return result;
    }

    private static bool MatchesAny(string pattern, string[] extensions)
    {
        foreach (var extension in extensions)
        {
            if (pattern.Equals($"*{extension}", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
