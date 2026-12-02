using Pixeller.AppServices.Bitmap;
using Pixeller.AppServices.ImageProcessing;
using Pixeller.Models.Canvas;
using Pixeller.TileRasterEngine.Tiles;
using System;
using System.Collections.ObjectModel;

namespace Pixeller.AppServices.Canvas;

public class LayerManager
{
    public ObservableCollection<LayerModel> Layers { get; } = [];
    public LayerModel? ActiveLayer { get; set; }

    public LayerModel InitializeFirstLayer(int width, int height, byte[] pixelData, string layerName)
    {
        Layers.Clear();

        if (layerName == "")
            layerName = $"{LocalizationService.Get("Layer")} 1";

        var layer = new LayerModel(width, height, pixelData, layerName);
        Layers.Add(layer);
        ActiveLayer = layer;

        return layer;
    }

    public void ResizeLayers(int newWidth, int newHeight)
    {
        foreach (var layer in Layers)
            layer.Resize(newWidth, newHeight);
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
            layer.MarkThumbFullDirty();
            layer.NotifyPixelsChanged();
            layer.RequestThumbnailUpdate();
        }
    }

    public byte[] GetCompositePixelData(int width, int height)
        => LayerPixels.CompositePixels(Layers, width, height);
}
