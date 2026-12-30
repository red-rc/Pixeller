using Avalonia;
using SkiaSharp;

namespace Pixeller.TileRasterEngine.Tiles;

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
        public TileData? BaseTile;
        public TileData? Preview;
        public bool Touched;
        public bool PrimaryDirty;
        public bool Dirty;
        public PixelRect? DirtyBounds;
    }

    private readonly TileGrid _grid;
    private readonly Dictionary<int, Stage> _stages = [];
    private readonly HashSet<TileCoord> _pending = [];
    private readonly SKPaint _paint;
    private SKSurface? _compositeSurface;
    private SKPaint? _compositePaint;
    private SKPaint? _stripPaint;

    public PaintStroke(TileGrid grid, SKColor color, bool erase, byte eraseStrength = 255)
    {
        _grid = grid;
        Color = color;
        Erase = erase;
        EraseStrength = eraseStrength;
        _paint = new SKPaint
        {
            IsAntialias = false,
            BlendMode = SKBlendMode.Src
        };
    }

    public SKColor Color { get; }
    public bool Erase { get; }
    public byte EraseStrength { get; }

    public void Add(IReadOnlyList<PixelPoint> points)
    {
        if (points.Count == 0)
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

            _paint.Color = Erase ? new SKColor(0, 0, 0, EraseStrength) : Color;
            stage.Canvas.DrawRect(new SKRect(x, y, x + 1, y + 1), _paint);
            stage.PrimaryDirty = true;
            stage.Dirty = true;
            stage.Touched = true;

            var cell = new PixelRect(point.X, point.Y, 1, 1);
            stage.DirtyBounds = stage.DirtyBounds is PixelRect existing
                ? existing.Union(cell)
                : cell;

            _pending.Add(new TileCoord(tileX, tileY));
        }
    }

    public void Flush()
    {
        if (_pending.Count == 0)
            return;

        SyncBorders();

        foreach (var (_, stage) in _stages)
        {
            if (!stage.Dirty)
                continue;

            RefreshPreview(stage);
            stage.Dirty = false;
            stage.PrimaryDirty = false;
            stage.DirtyBounds = null;
        }

        _pending.Clear();
    }

    public TileCoord[] Finish()
    {
        SyncBorders();

        foreach (var stage in _stages.Values)
        {
            if (!stage.Touched || !stage.Dirty)
                continue;

            RefreshPreview(stage);
        }

        var changed = new HashSet<TileCoord>();
        foreach (var stage in _stages.Values)
        {
            if (!stage.Touched)
                continue;

            if (stage.Preview is not { Texture: { } texture } preview)
                continue;

            var state = TilePainter.Classify(texture.Image);
            var coord = new TileCoord(stage.X, stage.Y);
            if (state.Empty)
            {
                if (stage.BaseTile is not null)
                {
                    var unchanged = stage.BaseTile is { TileKind: TileData.Kind.Solid } baseSolid &&
                        baseSolid.SolidColor.Alpha == 0;
                    if (!unchanged)
                    {
                        _grid.Set(stage.X, stage.Y, TileData.Solid(new SKColor(0, 0, 0, 0)));
                        changed.Add(coord);
                    }
                }
            }
            else if (state.Solid)
            {
                var unchanged = stage.BaseTile is { TileKind: TileData.Kind.Solid } baseSolid &&
                    baseSolid.SolidColor == state.Color;
                if (!unchanged)
                {
                    _grid.Set(stage.X, stage.Y, TileData.Solid(state.Color));
                    changed.Add(coord);
                }
            }
            else
            {
                if (state.Opaque)
                    preview.MarkOpaque();

                _grid.Set(stage.X, stage.Y, preview);
                stage.Preview = null;
                changed.Add(coord);
            }
        }

        DisposeStages();
        return [.. changed];
    }

    internal TileData? GetPreviewTile(int index)
        => _stages.TryGetValue(index, out var stage) ? stage.Preview : null;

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
        var baseTile = _grid.Get(tileX, tileY);
        if (baseTile is not null && !baseTile.Retain())
            baseTile = null;

        var stage = new Stage
        {
            X = tileX,
            Y = tileY,
            Bounds = bounds,
            Surface = surface,
            Canvas = canvas,
            BaseTile = baseTile,
        };
        _stages[index] = stage;
        return stage;
    }

    private void RefreshPreview(Stage stage)
    {
        if (stage.BaseTile is null && Erase)
            return;

        var composite = _compositeSurface ??= SKSurface.Create(new SKImageInfo(
            TileGrid.TextureSize,
            TileGrid.TextureSize,
            SKColorType.Bgra8888,
            SKAlphaType.Premul)) ?? throw new InvalidOperationException("Could not create a composite surface.");
        var canvas = composite.Canvas;
        canvas.Clear(SKColors.Transparent);
        if (stage.BaseTile is not null)
            TilePainter.DrawExisting(canvas, stage.BaseTile);
        else
            TilePainter.SeedNeighbourBorders(canvas, _grid, stage.X, stage.Y);

        canvas.DrawSurface(stage.Surface, 0, 0, CompositePaint());
        TilePainter.ClampDocumentEdges(composite, _grid, stage.X, stage.Y, stage.Bounds);

        var image = composite.Snapshot();
        if (image is null)
            return;

        ReplacePreview(stage, TileData.Textured(new TileTexture(image), opaque: false));
    }

    private SKPaint CompositePaint() => _compositePaint ??= new SKPaint
    {
        // Erase strokes carry black at EraseStrength alpha; DstOut removes matching destination alpha.
        BlendMode = Erase ? SKBlendMode.DstOut : SKBlendMode.SrcOver,
        IsAntialias = false
    };

    private SKPaint StripPaint() => _stripPaint ??= new SKPaint
    {
        BlendMode = SKBlendMode.Src,
        IsAntialias = false
    };

    private static void ReplacePreview(Stage stage, TileData next)
    {
        var previous = stage.Preview;
        stage.Preview = next;
        previous?.Release();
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

                        var neighbour = _grid.Get(nx, ny);
                        var neighbourExists = neighbour is not null &&
                            (neighbour.TileKind != TileData.Kind.Solid || neighbour.SolidColor.Alpha != 0) ||
                            _stages.ContainsKey(_grid.Index(nx, ny));

                        if (!neighbourExists)
                            continue;

                        var target = GetStage(nx, ny);
                        var (src, dst) = TilePainter.BorderStrip(dx, dy);
                        TilePainter.DrawStrip(image, target.Canvas, src, dst, StripPaint());
                        target.Dirty = true;
                        target.Touched = true;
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

    private void DisposeStages()
    {
        foreach (var stage in _stages.Values)
        {
            stage.Preview?.Release();
            stage.Preview = null;
            stage.BaseTile?.Release();
            stage.BaseTile = null;
            stage.Surface.Dispose();
        }

        _stages.Clear();
        _pending.Clear();

        _compositeSurface?.Dispose();
        _compositeSurface = null;
        _compositePaint?.Dispose();
        _compositePaint = null;
        _stripPaint?.Dispose();
        _stripPaint = null;
    }

    public void Dispose()
    {
        _paint.Dispose();
        DisposeStages();
    }
}