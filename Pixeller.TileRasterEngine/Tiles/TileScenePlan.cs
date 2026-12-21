using Avalonia;
using SkiaSharp;

namespace Pixeller.TileRasterEngine.Tiles;

public readonly record struct TileLayer(TileGrid Grid, float Opacity, bool Visible, LayerPixels? Pixels = null);
internal readonly record struct TileDrawItem(TileCoord Coord, TileData Tile, PixelRect Bounds, float Opacity);

// Per-frame retained draw list; top-down scan for occlusion, bottom-up draw order.
public sealed class TileScenePlan : IDisposable
{
    private static readonly Stack<TileScenePlan> Pool = [];
    private static readonly Lock PoolLock = new();

    private readonly List<TileDrawItem> _items = [];
    private bool[] _covered = [];
    private bool _returned;

    public int Count => _items.Count;
    internal IReadOnlyList<TileDrawItem> Items => _items;

    public static TileScenePlan Rent()
    {
        lock (PoolLock)
        {
            if (Pool.Count == 0)
                return new TileScenePlan();

            var plan = Pool.Pop();
            plan._returned = false;
            return plan;
        }
    }

    public void Build(IReadOnlyList<TileLayer> layers, int modelW, int modelH, SKRect viewport, float originX, float originY, float scale)
    {
        Reset();

        if (layers.Count == 0 || modelW <= 0 || modelH <= 0 || scale <= 0)
            return;

        if (!TileScene.TryGetRange(modelW, modelH, viewport, originX, originY, scale,
            out var tileX0, out var tileY0, out var tileX1, out var tileY1))
        {
            return;
        }

        var visibleW = tileX1 - tileX0 + 1;
        var visibleH = tileY1 - tileY0 + 1;
        var visibleCount = visibleW * visibleH;

        if (_covered.Length < visibleCount)
            _covered = new bool[visibleCount];

        Array.Clear(_covered, 0, visibleCount);

        // Top-down: a covered slot is never drawn by a lower layer, so stop once all are covered.
        var coveredCount = 0;
        for (var layerIndex = layers.Count - 1; layerIndex >= 0; layerIndex--)
        {
            var layer = layers[layerIndex];
            if (!layer.Visible || layer.Opacity <= 0f)
                continue;

            for (var tileY = tileY0; tileY <= tileY1; tileY++)
            {
                var localRow = (tileY - tileY0) * visibleW;
                for (var tileX = tileX0; tileX <= tileX1; tileX++)
                {
                    var localIndex = localRow + tileX - tileX0;
                    if (_covered[localIndex])
                        continue;

                    var tile = layer.Pixels?.GetPreviewTile(layer.Grid.Index(tileX, tileY)) ?? layer.Grid.Get(tileX, tileY);
                    if (tile is null || !tile.Retain())
                        continue;

                    var coord = new TileCoord(tileX, tileY);
                    _items.Add(new TileDrawItem(
                        coord,
                        tile,
                        layer.Grid.Bounds(tileX, tileY),
                        layer.Opacity));

                    if (layer.Opacity >= 1f && tile.IsOpaque)
                    {
                        _covered[localIndex] = true;
                        coveredCount++;
                    }
                }
            }

            if (coveredCount == visibleCount)
                break;
        }

        _items.Reverse();
    }

    private void Reset()
    {
        for (var i = 0; i < _items.Count; i++)
            _items[i].Tile.Release();

        _items.Clear();
    }

    public void Dispose()
    {
        if (_returned)
            return;

        _returned = true;
        Reset();

        lock (PoolLock)
            Pool.Push(this);
    }
}
