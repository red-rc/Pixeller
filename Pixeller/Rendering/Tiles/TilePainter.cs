using Avalonia;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Pixeller.Rendering.Tiles;

// Edits re-render one tile into a new surface; neighbour border strips are mirrored so filtering never reads a seam.
internal sealed class TilePainter
{
    public static void PaintPixels(TileGrid grid, IReadOnlyList<PixelPoint> points, SKColor color)
        => ApplyPixels(grid, points, color);

    public static void ErasePixels(TileGrid grid, IReadOnlyList<PixelPoint> points)
        => ApplyPixels(grid, points, SKColors.Transparent);

    private static void ApplyPixels(TileGrid grid, IReadOnlyList<PixelPoint> points, SKColor color)
    {
        if (points.Count == 0)
            return;

        var groups = new Dictionary<int, List<PixelPoint>>();
        var rects = new Dictionary<int, PixelRect>();

        foreach (var point in points)
        {
            if (point.X < 0 || point.Y < 0 || point.X >= grid.Width || point.Y >= grid.Height)
                continue;

            var tileX = point.X / TileGrid.TileSize;
            var tileY = point.Y / TileGrid.TileSize;
            var index = grid.Index(tileX, tileY);

            if (!groups.TryGetValue(index, out var list))
                groups[index] = list = [];

            list.Add(point);
            var cell = new PixelRect(point.X, point.Y, 1, 1);
            rects[index] = rects.TryGetValue(index, out var existing) ? existing.Union(cell) : cell;
        }

        foreach (var (index, list) in groups)
        {
            var tileX = index % grid.Columns;
            var tileY = index / grid.Columns;
            RenderTile(grid, tileX, tileY, (canvas, bounds) =>
            {
                using var paint = new SKPaint { Color = color, IsAntialias = false, BlendMode = SKBlendMode.Src };
                foreach (var point in list)
                {
                    var x = point.X - bounds.X + TileGrid.Border;
                    var y = point.Y - bounds.Y + TileGrid.Border;
                    canvas.DrawRect(new SKRect(x, y, x + 1, y + 1), paint);
                }
            });
        }

        foreach (var (index, rect) in rects)
            SyncBorders(grid, index % grid.Columns, index / grid.Columns, rect);
    }

    internal static void FillTile(TileGrid grid, int tileX, int tileY, PixelRect rect, byte[] premul)
    {
        if (rect.Width <= 0 || rect.Height <= 0 || premul.Length < rect.Width * rect.Height * 4)
            return;

        RenderTile(grid, tileX, tileY, (canvas, bounds) =>
        {
            var info = new SKImageInfo(
                rect.Width,
                rect.Height,
                SKColorType.Bgra8888,
                SKAlphaType.Premul);
            using var image = SKImage.FromPixelCopy(info, premul, rect.Width * 4);
            using var paint = new SKPaint { BlendMode = SKBlendMode.Src, IsAntialias = false };
            var dst = new SKRect(
                rect.X - bounds.X + TileGrid.Border,
                rect.Y - bounds.Y + TileGrid.Border,
                rect.Right - bounds.X + TileGrid.Border,
                rect.Bottom - bounds.Y + TileGrid.Border);
            canvas.DrawImage(image, dst, new SKSamplingOptions(SKFilterMode.Nearest), paint);
        });

        SyncBorders(grid, tileX, tileY, rect);
    }

    private static void RenderTile(TileGrid grid, int tileX, int tileY, Action<SKCanvas, PixelRect> draw)
    {
        var bounds = grid.Bounds(tileX, tileY);
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;

        var tile = grid.Get(tileX, tileY);
        using var surface = SKSurface.Create(new SKImageInfo(TileGrid.TextureSize, TileGrid.TextureSize, SKColorType.Bgra8888, SKAlphaType.Premul));
        if (surface is null)
            return;

        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        DrawExisting(canvas, tile);
        SeedNeighbourBorders(canvas, grid, tileX, tileY);
        draw(canvas, bounds);
        ClampDocumentEdges(surface, grid, tileX, tileY, bounds);

        var image = surface.Snapshot();
        var state = Classify(image);
        grid.Set(tileX, tileY, Create(state, image));
    }

    private static void SyncBorders(TileGrid grid, int tileX, int tileY, PixelRect rect)
    {
        var bounds = grid.Bounds(tileX, tileY);
        var texRect = new PixelRect(
            rect.X - bounds.X + TileGrid.Border,
            rect.Y - bounds.Y + TileGrid.Border,
            rect.Width,
            rect.Height);

        var nearLeft = texRect.X < TileGrid.Border * 2;
        var nearRight = texRect.Right > TileGrid.TileSize;
        var nearTop = texRect.Y < TileGrid.Border * 2;
        var nearBottom = texRect.Bottom > TileGrid.TileSize;
        if (!nearLeft && !nearRight && !nearTop && !nearBottom)
            return;

        var source = grid.Get(tileX, tileY);

        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0)
                    continue;
                if (dx < 0 && !nearLeft || dx > 0 && !nearRight || dy < 0 && !nearTop || dy > 0 && !nearBottom)
                    continue;

                var neighbourX = tileX + dx;
                var neighbourY = tileY + dy;
                var neighbour = grid.Get(neighbourX, neighbourY);
                if (neighbour is null)
                    continue;

                var (src, dst) = BorderStrip(dx, dy);
                using var surface = SKSurface.Create(new SKImageInfo(TileGrid.TextureSize, TileGrid.TextureSize, SKColorType.Bgra8888, SKAlphaType.Premul));
                if (surface is null)
                    continue;

                var canvas = surface.Canvas;
                canvas.Clear(SKColors.Transparent);
                DrawExisting(canvas, neighbour);
                DrawStrip(source, canvas, src, dst);

                var updated = surface.Snapshot();
                var state = Classify(updated);
                grid.Set(neighbourX, neighbourY, Create(state, updated));
            }
        }
    }

    private static (SKRect Src, SKRect Dst) BorderStrip(int dx, int dy)
    {
        const int size = TileGrid.TextureSize;
        const int border = TileGrid.Border;
        const int srcEdge = TileGrid.TileSize;

        if (dx != 0 && dy != 0)
        {
            var srcX = dx > 0 ? srcEdge : border;
            var srcY = dy > 0 ? srcEdge : border;
            var dstX = dx > 0 ? 0 : size - border;
            var dstY = dy > 0 ? 0 : size - border;
            return (
                SKRect.Create(srcX, srcY, border, border),
                SKRect.Create(dstX, dstY, border, border));
        }

        if (dx > 0)
            return (SKRect.Create(srcEdge, 0, border, size), SKRect.Create(0, 0, border, size));

        if (dx < 0)
            return (SKRect.Create(border, 0, border, size), SKRect.Create(size - border, 0, border, size));

        if (dy > 0)
            return (SKRect.Create(0, srcEdge, size, border), SKRect.Create(0, 0, size, border));

        return (SKRect.Create(0, border, size, border), SKRect.Create(0, size - border, size, border));
    }

    private static void SeedNeighbourBorders(SKCanvas canvas, TileGrid grid, int tileX, int tileY)
    {
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0)
                    continue;

                var neighbour = grid.Get(tileX + dx, tileY + dy);
                if (neighbour is null)
                    continue;

                var (src, dst) = BorderStrip(-dx, -dy);
                DrawStrip(neighbour, canvas, src, dst);
            }
        }
    }

    private static void DrawStrip(TileData? source, SKCanvas canvas, SKRect src, SKRect dst)
    {
        if (source is null)
        {
            using var clear = new SKPaint { Color = SKColors.Transparent, BlendMode = SKBlendMode.Src, IsAntialias = false };
            canvas.DrawRect(dst, clear);
            return;
        }

        if (source.TileKind == TileData.Kind.Solid)
        {
            using var paint = new SKPaint { Color = source.SolidColor, IsAntialias = false };
            canvas.DrawRect(dst, paint);
            return;
        }

        if (source.Texture is { } texture)
            canvas.DrawImage(texture.Image, src, dst, new SKSamplingOptions(SKFilterMode.Nearest));
    }

    // Repeat the edge pixel into the outer border so filtering never fades to transparency.
    private static void ClampDocumentEdges(SKSurface surface, TileGrid grid, int tileX, int tileY, PixelRect bounds)
    {
        const int size = TileGrid.TextureSize;
        const int border = TileGrid.Border;
        var edge = TileGrid.Border + bounds.Width;
        var bottomEdge = TileGrid.Border + bounds.Height;

        var left = tileX == 0;
        var right = tileX == grid.Columns - 1;
        var top = tileY == 0;
        var bottom = tileY == grid.Rows - 1;
        if (!left && !right && !top && !bottom)
            return;

        var canvas = surface.Canvas;
        var sampling = new SKSamplingOptions(SKFilterMode.Nearest);

        if (left || right)
        {
            using var image = surface.Snapshot();
            if (left)
                canvas.DrawImage(image, SKRect.Create(TileGrid.Border, 0, 1, size), SKRect.Create(0, 0, border, size), sampling);

            if (right)
                canvas.DrawImage(image, SKRect.Create(edge - 1, 0, 1, size), SKRect.Create(edge, 0, size - edge, size), sampling);
        }

        if (top || bottom)
        {
            using var image = surface.Snapshot();
            if (top)
                canvas.DrawImage(image, SKRect.Create(0, TileGrid.Border, size, 1), SKRect.Create(0, 0, size, border), sampling);

            if (bottom)
                canvas.DrawImage(image, SKRect.Create(0, bottomEdge - 1, size, 1), SKRect.Create(0, bottomEdge, size, size - bottomEdge), sampling);
        }
    }

    private static void DrawExisting(SKCanvas canvas, TileData? tile)
    {
        if (tile is null)
            return;

        if (tile.TileKind == TileData.Kind.Solid)
        {
            using var paint = new SKPaint { Color = tile.SolidColor, IsAntialias = false };
            canvas.DrawRect(SKRect.Create(TileGrid.TextureSize, TileGrid.TextureSize), paint);
            return;
        }

        if (tile.Texture is { } texture)
            canvas.DrawImage(texture.Image, new SKPoint(0, 0), new SKSamplingOptions(SKFilterMode.Nearest));
    }

    private static TileData? Create(TileState state, SKImage image)
    {
        if (state.Empty)
        {
            image.Dispose();
            return null;
        }

        if (state.Solid)
        {
            image.Dispose();
            return TileData.Solid(state.Color);
        }

        return TileData.Textured(new TileTexture(image), state.Opaque);
    }

    private readonly record struct TileState(bool Empty, bool Solid, bool Opaque, SKColor Color);

    private static TileState Classify(SKImage image)
    {
        using var pixmap = image.PeekPixels();
        if (pixmap is null)
            return ClassifySlow(image);

        var span = pixmap.GetPixelSpan();
        var rowBytes = pixmap.RowBytes;
        var border = TileGrid.Border;
        var size = TileGrid.TileSize;

        var anyAlpha = false;
        var allOpaque = true;
        var solid = true;
        var first = 0u;
        var firstSet = false;

        done: for (var y = 0; y < size; y++)
        {
            var row = MemoryMarshal.Cast<byte, uint>(span.Slice((border + y) * rowBytes + border * 4, size * 4));
            for (var x = 0; x < size; x++)
            {
                var value = row[x];
                var pixelAlpha = (byte)(value >> 24);
                if (pixelAlpha != 0)
                    anyAlpha = true;
                if (pixelAlpha != 255)
                    allOpaque = false;

                if (!firstSet)
                {
                    first = value;
                    firstSet = true;
                }
                else if (solid && value != first)
                    solid = false;

                if (anyAlpha && !allOpaque && !solid)
                    break done;
            }
        }

        if (!anyAlpha)
            return new TileState(true, false, false, default);

        var alpha = (byte)(first >> 24);
        var color = alpha == 255
            ? new SKColor((byte)(first >> 16), (byte)(first >> 8), (byte)first, alpha)
            : new SKColor(
                (byte)Math.Min(255, (int)((first >> 16) & 0xFF) * 255 / Math.Max(1, (int)alpha)),
                (byte)Math.Min(255, (int)((first >> 8) & 0xFF) * 255 / Math.Max(1, (int)alpha)),
                (byte)Math.Min(255, (int)(first & 0xFF) * 255 / Math.Max(1, (int)alpha)),
                alpha);

        return new TileState(false, solid, allOpaque, color);
    }

    private static TileState ClassifySlow(SKImage image)
    {
        using var bitmap = SKBitmap.FromImage(image);
        var empty = true;
        var opaque = true;
        var solid = true;
        var first = bitmap.GetPixel(TileGrid.Border, TileGrid.Border);

        done: for (var y = 0; y < TileGrid.TileSize; y++)
        {
            for (var x = 0; x < TileGrid.TileSize; x++)
            {
                var color = bitmap.GetPixel(TileGrid.Border + x, TileGrid.Border + y);
                if (color.Alpha != 0)
                    empty = false;
                if (color.Alpha != 255)
                    opaque = false;

                if (solid && color != first)
                    solid = false;

                if (!empty && !opaque && !solid)
                    break done;
            }
        }

    return new TileState(empty, solid, opaque, first);
    }

    // One working surface per touched tile for the whole gesture; snapshot per flush, classify on release.
    internal sealed class PaintStroke : IDisposable
    {
        private sealed class Stage
        {
            public required int X;
            public required int Y;
            public required PixelRect Bounds;
            public required SKSurface Surface;
            public required SKCanvas Canvas;
            public bool PrimaryDirty;
            public bool Dirty;
            public PixelRect? DirtyBounds;
        }

        private readonly TileGrid _grid;
        private readonly Dictionary<int, Stage> _stages = [];
        private readonly HashSet<TileCoord> _pending = [];
        private readonly SKPaint _paint;
        private bool _disposed;

        public PaintStroke(TileGrid grid, SKColor color, bool erase)
        {
            _grid = grid;
            Color = color;
            Erase = erase;
            _paint = new SKPaint
            {
                IsAntialias = false,
                BlendMode = SKBlendMode.Src,
            };
        }

        public SKColor Color { get; }
        public bool Erase { get; }

        public void Add(IReadOnlyList<PixelPoint> points)
        {
            if (_disposed || points.Count == 0)
                return;

            foreach (var point in points)
            {
                if (point.X < 0 || point.Y < 0 || point.X >= _grid.Width || point.Y >= _grid.Height)
                    continue;

                var tileX = point.X / TileGrid.TileSize;
                var tileY = point.Y / TileGrid.TileSize;
                var stage = GetStage(tileX, tileY);
                var x = point.X - stage.Bounds.X + TileGrid.Border;
                var y = point.Y - stage.Bounds.Y + TileGrid.Border;

                _paint.Color = Erase ? SKColors.Transparent : Color;
                stage.Canvas.DrawRect(new SKRect(x, y, x + 1, y + 1), _paint);
                stage.PrimaryDirty = true;
                stage.Dirty = true;

                var cell = new PixelRect(point.X, point.Y, 1, 1);
                stage.DirtyBounds = stage.DirtyBounds is PixelRect existing
                    ? existing.Union(cell)
                    : cell;

                _pending.Add(new TileCoord(tileX, tileY));
            }
        }

        public TileCoord[] Flush()
        {
            if (_disposed || _pending.Count == 0)
                return [];

            SyncBorders();

            var changed = new List<TileCoord>(_pending.Count);
            foreach (var (index, stage) in _stages)
            {
                if (!stage.Dirty)
                    continue;

                ClampDocumentEdges(stage.Surface, _grid, stage.X, stage.Y, stage.Bounds);
                var image = stage.Surface.Snapshot();
                if (image is null)
                    continue;

                // Classification is delayed to stroke end; during the gesture a tile only has to be drawable.
                _grid.Set(stage.X, stage.Y, TileData.Textured(new TileTexture(image), opaque: false));
                changed.Add(new TileCoord(stage.X, stage.Y));
                stage.Dirty = false;
                stage.PrimaryDirty = false;
                stage.DirtyBounds = null;
            }

            _pending.Clear();
            return [.. changed];
        }

        public TileCoord[] Finish()
        {
            if (_disposed)
                return [];

            SyncBorders();

            var changed = new HashSet<TileCoord>();
            foreach (var stage in _stages.Values)
            {
                var coord = new TileCoord(stage.X, stage.Y);
                if (!stage.Dirty)
                {
                    // Re-snapshotting an unchanged surface returns the same image, so read the committed tile instead of replacing it.
                    var committed = _grid.Get(stage.X, stage.Y);
                    if (committed is { TileKind: TileData.Kind.Textured, Texture: { } texture })
                    {
                        var committedState = Classify(texture.Image);
                        if (committedState.Empty)
                            _grid.Set(stage.X, stage.Y, null);
                        else if (committedState.Opaque)
                            committed.MarkOpaque();
                    }

                    changed.Add(coord);
                    continue;
                }

                ClampDocumentEdges(stage.Surface, _grid, stage.X, stage.Y, stage.Bounds);
                var image = stage.Surface.Snapshot();
                if (image is null)
                    continue;

                var state = Classify(image);
                _grid.Set(stage.X, stage.Y, Create(state, image));
                changed.Add(coord);
            }

            DisposeStages();
            return [.. changed];
        }

        private Stage GetStage(int tileX, int tileY)
        {
            var index = _grid.Index(tileX, tileY);
            if (_stages.TryGetValue(index, out var existing))
                return existing;

            var bounds = _grid.Bounds(tileX, tileY);
            var surface = SKSurface.Create(new SKImageInfo(
                TileGrid.TextureSize,
                TileGrid.TextureSize,
                SKColorType.Bgra8888,
                SKAlphaType.Premul)) ?? throw new InvalidOperationException("Could not create a stroke surface.");
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            DrawExisting(canvas, _grid.Get(tileX, tileY));
            SeedNeighbourBorders(canvas, _grid, tileX, tileY);

            var stage = new Stage
            {
                X = tileX,
                Y = tileY,
                Bounds = bounds,
                Surface = surface,
                Canvas = canvas,
            };
            _stages[index] = stage;
            return stage;
        }

        private void SyncBorders()
        {
            // Snapshot first: a stage can be both a source and a target.
            var sources = new List<(Stage Stage, SKImage Image)>();
            foreach (var stage in _stages.Values)
            {
                if (!stage.PrimaryDirty || stage.DirtyBounds is not PixelRect dirty)
                    continue;

                if (NeedsBorderSync(dirty, stage.Bounds))
                    sources.Add((stage, stage.Surface.Snapshot()));
            }

            try
            {
                foreach (var (source, image) in sources)
                {
                    var bounds = source.Bounds;
                    var dirty = source.DirtyBounds!.Value;
                    var texRect = new PixelRect(
                        dirty.X - bounds.X + TileGrid.Border,
                        dirty.Y - bounds.Y + TileGrid.Border,
                        dirty.Width,
                        dirty.Height);
                    var nearLeft = texRect.X < TileGrid.Border * 2;
                    var nearRight = texRect.Right > TileGrid.TileSize;
                    var nearTop = texRect.Y < TileGrid.Border * 2;
                    var nearBottom = texRect.Bottom > TileGrid.TileSize;

                    for (var dy = -1; dy <= 1; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0)
                                continue;
                            if (dx < 0 && !nearLeft || dx > 0 && !nearRight ||
                                dy < 0 && !nearTop || dy > 0 && !nearBottom)
                            {
                                continue;
                            }

                            var nx = source.X + dx;
                            var ny = source.Y + dy;
                            if (!_grid.IsInside(nx, ny))
                                continue;

                            var neighbourExists = _grid.Get(nx, ny) is not null ||
                                _stages.ContainsKey(_grid.Index(nx, ny));
                            if (!neighbourExists)
                                continue;

                            var target = GetStage(nx, ny);
                            var (src, dst) = BorderStrip(dx, dy);
                            DrawStrip(image, target.Canvas, src, dst);
                            target.Dirty = true;
                            _pending.Add(new TileCoord(nx, ny));
                        }
                    }
                }
            }
            finally
            {
                foreach (var (_, image) in sources)
                    image.Dispose();
            }
        }

        private static bool NeedsBorderSync(PixelRect dirty, PixelRect bounds)
        {
            var texRect = new PixelRect(
                dirty.X - bounds.X + TileGrid.Border,
                dirty.Y - bounds.Y + TileGrid.Border,
                dirty.Width,
                dirty.Height);

            return texRect.X < TileGrid.Border * 2 ||
                texRect.Right > TileGrid.TileSize ||
                texRect.Y < TileGrid.Border * 2 ||
                texRect.Bottom > TileGrid.TileSize;
        }

        private static void DrawStrip(SKImage source, SKCanvas canvas, SKRect src, SKRect dst)
            => canvas.DrawImage(source, src, dst, new SKSamplingOptions(SKFilterMode.Nearest));

        private void DisposeStages()
        {
            foreach (var stage in _stages.Values)
                stage.Surface.Dispose();

            _stages.Clear();
            _pending.Clear();
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _paint.Dispose();
            DisposeStages();
        }
    }
}
