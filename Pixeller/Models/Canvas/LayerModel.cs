using Pixeller.TileRasterEngine.Tiles;
using ReactiveUI.SourceGenerators;
using SkiaSharp;
using System;

namespace Pixeller.Models.Canvas;

public sealed partial class LayerModel : ReactiveObject, IDisposable, ILayerSource
{
    public LayerModel(int width, int height, byte[] data, string name)
        : this(width, height, LayerPixels.Import(data, width, height), name)
    {
    }

    public LayerModel(int width, int height, SKColor fillColor, string name)
        : this(width, height, LayerPixels.Uniform(width, height, fillColor), name)
    {
    }

    public LayerModel(int width, int height, string name)
        : this(width, height, new LayerPixels(width, height), name)
    {
    }

    internal LayerModel(int width, int height, LayerPixels pixels, string name)
    {
        Width = width;
        Height = height;
        Pixels = pixels;
        Name = name;
    }

    [Reactive] public partial int Width { get; set; }
    [Reactive] public partial int Height { get; set; }

    internal LayerPixels Pixels { get; }

    LayerPixels ILayerSource.Pixels => Pixels;

    [Reactive] public partial string Name { get; set; }
    [Reactive] public partial bool IsVisible { get; set; } = true;
    [Reactive] public partial float Opacity { get; set; } = 1.0f;
    [Reactive] public partial bool IsLocked { get; set; } = false;

    public event Action? ThumbnailUpdateRequested;
    internal void RequestThumbnailUpdate() => ThumbnailUpdateRequested?.Invoke();
    internal void NotifyPixelsChanged() => this.RaisePropertyChanged(nameof(Pixels));

    public void Resize(int newWidth, int newHeight)
    {
        if (newWidth == Width && newHeight == Height)
            return;

        Pixels.Resize(newWidth, newHeight);
        Width = newWidth;
        Height = newHeight;
        RequestThumbnailUpdate();
        this.RaisePropertyChanged(nameof(Pixels));
    }

    public void Dispose() => Pixels.Dispose();
}
