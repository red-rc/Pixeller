using Avalonia.Media;
using Avalonia.Skia;
using Pixeller.AppServices.Bitmap;
using Pixeller.AppServices.Bitmap.Quantization;
using Pixeller.AppServices.ImageProcessing;
using Pixeller.Models.Canvas;
using Pixeller.TileRasterEngine.Tiles;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Pixeller.AppServices.Canvas;

public class LayerManager : IDisposable
{
    private bool _disposed;

    public ObservableCollection<LayerModel> Layers { get; } = [];
    public LayerModel? ActiveLayer { get; set; }

    // NotifyPixelsChanged with an unchanged Pixels reference is suppressed by WhenAnyValue.
    public event Action? PixelsChanged;

    public LayerModel InitializeFirstLayer(
        int width,
        int height,
        byte[]? data = null,
        SKColor? fillColor = null,
        string? layerName = null)
    {
        Layers.Clear();

        if (string.IsNullOrEmpty(layerName)) 
            layerName = $"{LocalizationService.Get("Layer")} 1";

        var layer = data != null
            ? new LayerModel(width, height, data, layerName)
            : new LayerModel(width, height, fillColor ?? SKColors.Transparent, layerName);

        Layers.Add(layer);
        ActiveLayer = layer;
        PixelsChanged?.Invoke();

        return layer;
    }

    public void ResizeLayers(int newWidth, int newHeight)
    {
        foreach (var layer in Layers)
            layer.Resize(newWidth, newHeight);

        PixelsChanged?.Invoke();
    }

    public void ToIndexed(Palette palette, int width)
        => ApplyToLayers(data => BitmapService.QuantizeToPalette(data, width, palette));
    public void ToGrayscale()
        => ApplyToLayers(data => ImageConverterService.ToGrayscale(ImageConverterService.ToRgb(data)));
    public void ToGrayscaleAlpha() => ApplyToLayers(ImageConverterService.ToGrayscale);
    public void ToRgb() => ApplyToLayers(ImageConverterService.ToRgb);
    public void ToRedGreen() => ApplyToLayers(ImageConverterService.ToRedGreen);
    public void ToAlpha() => ApplyToLayers(ImageConverterService.ToAlpha);

    private void ApplyToLayers(Func<byte[], byte[]> transform)
    {
        foreach (var layer in Layers)
        {
            layer.Pixels.Replace(transform(layer.Pixels.ToPixels()));
            layer.NotifyPixelsChanged();
            layer.RequestThumbnailUpdate();
        }

        PixelsChanged?.Invoke();
    }

    public void ReplaceColor(Color oldColor, Color newColor)
    {
        var srcPacked = QuantizationService.Pack(oldColor.R, oldColor.G, oldColor.B, oldColor.A);
        var dstPacked = QuantizationService.Pack(newColor.R, newColor.G, newColor.B, newColor.A);
        if (srcPacked == dstPacked) return;

        var anyChanged = false;
        foreach (var layer in Layers)
        {
            var count = layer.Pixels.ReplaceColor(srcPacked, dstPacked);
            if (count == 0) continue;

            anyChanged = true;
            layer.NotifyPixelsChanged();
            layer.RequestThumbnailUpdate();
        }

        if (anyChanged)
            PixelsChanged?.Invoke();
    }

    public HashSet<uint> CollectUsedColors()
    {
        var used = new HashSet<uint>();
        foreach (var layer in Layers)
            layer.Pixels.CollectUsedColors(used);

        return used;
    }

    public void ClearUnusedColors(Palette? palette)
    {
        if (palette is null || palette.Colors.Count == 0) return;

        var used = CollectUsedColors();
        var colors = palette.Colors;
        var keep = new bool[colors.Count];
        var keptCount = 0;

        for (var i = 0; i < colors.Count; i++)
        {
            var color = colors[i];
            var isKept = color.A == 0 || used.Contains(LayerPixels.PackPremultiplied(color.ToSKColor()));
            keep[i] = isKept;

            if (isKept) 
                keptCount++;
        }

        if (keptCount == 0 || keptCount == colors.Count) return;

        var index = 0;
        palette.RemoveColorsWhere(_ => !keep[index++]);
    }

    public byte[] GetCompositePixelData(int width, int height) => LayerPixels.CompositePixels(Layers, width, height);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        var layers = new List<LayerModel>(Layers);
        foreach (var layer in layers)
            layer.Dispose();

        GC.SuppressFinalize(this);
    }
}
