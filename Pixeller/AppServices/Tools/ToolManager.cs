using Avalonia;
using Pixeller.AppServices.Tools.Implementations;
using Pixeller.Models.Canvas;
using Pixeller.Models.Tools;
using Pixeller.TileRasterEngine.Tiles;
using System.Collections.Generic;

namespace Pixeller.AppServices.Tools;

public static class ToolManager
{
    private static readonly Dictionary<ToolType, ITool> _tools = new()
    {
        [ToolType.Pen] = new Pen(),
        [ToolType.Eraser] = new Eraser(),
        [ToolType.ColorPicker] = new ColorPicker(),
        [ToolType.PaintBucket] = new PaintBucket(),
        [ToolType.Hand] = new Hand(),
        [ToolType.None] = new Empty(),
    };

    public static ITool Get(ToolType type) => _tools[type];

    public static void InvalidatePixelData(ICanvasContext ctx, LayerModel layer, PixelRect dirtyRect)
    {
        var tiles = new HashSet<TileCoord>();
        TileGrid.AddTilesInRect(tiles, dirtyRect, layer.Width, layer.Height);
        layer.MarkThumbDirty(tiles);
        ctx.NotifyPixelsPainted(tiles);
        ctx.InvalidatePixels();
    }

    public static void NotifyStrokeCommitted(ICanvasContext ctx, LayerModel layer, IReadOnlyCollection<TileCoord> dirtyTiles)
    {
        if (dirtyTiles.Count == 0)
            return;

        layer.MarkThumbDirty(dirtyTiles);
        layer.RequestThumbnailUpdate();
        ctx.NotifyPixelsPainted(dirtyTiles);
        ctx.InvalidatePixels();
    }
}
