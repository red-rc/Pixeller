using Avalonia;
using Pixeller.Models.Canvas;
using SkiaSharp;
using System;
using System.Collections.Generic;

namespace Pixeller.Rendering;

/// <summary>
/// Keeps an immutable Skia image for every tile of a layer. Each image carries a
/// one-pixel border from the neighbouring source pixels so linear sampling can
/// read across tile seams without a gap. A brush stroke rebuilds only the
/// affected tiles; the staging buffer is temporary, so the cache does not hold a
/// second full copy of the layer in addition to the images.
/// </summary>
internal sealed class SkiaLayerCache : IDisposable
{
    public const int TileSize = 512;
    private const int TileBorder = 1;

    private SKImage?[] _images = [];
    private PixelRect[] _imageBounds = [];
    private readonly List<SKImage> _retiredImages = [];
    private byte[]? _tileBuffer;
    private byte[]? _data;
    private int _width;
    private int _height;
    private int _columns;
    private int _rows;

    public int Width => _width;
    public int Height => _height;
    public int Columns => _columns;
    public int Rows => _rows;
    public SKImage?[] Images => _images;

    public bool Ensure(LayerModel layer)
    {
        if (_width != layer.Width || _height != layer.Height)
            Rebuild(layer);

        var full = !ReferenceEquals(_data, layer.Data) || _images.Length == 0;

        if (full)
            Update(layer, new PixelRect(0, 0, layer.Width, layer.Height));

        return full;
    }

    public void Update(LayerModel layer, PixelRect rect)
    {
        if (layer.Width <= 0 || layer.Height <= 0)
            return;

        if (_width != layer.Width || _height != layer.Height)
            Rebuild(layer);

        var data = layer.Data;
        if (data.Length < (long)layer.Width * layer.Height * 4)
            return;

        var left = Math.Clamp(rect.X, 0, layer.Width);
        var top = Math.Clamp(rect.Y, 0, layer.Height);
        var right = Math.Clamp(rect.Right, 0, layer.Width);
        var bottom = Math.Clamp(rect.Bottom, 0, layer.Height);
        if (right <= left || bottom <= top)
            return;

        var tileX0 = Math.Max(0, (left - TileBorder) / TileSize);
        var tileX1 = Math.Min(_columns - 1, (right + TileBorder - 1) / TileSize);
        var tileY0 = Math.Max(0, (top - TileBorder) / TileSize);
        var tileY1 = Math.Min(_rows - 1, (bottom + TileBorder - 1) / TileSize);

        for (var tileY = tileY0; tileY <= tileY1; tileY++)
        {
            for (var tileX = tileX0; tileX <= tileX1; tileX++)
            {
                var index = tileY * _columns + tileX;
                var imageBounds = _imageBounds[index];
                if (imageBounds.Width <= 0 || imageBounds.Height <= 0)
                    continue;

                var pixels = GetTilePixels(data, layer.Width, imageBounds);
                var info = new SKImageInfo(
                    imageBounds.Width,
                    imageBounds.Height,
                    SKColorType.Bgra8888,
                    SKAlphaType.Unpremul);
                var image = SKImage.FromPixelCopy(info, pixels, imageBounds.Width * 4);

                if (_images[index] is SKImage previous)
                    _retiredImages.Add(previous);

                _images[index] = image;
            }
        }

        _data = data;
    }

    /// <summary>
    /// Releases images replaced during the previous frame. The custom draw
    /// operation from that frame may still be queued in the compositor.
    /// </summary>
    public void ReleaseRetiredImages()
    {
        foreach (var image in _retiredImages)
            image.Dispose();

        _retiredImages.Clear();
    }

    private ReadOnlySpan<byte> GetTilePixels(byte[] data, int strideW, PixelRect bounds)
    {
        var length = bounds.Width * bounds.Height * 4;
        if (_tileBuffer is null || _tileBuffer.Length < length)
            _tileBuffer = new byte[length];

        var dst = _tileBuffer.AsSpan(0, length);
        var rowBytes = bounds.Width * 4;

        for (var y = 0; y < bounds.Height; y++)
        {
            var srcOffset = ((bounds.Y + y) * strideW + bounds.X) * 4;
            data.AsSpan(srcOffset, rowBytes).CopyTo(dst.Slice(y * rowBytes, rowBytes));
        }

        return dst;
    }

    private void Rebuild(LayerModel layer)
    {
        DisposeResources();

        _width = Math.Max(0, layer.Width);
        _height = Math.Max(0, layer.Height);
        _columns = _width == 0 ? 0 : (_width + TileSize - 1) / TileSize;
        _rows = _height == 0 ? 0 : (_height + TileSize - 1) / TileSize;
        _images = new SKImage?[_columns * _rows];
        _imageBounds = new PixelRect[_columns * _rows];

        for (var row = 0; row < _rows; row++)
        {
            for (var column = 0; column < _columns; column++)
                _imageBounds[row * _columns + column] = GetImageBounds(column, row);
        }

        _data = null;
    }

    private PixelRect GetImageBounds(int column, int row)
    {
        var srcLeft = column * TileSize;
        var srcTop = row * TileSize;
        var srcRight = Math.Min(_width, srcLeft + TileSize);
        var srcBottom = Math.Min(_height, srcTop + TileSize);

        var left = Math.Max(0, srcLeft - TileBorder);
        var top = Math.Max(0, srcTop - TileBorder);
        var right = Math.Min(_width, srcRight + TileBorder);
        var bottom = Math.Min(_height, srcBottom + TileBorder);

        return new PixelRect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    private void DisposeResources()
    {
        foreach (var image in _images)
            image?.Dispose();

        foreach (var image in _retiredImages)
            image.Dispose();

        _retiredImages.Clear();
    }

    public void Dispose()
    {
        DisposeResources();
        _images = [];
        _imageBounds = [];
    }
}
