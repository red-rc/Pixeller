using Avalonia;
using SkiaSharp;
using System.Runtime.InteropServices;

namespace Pixeller.TileRasterEngine.Tiles;

// Layer pixels: sparse tile grid plus pixel readback for export, clipboard and thumbnails.
public sealed class LayerPixels : IDisposable
{
    public LayerPixels(int width, int height) => Grid = new TileGrid(width, height);
    private LayerPixels(TileGrid grid) => Grid = grid;

    public TileGrid Grid { get; private set; }
    public int Width => Grid.Width;
    public int Height => Grid.Height;
    public bool IsEmpty => Grid.Count == 0;

    public static LayerPixels Import(byte[] data, int width, int height) => new(TileGrid.Import(data, width, height));
    public static LayerPixels Uniform(int width, int height, SKColor fillColor) => new(TileGrid.Uniform(width, height, fillColor));
    public LayerPixels Clone() => new(Grid.Clone());

    private TilePainter.PaintStroke? _stroke;

    public void BeginStroke(SKColor color, bool erase = false, byte eraseStrength = 255)
    {
        _stroke?.Dispose();
        _stroke = new TilePainter.PaintStroke(Grid, color, erase, eraseStrength);
    }

    public void CancelStroke()
    {
        _stroke?.Dispose();
        _stroke = null;
    }

    public void AddStrokePixels(IReadOnlyList<PixelPoint> points) => _stroke?.Add(points);
    public void FlushStroke() => _stroke?.Flush();
    public bool IsStroking => _stroke is not null;
    internal TileData? GetPreviewTile(int index) => _stroke?.GetPreviewTile(index);

    public TileCoord[] EndStroke()
    {
        if (_stroke is null)
            return [];

        var dirty = _stroke.Finish();
        _stroke.Dispose();
        _stroke = null;
        return dirty;
    }

    public SKColor ColorAt(PixelPoint point)
    {
        if (point.X < 0 || point.Y < 0 || point.X >= Width || point.Y >= Height)
            return SKColors.Transparent;

        var tileX = point.X / TileGrid.TileSize;
        var tileY = point.Y / TileGrid.TileSize;
        var tile = Grid.Get(tileX, tileY);

        // Hold the tile across the read; a plan or stroke flush can otherwise dispose it mid-read.
        if (tile is null || !tile.Retain())
            return SKColors.Transparent;

        try
        {
            if (tile.TileKind == TileData.Kind.Solid)
                return tile.SolidColor;

            if (tile.Texture is null)
                return SKColors.Transparent;

            var bounds = Grid.Bounds(tileX, tileY);
            using var bitmap = new SKBitmap(new SKImageInfo(1, 1, SKColorType.Bgra8888, SKAlphaType.Premul));
            return ReadPixel(tile, point.X - bounds.X + TileGrid.Border, point.Y - bounds.Y + TileGrid.Border, bitmap);
        }
        finally
        {
            tile.Release();
        }
    }

    public byte[] CreateThumbnail(int dstW, int dstH)
    {
        var result = new byte[Math.Max(0, dstW) * Math.Max(0, dstH) * 4];
        if (dstW <= 0 || dstH <= 0 || IsEmpty || Width <= 0 || Height <= 0)
            return result;

        using var scratch = new SKBitmap(new SKImageInfo(1, 1, SKColorType.Bgra8888, SKAlphaType.Premul));
        var scaleX = Width / (double)dstW;
        var scaleY = Height / (double)dstH;

        // Below ~8 document pixels per texel the cached preview is too coarse; read base pixels.
        var texelsPerThumb =
            TileGrid.TextureSize / (double)TileTexture.ThumbnailSize;
        var useTileThumbnail = scaleX >= texelsPerThumb && scaleY >= texelsPerThumb;

        for (var y = 0; y < dstH; y++)
        {
            var srcY0 = (int)(y * scaleY);
            var srcY1 = Math.Max(srcY0 + 1, (int)((y + 1) * scaleY));
            for (var x = 0; x < dstW; x++)
            {
                var srcX0 = (int)(x * scaleX);
                var srcX1 = Math.Max(srcX0 + 1, (int)((x + 1) * scaleX));

                ulong sumB = 0, sumG = 0, sumR = 0, sumA = 0;
                for (var sy = 0; sy < 3; sy++)
                {
                    var srcY = Math.Clamp(srcY0 + (srcY1 - srcY0) * (2 * sy + 1) / 6, 0, Height - 1);
                    for (var sx = 0; sx < 3; sx++)
                    {
                        var srcX = Math.Clamp(srcX0 + (srcX1 - srcX0) * (2 * sx + 1) / 6, 0, Width - 1);
                        var color = ReadThumbPixel(srcX, srcY, scratch, useTileThumbnail);
                        var alpha = (ulong)color.Alpha;
                        sumB += (ulong)color.Blue * alpha;
                        sumG += (ulong)color.Green * alpha;
                        sumR += (ulong)color.Red * alpha;
                        sumA += alpha;
                    }
                }

                var index = (y * dstW + x) * 4;
                if (sumA == 0)
                    continue;

                result[index] = (byte)(sumB / sumA);
                result[index + 1] = (byte)(sumG / sumA);
                result[index + 2] = (byte)(sumR / sumA);
                result[index + 3] = (byte)(sumA / 9);
            }
        }

        return result;
    }

    private SKColor ReadThumbPixel(int x, int y, SKBitmap scratch, bool useTileThumbnail)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height)
            return SKColors.Transparent;

        var tileX = x / TileGrid.TileSize;
        var tileY = y / TileGrid.TileSize;
        var tile = Grid.Get(tileX, tileY);
        if (tile is null)
            return SKColors.Transparent;

        if (tile.TileKind == TileData.Kind.Solid)
            return tile.SolidColor;

        if (tile.Texture is not { } texture)
            return SKColors.Transparent;

        if (!useTileThumbnail)
            return ReadPixel(x, y, scratch);

        var thumbnail = texture.GetThumbnailBitmap();
        if (thumbnail is null)
            return ReadPixel(x, y, scratch);

        var bounds = Grid.Bounds(tileX, tileY);
        var localX = Math.Clamp(
            (x - bounds.X + TileGrid.Border) * thumbnail.Width / TileGrid.TextureSize,
            0,
            thumbnail.Width - 1);
        var localY = Math.Clamp(
            (y - bounds.Y + TileGrid.Border) * thumbnail.Height / TileGrid.TextureSize,
            0,
            thumbnail.Height - 1);
        return thumbnail.GetPixel(localX, localY);
    }

    private SKColor ReadPixel(int x, int y, SKBitmap scratch)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height)
            return SKColors.Transparent;

        var tileX = x / TileGrid.TileSize;
        var tileY = y / TileGrid.TileSize;
        var tile = Grid.Get(tileX, tileY);
        if (tile is null)
            return SKColors.Transparent;

        if (tile.TileKind == TileData.Kind.Solid)
            return tile.SolidColor;

        if (tile.Texture is null)
            return SKColors.Transparent;

        var bounds = Grid.Bounds(tileX, tileY);
        return ReadPixel(tile, x - bounds.X + TileGrid.Border, y - bounds.Y + TileGrid.Border, scratch);
    }

    private static SKColor ReadPixel(TileData tile, int x, int y, SKBitmap scratch)
        => tile.Texture is { } texture &&
           texture.Image.ReadPixels(scratch.Info, scratch.GetPixels(), scratch.RowBytes, x, y)
            ? scratch.GetPixel(0, 0)
            : SKColors.Transparent;

    // Straight-alpha matching: transparent pixels match each other, others must match exactly.
    public PixelRect? Fill(PixelPoint start, SKColor color)
    {
        if (start.X < 0 || start.Y < 0 || start.X >= Width || start.Y >= Height)
            return null;

        var dstPacked = PackStraight(color);
        // Same colour TilePainter.Create stores for an empty result, so direct solid writes match it.
        var dstColor = (dstPacked >> 24) == 0
            ? new SKColor(0, 0, 0, 0)
            : UnpackStraight(dstPacked);
        var buffer = new byte[TileGrid.TileSize * TileGrid.TileSize * 4];
        var visited = new Dictionary<TileCoord, FillVisit>();
        var pending = new Dictionary<TileCoord, List<int>>();
        var queued = new HashSet<TileCoord>();
        var filledUniformTiles = new HashSet<TileCoord>();
        var uniformWork = new Stack<TileCoord>();
        var queue = new Queue<TileCoord>();
        var stack = new Stack<int>();

        var startCoord = new TileCoord(start.X / TileGrid.TileSize, start.Y / TileGrid.TileSize);
        var startBounds = Grid.Bounds(startCoord.X, startCoord.Y);
        var startLocal = (start.Y - startBounds.Y) * TileGrid.TileSize + start.X - startBounds.X;
        var startTile = Grid.Get(startCoord.X, startCoord.Y);
        var startTileW = 0;
        var startTileH = 0;
        var startBufferLoaded = false;
        uint srcPacked;
        if (startTile is null || startTile.TileKind == TileData.Kind.Solid)
        {
            // Same packed value LoadTilePixels writes for absent and Solid tiles, without the tile buffer.
            srcPacked = startTile is null ? 0u : PackStraight(startTile.SolidColor);
        }
        else
        {
            LoadTilePixels(startCoord, buffer, out startTileW, out startTileH);
            startBufferLoaded = true;
            srcPacked = ReadPacked(buffer, startLocal);
        }

        if (srcPacked == dstPacked)
            return null;

        Mark(startCoord, startLocal);
        QueueSeed(startCoord, start.Y * Width + start.X);

        var minX = start.X;
        var maxX = start.X;
        var minY = start.Y;
        var maxY = start.Y;

        while (queue.Count > 0)
        {
            var coord = queue.Dequeue();
            queued.Remove(coord);
            if (!pending.Remove(coord, out var seeds))
                continue;
            if (filledUniformTiles.Contains(coord))
                continue;

            var bounds = Grid.Bounds(coord.X, coord.Y);
            int tileW;
            int tileH;
            if (startBufferLoaded && coord == startCoord)
            {
                tileW = startTileW;
                tileH = startTileH;
                startBufferLoaded = false;
            }
            else
                LoadTilePixels(coord, buffer, out tileW, out tileH);

            var visit = visited[coord];
            var queriedTile = new TileCoord(-1, -1);
            TileData? queriedTileData = null;
            var queriedTileFilled = false;

            stack.Clear();
            foreach (var global in seeds)
            {
                var x = global % Width;
                var y = global / Width;
                var local = (y - bounds.Y) * TileGrid.TileSize + x - bounds.X;
                if (!Matches(ReadPacked(buffer, local), srcPacked))
                    continue;

                stack.Push(local);
            }

            var changedMinX = int.MaxValue;
            var changedMinY = int.MaxValue;
            var changedMaxX = int.MinValue;
            var changedMaxY = int.MinValue;

            while (stack.Count > 0)
            {
                var local = stack.Pop();

                var localX = local % TileGrid.TileSize;
                var localY = local / TileGrid.TileSize;
                var globalX = bounds.X + localX;
                var globalY = bounds.Y + localY;
                var pixelTile = new TileCoord(globalX / TileGrid.TileSize, globalY / TileGrid.TileSize);

                if (pixelTile != queriedTile)
                {
                    queriedTile = pixelTile;
                    queriedTileData = Grid.Get(pixelTile.X, pixelTile.Y);
                    queriedTileFilled = filledUniformTiles.Contains(pixelTile);
                }

                if (queriedTileFilled)
                    continue;

                if (queriedTileData is null || queriedTileData.TileKind == TileData.Kind.Solid)
                {
                    var uniformPacked = queriedTileData is null ? 0u : PackStraight(queriedTileData.SolidColor);
                    if (Matches(uniformPacked, srcPacked))
                    {
                        FastFillUniform(pixelTile);
                        queriedTileFilled = true;
                        continue;
                    }
                }

                WritePacked(buffer, local, dstPacked);

                if (globalX < changedMinX) changedMinX = globalX;
                if (globalX > changedMaxX) changedMaxX = globalX;
                if (globalY < changedMinY) changedMinY = globalY;
                if (globalY > changedMaxY) changedMaxY = globalY;

                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (dx != 0 && dy != 0 || dx == 0 && dy == 0)
                            continue;

                        var nx = localX + dx;
                        var ny = localY + dy;

                        if ((uint)nx < (uint)tileW && (uint)ny < (uint)tileH)
                        {
                            var next = ny * TileGrid.TileSize + nx;
                            if (!visit.Mark(next))
                                continue;

                            if (Matches(ReadPacked(buffer, next), srcPacked))
                                stack.Push(next);
                            continue;
                        }

                        var neighborX = globalX + dx;
                        var neighborY = globalY + dy;
                        if ((uint)neighborX >= (uint)Width || (uint)neighborY >= (uint)Height)
                            continue;

                        var neighborCoord = new TileCoord(
                            neighborX / TileGrid.TileSize,
                            neighborY / TileGrid.TileSize);
                        if (filledUniformTiles.Contains(neighborCoord))
                            continue;

                        var neighborBounds = Grid.Bounds(neighborCoord.X, neighborCoord.Y);
                        var neighborLocal =
                            (neighborY - neighborBounds.Y) * TileGrid.TileSize +
                            neighborX - neighborBounds.X;

                        if (!Mark(neighborCoord, neighborLocal))
                            continue;

                        QueueSeed(neighborCoord, neighborY * Width + neighborX);
                    }
                }
            }

            if (changedMinX == int.MaxValue)
                continue;

            var changed = new PixelRect(
                changedMinX,
                changedMinY,
                changedMaxX - changedMinX + 1,
                changedMaxY - changedMinY + 1);
            TilePainter.FillTile(Grid, coord.X, coord.Y, changed, PremultiplyRegion(buffer, changed, bounds));

            if (changedMinX < minX) minX = changedMinX;
            if (changedMinY < minY) minY = changedMinY;
            if (changedMaxX > maxX) maxX = changedMaxX;
            if (changedMaxY > maxY) maxY = changedMaxY;
        }

        return new PixelRect(minX, minY, maxX - minX + 1, maxY - minY + 1);

        void FastFillUniform(TileCoord startTileCoord)
        {
            if (!filledUniformTiles.Add(startTileCoord))
                return;

            uniformWork.Clear();
            uniformWork.Push(startTileCoord);

            while (uniformWork.Count > 0)
            {
                var tileCoord = uniformWork.Pop();
                var fillBounds = Grid.Bounds(tileCoord.X, tileCoord.Y);
                if (fillBounds.Width <= 0 || fillBounds.Height <= 0)
                    continue;

                Grid.Set(tileCoord.X, tileCoord.Y, TileData.Solid(dstColor));

                if (fillBounds.X < minX) minX = fillBounds.X;
                if (fillBounds.Y < minY) minY = fillBounds.Y;
                var tileMaxX = fillBounds.X + fillBounds.Width - 1;
                var tileMaxY = fillBounds.Y + fillBounds.Height - 1;
                if (tileMaxX > maxX) maxX = tileMaxX;
                if (tileMaxY > maxY) maxY = tileMaxY;

                // FillTile ran this for the same full-tile rect, refreshing textured aprons of neighbours.
                TilePainter.SyncBorders(Grid, tileCoord.X, tileCoord.Y, fillBounds);

                TryFillNeighbour(tileCoord.X - 1, tileCoord.Y, fillBounds, -1, 0);
                TryFillNeighbour(tileCoord.X + 1, tileCoord.Y, fillBounds, 1, 0);
                TryFillNeighbour(tileCoord.X, tileCoord.Y - 1, fillBounds, 0, -1);
                TryFillNeighbour(tileCoord.X, tileCoord.Y + 1, fillBounds, 0, 1);
            }
        }

        void TryFillNeighbour(int neighbourX, int neighbourY, PixelRect tileBounds, int dx, int dy)
        {
            if (!Grid.IsInside(neighbourX, neighbourY))
                return;

            var neighbourCoord = new TileCoord(neighbourX, neighbourY);
            if (filledUniformTiles.Contains(neighbourCoord))
                return;

            var neighbourTile = Grid.Get(neighbourX, neighbourY);
            if (neighbourTile is not null && neighbourTile.TileKind != TileData.Kind.Solid)
            {
                // Textured neighbour: seed its pixels along the shared edge so the per-pixel path picks up matches.
                var neighbourBounds = Grid.Bounds(neighbourX, neighbourY);
                if (neighbourBounds.Width <= 0 || neighbourBounds.Height <= 0)
                    return;

                if (dx != 0)
                {
                    var x = dx > 0 ? tileBounds.X + tileBounds.Width : tileBounds.X - 1;
                    var localX = x - neighbourBounds.X;
                    for (var y = tileBounds.Y; y < tileBounds.Y + tileBounds.Height; y++)
                    {
                        var local = (y - neighbourBounds.Y) * TileGrid.TileSize + localX;
                        if (Mark(neighbourCoord, local))
                            QueueSeed(neighbourCoord, y * Width + x);
                    }
                }
                else
                {
                    var y = dy > 0 ? tileBounds.Y + tileBounds.Height : tileBounds.Y - 1;
                    var localY = y - neighbourBounds.Y;
                    for (var x = tileBounds.X; x < tileBounds.X + tileBounds.Width; x++)
                    {
                        var local = localY * TileGrid.TileSize + x - neighbourBounds.X;
                        if (Mark(neighbourCoord, local))
                            QueueSeed(neighbourCoord, y * Width + x);
                    }
                }

                return;
            }

            var neighbourPacked = neighbourTile is null ? 0u : PackStraight(neighbourTile.SolidColor);
            if (!Matches(neighbourPacked, srcPacked))
                return;

            if (filledUniformTiles.Add(neighbourCoord))
                uniformWork.Push(neighbourCoord);
        }

        void QueueSeed(TileCoord coord, int global)
        {
            if (!pending.TryGetValue(coord, out var list))
                pending[coord] = list = [];

            list.Add(global);
            if (queued.Add(coord))
                queue.Enqueue(coord);
        }

        bool Mark(TileCoord coord, int local)
        {
            if (!visited.TryGetValue(coord, out var visit))
                visited[coord] = visit = new FillVisit();

            return visit.Mark(local);
        }
    }

    private sealed class FillVisit
    {
        private readonly ulong[] _bits = new ulong[
            (TileGrid.TileSize * TileGrid.TileSize + 63) / 64];

        public bool Mark(int local)
        {
            var word = local >> 6;
            var bit = 1UL << (local & 63);
            if ((_bits[word] & bit) != 0)
                return false;

            _bits[word] |= bit;
            return true;
        }
    }

    private static bool Matches(uint packed, uint srcPacked)
        => (srcPacked >> 24) == 0
            ? (packed >> 24) == 0
            : packed == srcPacked;

    private static uint ReadPacked(byte[] buffer, int local)
        => MemoryMarshal.Cast<byte, uint>(buffer.AsSpan(local * 4, 4))[0];

    private static void WritePacked(byte[] buffer, int local, uint value)
        => MemoryMarshal.Cast<byte, uint>(buffer.AsSpan(local * 4, 4))[0] = value;

    private static uint PackStraight(SKColor color)
        => (uint)color.Blue |
            ((uint)color.Green << 8) |
            ((uint)color.Red << 16) |
            ((uint)color.Alpha << 24);

    private static SKColor UnpackStraight(uint packed)
        => new(
            (byte)(packed >> 16),
            (byte)(packed >> 8),
            (byte)packed,
            (byte)(packed >> 24));

    private static uint Premultiply(uint packed)
    {
        var alpha = (byte)(packed >> 24);
        if (alpha == 0) return 0;
        if (alpha == 255) return packed;

        var blue = (uint)(((int)(packed & 0xFF) * alpha + 127) / 255);
        var green = (uint)(((int)((packed >> 8) & 0xFF) * alpha + 127) / 255);
        var red = (uint)(((int)((packed >> 16) & 0xFF) * alpha + 127) / 255);
        return blue | (green << 8) | (red << 16) | ((uint)alpha << 24);
    }

    public static uint PackPremultiplied(SKColor color) => Premultiply(PackStraight(color));

    private void LoadTilePremulPixels(TileCoord coord, byte[] buffer, out int tileW, out int tileH)
    {
        var bounds = Grid.Bounds(coord.X, coord.Y);
        tileW = Math.Max(0, bounds.Width);
        tileH = Math.Max(0, bounds.Height);

        for (var y = 0; y < tileH; y++)
            Array.Clear(buffer, y * TileGrid.TileSize * 4, tileW * 4);

        var tile = Grid.Get(coord.X, coord.Y);
        if (tile is null || tileW <= 0 || tileH <= 0)
            return;

        if (tile.TileKind == TileData.Kind.Solid)
        {
            var packed = PackPremultiplied(tile.SolidColor);
            for (var y = 0; y < tileH; y++)
            {
                var row = MemoryMarshal.Cast<byte, uint>(
                    buffer.AsSpan(y * TileGrid.TileSize * 4, tileW * 4));
                row.Fill(packed);
            }

            return;
        }

        if (tile.Texture is not { } texture)
            return;

        using var bitmap = SKBitmap.FromImage(texture.Image);
        var pixels = bitmap.GetPixelSpan();
        var rowBytes = bitmap.RowBytes;
        var bufferRowBytes = TileGrid.TileSize * 4;

        for (var y = 0; y < tileH; y++)
        {
            var srcRow = pixels[((TileGrid.Border + y) * rowBytes + TileGrid.Border * 4)..];
            var src = MemoryMarshal.Cast<byte, uint>(srcRow);
            var dstRow = MemoryMarshal.Cast<byte, uint>(
                buffer.AsSpan(y * bufferRowBytes, tileW * 4));
            src[..tileW].CopyTo(dstRow);
        }
    }

    private static byte[] CopyPremulRegion(byte[] buffer, PixelRect rect, PixelRect tileBounds)
    {
        var width = rect.Width;
        var height = rect.Height;
        var result = new byte[width * height * 4];

        for (var y = 0; y < height; y++)
        {
            var src = MemoryMarshal.Cast<byte, uint>(
                buffer.AsSpan(((rect.Y - tileBounds.Y + y) * TileGrid.TileSize + rect.X - tileBounds.X) * 4, width * 4));
            var dst = MemoryMarshal.Cast<byte, uint>(result.AsSpan(y * width * 4, width * 4));
            src.CopyTo(dst);
        }

        return result;
    }

    private void LoadTilePixels(TileCoord coord, byte[] buffer, out int tileW, out int tileH)
    {
        var bounds = Grid.Bounds(coord.X, coord.Y);
        tileW = Math.Max(0, bounds.Width);
        tileH = Math.Max(0, bounds.Height);

        for (var y = 0; y < tileH; y++)
            Array.Clear(buffer, y * TileGrid.TileSize * 4, tileW * 4);

        var tile = Grid.Get(coord.X, coord.Y);
        if (tile is null || tileW <= 0 || tileH <= 0)
            return;

        if (tile.TileKind == TileData.Kind.Solid)
        {
            var packed = PackStraight(tile.SolidColor);
            for (var y = 0; y < tileH; y++)
            {
                var row = MemoryMarshal.Cast<byte, uint>(
                    buffer.AsSpan(y * TileGrid.TileSize * 4, tileW * 4));
                row.Fill(packed);
            }

            return;
        }

        if (tile.Texture is not { } texture)
            return;

        using var bitmap = SKBitmap.FromImage(texture.Image);
        var pixels = bitmap.GetPixelSpan();
        var rowBytes = bitmap.RowBytes;
        var bufferRowBytes = TileGrid.TileSize * 4;

        for (var y = 0; y < tileH; y++)
        {
            var srcRow = pixels[((TileGrid.Border + y) * rowBytes + TileGrid.Border * 4)..];
            var src = MemoryMarshal.Cast<byte, uint>(srcRow);
            var dstRow = MemoryMarshal.Cast<byte, uint>(
                buffer.AsSpan(y * bufferRowBytes, tileW * 4));

            for (var x = 0; x < tileW; x++)
            {
                var value = src[x];
                var alpha = (byte)(value >> 24);
                if (alpha == 0)
                {
                    dstRow[x] = 0;
                    continue;
                }

                if (alpha == 255)
                {
                    dstRow[x] = value;
                    continue;
                }

                var blue = Math.Min(255, (int)(value & 0xFF) * 255 / alpha);
                var green = Math.Min(255, (int)((value >> 8) & 0xFF) * 255 / alpha);
                var red = Math.Min(255, (int)((value >> 16) & 0xFF) * 255 / alpha);
                dstRow[x] = (uint)blue |
                    ((uint)green << 8) |
                    ((uint)red << 16) |
                    ((uint)alpha << 24);
            }
        }
    }

    private static byte[] PremultiplyRegion(byte[] buffer, PixelRect rect, PixelRect tileBounds)
    {
        var width = rect.Width;
        var height = rect.Height;
        var result = new byte[width * height * 4];

        for (var y = 0; y < height; y++)
        {
            var src = MemoryMarshal.Cast<byte, uint>(buffer.AsSpan(
                ((rect.Y - tileBounds.Y + y) * TileGrid.TileSize +
                    rect.X - tileBounds.X) * 4,
                width * 4));
            var dst = MemoryMarshal.Cast<byte, uint>(result.AsSpan(y * width * 4, width * 4));

            for (var x = 0; x < width; x++)
            {
                var value = src[x];
                var alpha = (byte)(value >> 24);
                if (alpha == 0)
                {
                    dst[x] = 0;
                    continue;
                }

                if (alpha == 255)
                {
                    dst[x] = value;
                    continue;
                }

                var blue = ((int)(value & 0xFF) * alpha + 127) / 255;
                var green = ((int)((value >> 8) & 0xFF) * alpha + 127) / 255;
                var red = ((int)((value >> 16) & 0xFF) * alpha + 127) / 255;
                dst[x] = (uint)blue |
                    ((uint)green << 8) |
                    ((uint)red << 16) |
                    ((uint)alpha << 24);
            }
        }

        return result;
    }

    // Only full-canvas materialisation; callers release it after the write.
    public byte[] ToPixels()
    {
        if (TryGetSolidColor(out var solid))
        {
            var packed = (uint)solid.Blue |
                ((uint)solid.Green << 8) |
                ((uint)solid.Red << 16) |
                ((uint)solid.Alpha << 24);
            var filled = new byte[(long)Width * Height * 4];
            MemoryMarshal.Cast<byte, uint>(filled.AsSpan()).Fill(packed);
            return filled;
        }

        using var surface = CreateSurface(Width, Height);
        if (surface is null)
            return new byte[(long)Width * Height * 4];

        surface.Canvas.Clear(SKColors.Transparent);
        DrawTo(surface.Canvas, SKRect.Create(Width, Height), 1f);

        using var image = surface.Snapshot();
        return ToStraightAlpha(image);
    }

    public void DrawTo(SKCanvas canvas, SKRect dst, float opacity)
    {
        if (opacity <= 0 || Width <= 0 || Height <= 0 || dst.Width <= 0 || dst.Height <= 0)
            return;

        var scaleX = dst.Width / Width;
        var scaleY = dst.Height / Height;
        var sampling = scaleX < 1f || scaleY < 1f
            ? new SKSamplingOptions(SKFilterMode.Linear)
            : new SKSamplingOptions(SKFilterMode.Nearest);

        using var paint = new SKPaint { IsAntialias = false };

        foreach (var (tileX, tileY, tile) in Grid.Entries())
        {
            var bounds = Grid.Bounds(tileX, tileY);
            var rect = new SKRect(
                dst.Left + bounds.X * scaleX,
                dst.Top + bounds.Y * scaleY,
                dst.Left + bounds.Right * scaleX,
                dst.Top + bounds.Bottom * scaleY);

            if (tile.TileKind == TileData.Kind.Solid)
            {
                var color = tile.SolidColor;
                paint.Color = new SKColor(color.Red, color.Green, color.Blue, (byte)Math.Clamp(MathF.Round(color.Alpha * opacity), 0f, 255f));
                canvas.DrawRect(rect, paint);
                continue;
            }

            if (tile.Texture is not { } texture)
                continue;

            var src = new SKRect(TileGrid.Border, TileGrid.Border, TileGrid.Border + bounds.Width, TileGrid.Border + bounds.Height);
            paint.Color = new SKColor(255, 255, 255, (byte)Math.Clamp(MathF.Round(opacity * 255f), 0f, 255f));
            canvas.DrawImage(texture.Image, src, rect, sampling, paint);
        }
    }

    public int ReplaceColor(uint srcPacked, uint dstPacked)
    {
        if (srcPacked == dstPacked) return 0;

        var srcPremul = Premultiply(srcPacked);
        var dstPremul = Premultiply(dstPacked);

        var coords = new List<TileCoord>();
        foreach (var (tileX, tileY, _) in Grid.Entries())
            coords.Add(new TileCoord(tileX, tileY));

        var buffer = new byte[TileGrid.TileSize * TileGrid.TileSize * 4];
        var count = 0;

        foreach (var coord in coords)
        {
            var tile = Grid.Get(coord.X, coord.Y);
            if (tile is null) continue;

            var bounds = Grid.Bounds(coord.X, coord.Y);
            if (bounds.Width <= 0 || bounds.Height <= 0) continue;

            if (tile.TileKind == TileData.Kind.Solid)
            {
                if (PackPremultiplied(tile.SolidColor) != srcPremul) continue;

                Grid.Set(coord.X, coord.Y, TileData.Solid(UnpackStraight(dstPacked)));
                TilePainter.SyncBorders(Grid, coord.X, coord.Y, bounds);
                count += bounds.Width * bounds.Height;
                continue;
            }

            if (tile.Texture is null) continue;

            LoadTilePremulPixels(coord, buffer, out var tileW, out var tileH);
            var matches = 0;
            for (var y = 0; y < tileH; y++)
            {
                var row = MemoryMarshal.Cast<byte, uint>(
                    buffer.AsSpan(y * TileGrid.TileSize * 4, tileW * 4));
                for (var x = 0; x < tileW; x++)
                {
                    if (!Matches(row[x], srcPremul)) continue;
                    row[x] = dstPremul;
                    matches++;
                }
            }

            if (matches == 0) continue;

            count += matches;
            TilePainter.FillTile(Grid, coord.X, coord.Y, bounds, CopyPremulRegion(buffer, bounds, bounds));
        }

        if (srcPremul >> 24 == 0)
        {
            var dstColor = UnpackStraight(dstPacked);
            for (var tileY = 0; tileY < Grid.Rows; tileY++)
            {
                for (var tileX = 0; tileX < Grid.Columns; tileX++)
                {
                    if (Grid.Get(tileX, tileY) is not null) continue;

                    var bounds = Grid.Bounds(tileX, tileY);
                    if (bounds.Width <= 0 || bounds.Height <= 0) continue;

                    Grid.Set(tileX, tileY, TileData.Solid(dstColor));
                    TilePainter.SyncBorders(Grid, tileX, tileY, bounds);
                    count += bounds.Width * bounds.Height;
                }
            }
        }

        return count;
    }

    public void CollectUsedColors(HashSet<uint> usedPremultiplied)
    {
        var coords = new List<TileCoord>();
        foreach (var (tileX, tileY, _) in Grid.Entries())
            coords.Add(new TileCoord(tileX, tileY));

        var buffer = new byte[TileGrid.TileSize * TileGrid.TileSize * 4];

        foreach (var coord in coords)
        {
            var tile = Grid.Get(coord.X, coord.Y);
            if (tile is null) continue;

            var bounds = Grid.Bounds(coord.X, coord.Y);
            if (bounds.Width <= 0 || bounds.Height <= 0) continue;

            if (tile.TileKind == TileData.Kind.Solid)
            {
                usedPremultiplied.Add(PackPremultiplied(tile.SolidColor));
                continue;
            }

            if (tile.Texture is null) continue;

            LoadTilePremulPixels(coord, buffer, out var tileW, out var tileH);
            for (var y = 0; y < tileH; y++)
            {
                var row = MemoryMarshal.Cast<byte, uint>(
                    buffer.AsSpan(y * TileGrid.TileSize * 4, tileW * 4));
                for (var x = 0; x < tileW; x++)
                    usedPremultiplied.Add(row[x]);
            }
        }
    }

    public void Replace(byte[] data)
    {
        var grid = TileGrid.Import(data, Width, Height);
        var previous = Grid;
        Grid = grid;
        previous.Dispose();
    }

    public void ReplaceWith(LayerPixels source)
    {
        var grid = source.Grid.Clone();
        var previous = Grid;
        Grid = grid;
        previous.Dispose();
    }

    public void Resize(int width, int height)
    {
        if (width == Width && height == Height)
            return;

        var data = ToPixels();
        var resized = PixelBuffer.Resize(data, Width, Height, width, height);
        var grid = TileGrid.Import(resized, width, height);
        var previous = Grid;
        Grid = grid;
        previous.Dispose();
    }

    public static LayerPixels Composite(IReadOnlyList<ILayerSource> layers, int width, int height)
    {
        ILayerSource? single = null;
        var visible = 0;
        for (var i = layers.Count - 1; i >= 0; i--)
        {
            var layer = layers[i];
            if (!layer.IsVisible || layer.Opacity <= 0f || layer.Pixels.IsEmpty)
                continue;

            visible++;
            single = layer;
        }

        if (visible == 0)
            return new LayerPixels(width, height);

        if (visible == 1 && single is { Opacity: >= 1f } &&
            single.Width == width && single.Height == height)
        {
            return new LayerPixels(single.Pixels.Grid.Clone());
        }

        using var surface = CreateSurface(width, height);
        if (surface is null)
            return new LayerPixels(width, height);

        surface.Canvas.Clear(SKColors.Transparent);
        for (var i = layers.Count - 1; i >= 0; i--)
        {
            var layer = layers[i];
            if (!layer.IsVisible || layer.Opacity <= 0f || layer.Pixels.IsEmpty)
                continue;

            layer.Pixels.DrawTo(surface.Canvas, SKRect.Create(width, height), layer.Opacity);
        }

        using var image = surface.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        return new LayerPixels(TileGrid.Import(bitmap));
    }

    public static byte[] CompositePixels(IReadOnlyList<ILayerSource> layers, int width, int height)
    {
        ILayerSource? single = null;
        var visible = 0;
        for (var i = layers.Count - 1; i >= 0; i--)
        {
            var layer = layers[i];
            if (!layer.IsVisible || layer.Opacity <= 0f || layer.Pixels.IsEmpty)
                continue;

            visible++;
            single = layer;
        }

        if (visible == 0)
            return new byte[(long)width * height * 4];

        if (visible == 1 && single is { Opacity: >= 1f } &&
            single.Width == width && single.Height == height)
        {
            return single.Pixels.ToPixels();
        }

        using var surface = CreateSurface(width, height);
        if (surface is null)
            return new byte[(long)width * height * 4];

        surface.Canvas.Clear(SKColors.Transparent);
        for (var i = layers.Count - 1; i >= 0; i--)
        {
            var layer = layers[i];
            if (!layer.IsVisible || layer.Opacity <= 0f || layer.Pixels.IsEmpty)
                continue;

            layer.Pixels.DrawTo(surface.Canvas, SKRect.Create(width, height), layer.Opacity);
        }

        using var image = surface.Snapshot();
        return ToStraightAlpha(image);
    }

    private bool TryGetSolidColor(out SKColor color)
    {
        color = default;
        var cells = Grid.Columns * Grid.Rows;
        if (cells == 0 || Grid.Count != cells)
            return false;

        var first = true;
        foreach (var (_, _, tile) in Grid.Entries())
        {
            if (tile.TileKind != TileData.Kind.Solid)
                return false;

            if (first)
            {
                color = tile.SolidColor;
                first = false;
            }
            else if (tile.SolidColor != color)
                return false;
        }

        return !first;
    }

    private static SKSurface? CreateSurface(int width, int height) => width <= 0 || height <= 0
        ? null
        : SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));

    private static byte[] ToStraightAlpha(SKImage image)
    {
        using var bitmap = SKBitmap.FromImage(image);
        var result = new byte[(long)bitmap.Width * bitmap.Height * 4];
        var pixels = bitmap.GetPixelSpan();

        for (var y = 0; y < bitmap.Height; y++)
        {
            var row = pixels.Slice(y * bitmap.RowBytes, bitmap.Width * 4);
            var dstRow = y * bitmap.Width * 4;
            for (var x = 0; x < bitmap.Width; x++)
            {
                var src = x * 4;
                var dst = dstRow + src;
                var alpha = row[src + 3];
                if (alpha == 0)
                    continue;

                if (alpha == 255)
                {
                    result[dst] = row[src];
                    result[dst + 1] = row[src + 1];
                    result[dst + 2] = row[src + 2];
                    result[dst + 3] = 255;
                    continue;
                }

                result[dst] = (byte)Math.Min(255, row[src] * 255 / alpha);
                result[dst + 1] = (byte)Math.Min(255, row[src + 1] * 255 / alpha);
                result[dst + 2] = (byte)Math.Min(255, row[src + 2] * 255 / alpha);
                result[dst + 3] = alpha;
            }
        }

        return result;
    }

    public void Dispose()
    {
        _stroke?.Dispose();
        _stroke = null;
        Grid.Dispose();
    }
}
