using Avalonia;
using Pixeller.AppServices.Bitmap;
using Pixeller.Models.Canvas;
using SkiaSharp;
using System;
using System.Collections.Generic;

namespace Pixeller.Rendering;

/// <summary>
/// Keeps a CPU staging bitmap and an immutable Skia image for every 256x256
/// tile of a layer. Each image carries a one-pixel border from the neighbouring
/// source pixels so linear downscaling can sample across tile seams without a
/// gap. A brush stroke updates only the affected tiles; the image snapshot is
/// replaced after the copy, so Skia never has to trust a mutable bitmap whose
/// GPU cache may still contain the previous frame.
/// </summary>
internal sealed class SkiaLayerCache : IDisposable
{
    public const int TileSize = 256;
    private const int TileBorder = 1;

    private SKBitmap?[] _bitmaps = [];
    private SKImage?[] _images = [];
    private PixelRect[] _imageBounds = [];
    private readonly List<SKImage> _retiredImages = [];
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

    public bool Ensure(LayerModel layer, bool forceFull = false)
    {
        if (_width != layer.Width || _height != layer.Height)
            Rebuild(layer);

        var full = forceFull || !ReferenceEquals(_data, layer.Data) || _images.Length == 0;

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
        var expanded = new PixelRect(
            Math.Max(0, left - TileBorder),
            Math.Max(0, top - TileBorder),
            Math.Min(_width, right + TileBorder) - Math.Max(0, left - TileBorder),
            Math.Min(_height, bottom + TileBorder) - Math.Max(0, top - TileBorder));

        for (var tileY = tileY0; tileY <= tileY1; tileY++)
        {
            for (var tileX = tileX0; tileX <= tileX1; tileX++)
            {
                var index = tileY * _columns + tileX;
                var imageBounds = _imageBounds[index];
                var bitmap = _bitmaps[index];

                PixelRect copyRect;
                if (bitmap is null)
                {
                    bitmap = _bitmaps[index] = CreateTile(imageBounds.Width, imageBounds.Height);
                    copyRect = imageBounds;
                }
                else
                {
                    var copyLeft = Math.Max(expanded.X, imageBounds.X);
                    var copyTop = Math.Max(expanded.Y, imageBounds.Y);
                    var copyRight = Math.Min(expanded.Right, imageBounds.Right);
                    var copyBottom = Math.Min(expanded.Bottom, imageBounds.Bottom);
                    copyRect = new PixelRect(copyLeft, copyTop, copyRight - copyLeft, copyBottom - copyTop);
                }

                if (copyRect.Width <= 0 || copyRect.Height <= 0)
                    continue;

                BitmapService.CopyRows(data, layer.Width, bitmap, imageBounds, copyRect);

                var image = SKImage.FromPixelCopy(
                    new SKImageInfo(imageBounds.Width, imageBounds.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul),
                    bitmap.GetPixelSpan());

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

    private void Rebuild(LayerModel layer)
    {
        DisposeResources();

        _width = Math.Max(0, layer.Width);
        _height = Math.Max(0, layer.Height);
        _columns = _width == 0 ? 0 : (_width + TileSize - 1) / TileSize;
        _rows = _height == 0 ? 0 : (_height + TileSize - 1) / TileSize;
        _bitmaps = new SKBitmap?[_columns * _rows];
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

    private static SKBitmap CreateTile(int width, int height) =>
        new(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul));

    private void DisposeResources()
    {
        foreach (var bitmap in _bitmaps)
            bitmap?.Dispose();

        foreach (var image in _images)
            image?.Dispose();

        foreach (var image in _retiredImages)
            image.Dispose();

        _retiredImages.Clear();
    }

    public void Dispose()
    {
        DisposeResources();
        _bitmaps = [];
        _images = [];
    }
}