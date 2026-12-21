using Avalonia;
using Avalonia.Media;
using Pixeller.AppServices.Canvas;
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

    Vector2 Offset { get; }
    double Scale { get; }
}
