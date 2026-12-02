using Pixeller.TileRasterEngine.Tiles;
using ReactiveUI.SourceGenerators;
using System;
using System.Collections.Generic;

namespace Pixeller.Models.Canvas;

public sealed partial class LayerModel : ReactiveObject, IDisposable, ILayerSource
{
    // ClearThumbDirty starts the next cycle, so a burst bumps the version once per tile.
    private readonly HashSet<TileCoord> _thumbDirtyTiles = [];

    public LayerModel(int width, int height, byte[] data, string name)
        : this(width, height, LayerPixels.Import(data, width, height), name)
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

    public int ThumbVersion { get; private set; }
    public event Action? ThumbnailUpdateRequested;

    internal void MarkThumbDirty(IEnumerable<TileCoord> tiles)
    {
        var changed = false;
        foreach (var tile in tiles)
            changed |= _thumbDirtyTiles.Add(tile);

        if (changed)
        {
            ThumbVersion++;
            this.RaisePropertyChanged(nameof(ThumbVersion));
        }
    }

    internal void MarkThumbFullDirty()
    {
        _thumbDirtyTiles.Clear();
        ThumbVersion++;
        this.RaisePropertyChanged(nameof(ThumbVersion));
    }

    internal void ClearThumbDirty() => _thumbDirtyTiles.Clear();
    internal void RequestThumbnailUpdate() => ThumbnailUpdateRequested?.Invoke();
    internal void NotifyPixelsChanged() => this.RaisePropertyChanged(nameof(Pixels));

    public void Resize(int newWidth, int newHeight)
    {
        if (newWidth == Width && newHeight == Height)
            return;

        Pixels.Resize(newWidth, newHeight);
        Width = newWidth;
        Height = newHeight;
        MarkThumbFullDirty();
        this.RaisePropertyChanged(nameof(Pixels));
    }

    public void Dispose() => Pixels.Dispose();
}
