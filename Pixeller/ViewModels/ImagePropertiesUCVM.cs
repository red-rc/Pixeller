using Avalonia.Media.Imaging;
using FellowOakDicom;
using Pixeller.AppServices.Shell;
using Pixeller.Helpers;
using Pixeller.Models;
using Pixeller.Models.Canvas;
using ReactiveUI.SourceGenerators;
using SixLabors.ImageSharp.Formats.Png;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Pixeller.ViewModels;

public partial class ImagePropertiesUCVM(PixelModel model) : ReactiveObject
{
    public PixelModel Model = model;

    private float _imageProportion = 0f;
    private bool _isUpdating = false;

    public int Width
    {
        get;
        set
        {
            if (_isUpdating)
            {
                this.RaiseAndSetIfChanged(ref field, value);
                return;
            }

            _isUpdating = true;

            if (EnableProportion && _imageProportion != 0f)
            {
                var newHeight = (int)(value / _imageProportion);
                if (newHeight > 0) Height = newHeight;
            }

            this.RaiseAndSetIfChanged(ref field, value);
            _isUpdating = false;
        }
    } = model.Width;

    public int Height
    {
        get;
        set
        {
            if (_isUpdating)
            {
                this.RaiseAndSetIfChanged(ref field, value);
                return;
            }

            _isUpdating = true;

            if (EnableProportion && _imageProportion != 0f)
            {
                var newWidth = (int)(value * _imageProportion);
                if (newWidth > 0) Width = newWidth;
            }

            this.RaiseAndSetIfChanged(ref field, value);
            _isUpdating = false;
        }
    } = model.Height;

    public bool EnableProportion
    {
        get;
        set
        {
            if (Width == 0 || Height == 0) return;
            else if (value) _imageProportion = (float)Width / Height;
            this.RaiseAndSetIfChanged(ref field, value);
        }
    } = false;

    // --- DPI ---
    [Reactive] public partial float DpiX { get; set; } = model.DpiX;
    [Reactive] public partial float DpiY { get; set; } = model.DpiY;

    // --- ColorMode ---
    private static string ColorModeToDisplay(string name) => name switch
    {
        "L" => "Grayscale",
        "LA" => "Grayscale + Alpha",
        _ => name
    };

    private static string ColorModeFromDisplay(string name) => name switch
    {
        "Grayscale" => "L",
        "Grayscale + Alpha" => "LA",
        _ => name
    };

    public List<string> ColorModeNames { get; } = [.. Enum.GetValues<ColorMode>().Select(cm => ColorModeToDisplay(cm.ToString()))];

    public string ColorModeName
    {
        get;
        set
        {
            var display = ColorModeToDisplay(ColorModeFromDisplay(value));
            if (field == display) return;
            ColorMode = EnumHelper.StringToEnum<ColorMode>(ColorModeFromDisplay(value));
            this.RaisePropertyChanged(nameof(IsIndexed));
            this.RaiseAndSetIfChanged(ref field, display);

            AlphaFormatEnabled = ColorMode is ColorMode.RGBA or ColorMode.L;
            UpdateAvailableProperties();
        }
    } = ColorModeToDisplay(model.ColorMode.ToString());

    public ColorMode ColorMode = model.ColorMode;

    public bool IsIndexed => ColorMode == ColorMode.Indexed;

    // --- BitDepth ---

    private static readonly Dictionary<ColorMode, BitDepth[]> ValidBitDepths = new()
    {
        [ColorMode.RGBA] = [BitDepth.Bit8, BitDepth.Bit16, BitDepth.Bit1010102],
        [ColorMode.RGB] = [BitDepth.Bit8, BitDepth.Bit16],
        [ColorMode.BGRA] = [BitDepth.Bit4, BitDepth.Bit8, BitDepth.Bit5551],
        [ColorMode.BGR] = [BitDepth.Bit8, BitDepth.Bit565],
        [ColorMode.ARGB] = [BitDepth.Bit8],
        [ColorMode.ABGR] = [BitDepth.Bit8],
        [ColorMode.RG] = [BitDepth.Bit16],
        [ColorMode.A] = [BitDepth.Bit8],
        [ColorMode.L] = [BitDepth.Bit8, BitDepth.Bit16],
        [ColorMode.LA] = [BitDepth.Bit8, BitDepth.Bit16],
        [ColorMode.Indexed] = [BitDepth.Bit1, BitDepth.Bit2, BitDepth.Bit4, BitDepth.Bit8],
        [ColorMode.CMYK] = [BitDepth.Bit8, BitDepth.Bit16]
    };

    [Reactive] public partial List<string> BitDepthNames { get; set; } = 
        [.. ValidBitDepths[model.ColorMode].Select(b => b.ToString())];

    public string BitDepthName
    {
        get;
        set 
        {
            if (field == value || !BitDepthNames.Contains(value)) return;
            BitDepth = EnumHelper.StringToEnum<BitDepth>(value);
            this.RaiseAndSetIfChanged(ref field, value);
        }
    } = model.BitDepth.ToString();

    [Reactive] public partial bool BitDepthEnabled { get; set; } = true;

    public BitDepth BitDepth = model.BitDepth;

    // --- ColorSpace ---

    private static readonly ColorSpace[] RgbSpaces =
        [ColorSpace.SRgb, ColorSpace.LinearSRgb, ColorSpace.DisplayP3, ColorSpace.AdobeRgb, ColorSpace.Custom];
    private static readonly ColorSpace[] GraySpaces = [ColorSpace.GraySRgb, ColorSpace.GrayG22, ColorSpace.GrayLinear];

    private static readonly Dictionary<ColorMode, ColorSpace[]> ValidColorSpaces = new()
    {
        [ColorMode.RGBA] = RgbSpaces,
        [ColorMode.RGB] = RgbSpaces,
        [ColorMode.BGRA] = RgbSpaces,
        [ColorMode.BGR] = RgbSpaces,
        [ColorMode.ARGB] = RgbSpaces,
        [ColorMode.ABGR] = RgbSpaces,
        [ColorMode.Indexed] = RgbSpaces,
        [ColorMode.L] = GraySpaces,
        [ColorMode.LA] = GraySpaces,
        [ColorMode.RG] = [ColorSpace.None],
        [ColorMode.A] = [ColorSpace.None],
        [ColorMode.CMYK] = [ColorSpace.Cmyk],
    };

    [Reactive] public partial List<string> ColorSpaceNames { get; set; } = 
        [.. ValidColorSpaces[model.ColorMode].Select(c => c.Id)];

    public string ColorSpaceName
    {
        get;
        set
        {
            if (field == value || !ColorSpaceNames.Contains(value)) return;
            ColorSpace = ColorSpace.All.First(c => c.Id == value);
            this.RaiseAndSetIfChanged(ref field, value);
        }
    } = model.SrcColorSpace.Id;

    [Reactive] public partial bool ColorSpaceEnabled { get; set; } = true;

    public ColorSpace ColorSpace = model.ColorSpace;

    // --- AlphaFormat ---

    private static readonly Dictionary<ColorMode, AlphaFormat[]> ValidAlphaFormats = new()
    {
        [ColorMode.RGBA] = [AlphaFormat.Straight, AlphaFormat.Premultiplied],
        [ColorMode.RGB] = [AlphaFormat.None, AlphaFormat.Premultiplied],
        [ColorMode.BGRA] = [AlphaFormat.Straight, AlphaFormat.Premultiplied],
        [ColorMode.BGR] = [AlphaFormat.None, AlphaFormat.Premultiplied],
        [ColorMode.ARGB] = [AlphaFormat.Straight, AlphaFormat.Premultiplied],
        [ColorMode.ABGR] = [AlphaFormat.Straight, AlphaFormat.Premultiplied],
        [ColorMode.RG] = [AlphaFormat.None, AlphaFormat.Premultiplied],
        [ColorMode.A] = [AlphaFormat.None],
        [ColorMode.L] = [AlphaFormat.None, AlphaFormat.Premultiplied],
        [ColorMode.LA] = [AlphaFormat.Straight, AlphaFormat.Premultiplied],
        [ColorMode.Indexed] = [AlphaFormat.Straight, AlphaFormat.Premultiplied],
        [ColorMode.CMYK] = [AlphaFormat.None]
    };

    [Reactive] public partial List<string> AlphaFormatNames { get; set; } = 
        [.. ValidAlphaFormats[model.ColorMode].Select(a => a.ToString())];

    public string AlphaFormatName
    {
        get;
        set
        {
            if (field == value || !AlphaFormatNames.Contains(value)) return;
            AlphaFormat = EnumHelper.StringToEnum<AlphaFormat>(value);
            this.RaiseAndSetIfChanged(ref field, value);
        }
    } = model.AlphaFormat.ToString();

    [Reactive] public partial bool AlphaFormatEnabled { get; set; } = true;

    public AlphaFormat AlphaFormat = model.AlphaFormat;

    private void UpdateAvailableProperties()
    {
        // BitDepth
        var validBitDepths = ValidBitDepths[ColorMode];
        BitDepthNames = [.. validBitDepths.Select(b => b.ToString())];

        if (!validBitDepths.Contains(BitDepth))
            BitDepthName = validBitDepths.Contains(BitDepth.Bit8) ? BitDepth.Bit8.ToString() : validBitDepths[0].ToString();

        BitDepthEnabled = validBitDepths.Length > 1;

        // ColorSpace
        var validColorSpaces = ValidColorSpaces[ColorMode]
            .Where(c => c != ColorSpace.Custom || Model.IccProfile != null).ToArray();

        ColorSpaceNames = [.. validColorSpaces.Select(c => c.Id)];

        if (!validColorSpaces.Contains(ColorSpace))
            ColorSpaceName = validColorSpaces.Contains(ColorSpace.SRgb) ? ColorSpace.SRgb.Id : validColorSpaces[0].Id;

        ColorSpaceEnabled = validColorSpaces.Length > 1;

        // AlphaFormat
        var validAlphaFormats = ValidAlphaFormats[ColorMode];
        AlphaFormatNames = [.. validAlphaFormats.Select(a => a.ToString())];

        if (!validAlphaFormats.Contains(AlphaFormat))
            AlphaFormatName = validAlphaFormats.Contains(AlphaFormat.Straight) ? AlphaFormat.Straight.ToString() : validAlphaFormats[0].ToString();

        AlphaFormatEnabled = validAlphaFormats.Length > 1;

        // Export options
        QualityEnabled = ColorMode != ColorMode.Indexed;
        CompressionEnabled = ColorMode != ColorMode.Indexed;
        PngOptionsEnabled = ColorMode != ColorMode.CMYK;
    }

    // --- Export options (shown only in the export dialog) ---

    public List<string> CompressionNames { get; } = [.. Enum.GetValues<TiffCompressionMode>().Select(c => c.ToString())];

    public string CompressionName
    {
        get;
        set
        {
            if (field == value || !CompressionNames.Contains(value)) return;
            Compression = EnumHelper.StringToEnum<TiffCompressionMode>(value);
            this.RaiseAndSetIfChanged(ref field, value);
        }
    } = model.Compression.ToString();

    public TiffCompressionMode Compression = model.Compression;

    [Reactive] public partial bool CompressionEnabled { get; set; } = model.ColorMode != ColorMode.Indexed;

    [Reactive] public partial int Quality { get; set; } = Math.Clamp(model.Quality, 1, 100);

    [Reactive] public partial bool QualityEnabled { get; set; } = model.ColorMode != ColorMode.Indexed;

    // --- PNG (ImageSharp values) ---

    public List<string> PngFilterNames { get; } = [.. Enum.GetValues<PngFilterMethod>().Select(f => f.ToString())];

    public string PngFilterName
    {
        get;
        set
        {
            if (field == value || !PngFilterNames.Contains(value)) return;
            PngFilter = EnumHelper.StringToEnum<PngFilterMethod>(value);
            this.RaiseAndSetIfChanged(ref field, value);
        }
    } = model.PngFilter.ToString();

    public PngFilterMethod PngFilter = model.PngFilter;

    private static readonly PngCompressionLevel[] PngCompressionLevels =
    [
        PngCompressionLevel.Level0, PngCompressionLevel.Level1, PngCompressionLevel.Level2, PngCompressionLevel.Level3, PngCompressionLevel.Level4,
        PngCompressionLevel.Level5, PngCompressionLevel.Level6, PngCompressionLevel.Level7, PngCompressionLevel.Level8, PngCompressionLevel.Level9
    ];

    private static string PngCompressionToDisplay(PngCompressionLevel level) => level.ToString().Replace("Level", "Level ");

    public List<string> PngCompressionNames { get; } = [.. PngCompressionLevels.Select(PngCompressionToDisplay)];

    public string PngCompressionName
    {
        get;
        set
        {
            if (field == value || !PngCompressionNames.Contains(value)) return;
            PngCompression = EnumHelper.StringToEnum<PngCompressionLevel>(value.Replace(" ", ""));
            this.RaiseAndSetIfChanged(ref field, value);
        }
    } = PngCompressionToDisplay(model.PngCompression);

    public PngCompressionLevel PngCompression = model.PngCompression;

    [Reactive] public partial bool PngOptionsEnabled { get; set; } = model.ColorMode != ColorMode.CMYK;

    public bool isPaletteSetByUser = false;

    public ReactiveCommand<RxVoid, RxVoid> ConfigureCommand
        => ReactiveCommand.CreateFromTask(async () => await ActionService.ShowIndexedPropertiesWindow(Model));

    [Reactive] public partial WriteableBitmap? RenderBitmap { get; set; }
    public PreviewData RenderData
    {
        get;
        private set => this.RaiseAndSetIfChanged(ref field, value);
    } = new(0, 0, null, null);

    public void PushRenderData()
    {
        RenderData.Width = Width;
        RenderData.Height = Height;
        RenderData.Bitmap = RenderBitmap;
    }

    public PixelModel GetFinalPixelModel(byte[] data, string? name, string extension, Palette? palette, DicomDataset? dicomDataset)
    {
        return new PixelModel
        {
            Name = name,
            Extension = extension,
            Palette = palette,
            Width = Width,
            Height = Height,
            ColorMode = ColorMode,
            BitDepth = BitDepth,
            ColorSpace = ColorSpace,
            SrcColorSpace = Model.SrcColorSpace,
            AlphaFormat = AlphaFormat,
            DpiX = DpiX,
            DpiY = DpiY,
            Data = data,
            DicomDataset = dicomDataset,
            IccProfile = Model.IccProfile,
            Compression = Compression,
            Quality = Quality,
            PngFilter = PngFilter,
            PngCompression = PngCompression
        };
    }
}