using Avalonia;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Pixeller.Rendering.Tiles;

public readonly record struct TileCoord(int X, int Y);

// Sparse tile storage; an absent entry means empty pixels.
internal sealed class TileGrid : IDisposable
{
    public const int TileSize = 256;
    public const int Border = 4;
    public const int TextureSize = TileSize + Border * 2;

    private readonly Dictionary<int, TileData> _tiles = [];

    public TileGrid(int width, int height)
    {
        Width = Math.Max(0, width);
        Height = Math.Max(0, height);
        Columns = Width == 0 ? 0 : (Width + TileSize - 1) / TileSize;
        Rows = Height == 0 ? 0 : (Height + TileSize - 1) / TileSize;
    }

    public int Width { get; }
    public int Height { get; }
    public int Columns { get; }
    public int Rows { get; }

    public int Count => _tiles.Count;

    public int Index(int tileX, int tileY) => tileY * Columns + tileX;

    public static void AddTilesInRect(HashSet<TileCoord> target, PixelRect rect, int width, int height)
    {
        var left = Math.Clamp(rect.X, 0, width);
        var top = Math.Clamp(rect.Y, 0, height);
        var right = Math.Clamp(rect.Right, 0, width);
        var bottom = Math.Clamp(rect.Bottom, 0, height);
        if (right <= left || bottom <= top)
            return;

        var tileX0 = left / TileSize;
        var tileY0 = top / TileSize;
        var tileX1 = (right - 1) / TileSize;
        var tileY1 = (bottom - 1) / TileSize;

        for (var tileY = tileY0; tileY <= tileY1; tileY++)
        {
            for (var tileX = tileX0; tileX <= tileX1; tileX++)
                target.Add(new TileCoord(tileX, tileY));
        }
    }

    public bool IsInside(int tileX, int tileY)
        => tileX >= 0 && tileY >= 0 && tileX < Columns && tileY < Rows;

    public TileData? Get(int tileX, int tileY)
        => IsInside(tileX, tileY) && _tiles.TryGetValue(Index(tileX, tileY), out var tile) ? tile : null;

    public void Set(int tileX, int tileY, TileData? tile)
    {
        if (!IsInside(tileX, tileY))
            return;

        var index = Index(tileX, tileY);
        if (_tiles.TryGetValue(index, out var previous))
        {
            if (ReferenceEquals(previous, tile))
                return;

            previous.Release();
        }

        if (tile is null)
            _tiles.Remove(index);
        else
            _tiles[index] = tile;
    }

    public IEnumerable<(int TileX, int TileY, TileData Tile)> Entries()
    {
        foreach (var (index, tile) in _tiles)
            yield return (index % Columns, index / Columns, tile);
    }

    // Copy-on-write: shares every tile until an edit forks it.
    public TileGrid Clone()
    {
        var copy = new TileGrid(Width, Height);
        copy._tiles.EnsureCapacity(_tiles.Count);
        foreach (var (index, tile) in _tiles)
        {
            if (tile.Retain())
                copy._tiles[index] = tile;
        }

        return copy;
    }

    public PixelRect Bounds(int tileX, int tileY)
    {
        var x0 = tileX * TileSize;
        var y0 = tileY * TileSize;
        return new PixelRect(x0, y0, Math.Min(Width, x0 + TileSize) - x0, Math.Min(Height, y0 + TileSize) - y0);
    }

    // Input is straight-alpha BGRA; stored tiles are premultiplied.
    public static TileGrid Import(byte[] data, int width, int height)
    {
        if (data.Length < (long)width * height * 4)
            throw new ArgumentException("The pixel buffer is smaller than the image.", nameof(data));

        var grid = new TileGrid(width, height);
        var tiles = new TileData?[grid.Columns * grid.Rows];

        Parallel.For(0, tiles.Length, index =>
        {
            var tileX = index % grid.Columns;
            var tileY = index / grid.Columns;
            tiles[index] = BuildTile(data, width, height, tileX, tileY);
        });

        for (var i = 0; i < tiles.Length; i++)
        {
            if (tiles[i] is { } tile)
                grid._tiles[i] = tile;
        }

        return grid;
    }

    public static unsafe TileGrid Import(SKBitmap bitmap)
    {
        var width = bitmap.Width;
        var height = bitmap.Height;
        var grid = new TileGrid(width, height);
        var tiles = new TileData?[grid.Columns * grid.Rows];
        var pixels = (byte*)bitmap.GetPixels();
        var rowBytes = bitmap.RowBytes;

        Parallel.For(0, tiles.Length, index =>
        {
            var tileX = index % grid.Columns;
            var tileY = index / grid.Columns;
            tiles[index] = BuildTilePremultiplied(pixels, rowBytes, width, height, tileX, tileY);
        });

        for (var i = 0; i < tiles.Length; i++)
        {
            if (tiles[i] is { } tile)
                grid._tiles[i] = tile;
        }

        return grid;
    }

    private static unsafe TileData? BuildTilePremultiplied(byte* data, int rowBytes, int width, int height, int tileX, int tileY)
    {
        var x0 = tileX * TileSize;
        var y0 = tileY * TileSize;
        var w = Math.Min(TileSize, width - x0);
        var h = Math.Min(TileSize, height - y0);
        if (w <= 0 || h <= 0)
            return null;

        var empty = true;
        var opaque = true;
        var solid = true;
        var first = 0u;
        var firstSet = false;

        done: for (var y = 0; y < h; y++)
        {
            var row = (uint*)(data + (y0 + y) * rowBytes);
            for (var x = 0; x < w; x++)
            {
                var value = row[x0 + x];
                var alpha = (byte)(value >> 24);

                if (alpha != 0)
                    empty = false;
                if (alpha != 255)
                    opaque = false;

                if (!firstSet)
                {
                    first = value;
                    firstSet = true;
                }
                else if (solid && value != first)
                    solid = false;

                if (!empty && !opaque && !solid)
                    break done;
            }
        }

        if (empty)
            return null;

        if (solid)
        {
            var alpha = (byte)(first >> 24);
            var divisor = Math.Max(1, (int)alpha);
            var color = new SKColor(
                (byte)Math.Min(255, (int)((first >> 16) & 0xFF) * 255 / divisor),
                (byte)Math.Min(255, (int)((first >> 8) & 0xFF) * 255 / divisor),
                (byte)Math.Min(255, (int)(first & 0xFF) * 255 / divisor),
                alpha);
            return TileData.Solid(color);
        }

        var buffer = new byte[TextureSize * TextureSize * 4];
        var dstRowBytes = TextureSize * 4;

        for (var y = 0; y < TextureSize; y++)
        {
            var srcY = Math.Clamp(y0 + y - Border, 0, height - 1);
            var srcRow = (uint*)(data + srcY * rowBytes);
            var dstRow = y * dstRowBytes;
            for (var x = 0; x < TextureSize; x++)
            {
                var srcX = Math.Clamp(x0 + x - Border, 0, width - 1);
                var value = srcRow[srcX];
                var dst = dstRow + x * 4;
                buffer[dst] = (byte)value;
                buffer[dst + 1] = (byte)(value >> 8);
                buffer[dst + 2] = (byte)(value >> 16);
                buffer[dst + 3] = (byte)(value >> 24);
            }
        }

        var info = new SKImageInfo(TextureSize, TextureSize, SKColorType.Bgra8888, SKAlphaType.Premul);
        var image = SKImage.FromPixelCopy(info, buffer, dstRowBytes);
        return TileData.Textured(new TileTexture(image), opaque);
    }

    private static TileData? BuildTile(byte[] data, int width, int height, int tileX, int tileY)
    {
        var x0 = tileX * TileSize;
        var y0 = tileY * TileSize;
        var w = Math.Min(TileSize, width - x0);
        var h = Math.Min(TileSize, height - y0);
        if (w <= 0 || h <= 0)
            return null;

        var empty = true;
        var opaque = true;
        var solid = true;
        uint first = 0;
        var firstSet = false;

        done: for (var y = 0; y < h; y++)
        {
            var row = ((y0 + y) * width + x0) * 4;
            var pixels = MemoryMarshal.Cast<byte, uint>(data.AsSpan(row, w * 4));
            for (var i = 0; i < pixels.Length; i++)
            {
                var value = pixels[i];
                var alpha = (byte)(value >> 24);

                if (alpha != 0)
                    empty = false;
                if (alpha != 255)
                    opaque = false;

                if (!firstSet)
                {
                    first = value;
                    firstSet = true;
                }
                else if (solid && value != first)
                    solid = false;

                if (!empty && !opaque && !solid)
                    break done;
            }
        }

        if (empty)
            return null;

        if (solid)
        {
            var color = new SKColor(
                (byte)((first >> 16) & 0xFF),
                (byte)((first >> 8) & 0xFF),
                (byte)(first & 0xFF),
                (byte)(first >> 24));
            return TileData.Solid(color);
        }

        var info = new SKImageInfo(TextureSize, TextureSize, SKColorType.Bgra8888, SKAlphaType.Premul);
        var buffer = new byte[TextureSize * TextureSize * 4];
        var rowBytes = TextureSize * 4;

        for (var y = 0; y < TextureSize; y++)
        {
            var srcY = Math.Clamp(y0 + y - Border, 0, height - 1);
            var dstRow = y * rowBytes;
            for (var x = 0; x < TextureSize; x++)
            {
                var srcX = Math.Clamp(x0 + x - Border, 0, width - 1);
                var src = (srcY * width + srcX) * 4;
                var dst = dstRow + x * 4;
                var alpha = data[src + 3];
                buffer[dst] = (byte)((data[src] * alpha + 127) / 255);
                buffer[dst + 1] = (byte)((data[src + 1] * alpha + 127) / 255);
                buffer[dst + 2] = (byte)((data[src + 2] * alpha + 127) / 255);
                buffer[dst + 3] = alpha;
            }
        }

        var image = SKImage.FromPixelCopy(info, buffer, rowBytes);
        return TileData.Textured(new TileTexture(image), opaque);
    }

    public void Dispose()
    {
        foreach (var tile in _tiles.Values)
            tile.Release();

        _tiles.Clear();
    }
}
