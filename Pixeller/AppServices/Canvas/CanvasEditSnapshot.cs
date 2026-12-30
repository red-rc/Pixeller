using Avalonia.Media;
using Pixeller.Models.Canvas;
using Pixeller.TileRasterEngine.Tiles;
using System;
using System.Collections.Generic;

namespace Pixeller.AppServices.Canvas;

public sealed class CanvasEditSnapshot : IDisposable
{
    private int _width;
    private int _height;
    private ColorMode _colorMode;
    private BitDepth _bitDepth;
    private ColorSpace _colorSpace = ColorSpace.SRgb;
    private ColorSpace _srcColorSpace = ColorSpace.SRgb;
    private AlphaFormat _alphaFormat;
    private float _dpiX;
    private float _dpiY;

    private Palette? _paletteRef;
    private List<Color>? _paletteColors;
    private PaletteQuantization? _paletteQuantizationMethod;
    private bool _paletteDither;
    private bool _paletteIsSetByUser;

    private readonly List<(LayerModel Layer, LayerPixels Pixels)> _layerSnapshots = [];
    private bool _disposed;

    public static CanvasEditSnapshot Capture(PixelModel model, LayerManager layerManager)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(layerManager);

        var snapshot = new CanvasEditSnapshot
        {
            _width = model.Width,
            _height = model.Height,
            _colorMode = model.ColorMode,
            _bitDepth = model.BitDepth,
            _colorSpace = model.ColorSpace,
            _srcColorSpace = model.SrcColorSpace,
            _alphaFormat = model.AlphaFormat,
            _dpiX = model.DpiX,
            _dpiY = model.DpiY
        };

        if (model.Palette is { } palette)
        {
            snapshot._paletteRef = palette;
            snapshot._paletteColors = [.. palette.Colors];
            snapshot._paletteQuantizationMethod = palette.QuantizationMethod;
            snapshot._paletteDither = palette.Dither;
            snapshot._paletteIsSetByUser = palette.IsSetByUser;
        }

        try
        {
            foreach (var layer in layerManager.Layers)
                snapshot._layerSnapshots.Add((layer, layer.Pixels.Clone()));
        }
        catch
        {
            snapshot.Dispose();
            throw;
        }

        return snapshot;
    }

    public void ApplyTo(PixelModel model, LayerManager layerManager)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(layerManager);

        if (_paletteRef is not null)
        {
            _paletteRef.ReplaceColors(_paletteColors ?? []);
            _paletteRef.QuantizationMethod = _paletteQuantizationMethod;
            _paletteRef.Dither = _paletteDither;
            _paletteRef.IsSetByUser = _paletteIsSetByUser;
        }

        model.Palette = _paletteRef;

        model.ColorMode = _colorMode;
        model.BitDepth = _bitDepth;
        model.ColorSpace = _colorSpace;
        model.SrcColorSpace = _srcColorSpace;
        model.AlphaFormat = _alphaFormat;
        model.DpiX = _dpiX;
        model.DpiY = _dpiY;
        model.Resize(_width, _height);

        layerManager.RestoreLayerPixels(_layerSnapshots);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        foreach (var (_, pixels) in _layerSnapshots)
            pixels.Dispose();
        _layerSnapshots.Clear();

        GC.SuppressFinalize(this);
    }
}
