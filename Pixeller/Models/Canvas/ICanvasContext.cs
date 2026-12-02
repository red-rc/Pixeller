using Avalonia;
using Avalonia.Media;
using Pixeller.AppServices.Canvas;
using Pixeller.TileRasterEngine.Tiles;
using System.Collections.Generic;
using System.Numerics;

namespace Pixeller.Models.Canvas;

public interface ICanvasContext
{
    PixelModel Model { get; }
    PixelPoint? HoverPixel { get; set; }
    Color PickedColor { get; set; }
    Color DrawColor { get; }

    LayerManager LayerManager { get; }

    void InvalidatePixels();

    void NotifyPixelsPainted(IEnumerable<TileCoord> dirtyTiles);

    Vector2 Offset { get; }
    double Scale { get; }
    Rect Bounds { get; }
}
