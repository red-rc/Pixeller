using Avalonia;
using Pixeller.Models.Canvas;
using Pixeller.Models.Tools;
using SkiaSharp;

namespace Pixeller.AppServices.Tools.Implementations;

public class PaintBucket : ITool
{
    public void OnPointerExited(ICanvasContext ctx)
    {

    }

    public void OnPointerMoved(ICanvasContext ctx)
    {

    }

    public void OnPointerPressed(ICanvasContext ctx) => Fill(ctx);

    public void OnPointerReleased(ICanvasContext ctx)
    {

    }

    private static void Fill(ICanvasContext ctx)
    {
        var layer = ctx.LayerManager.ActiveLayer;
        if (layer is null || ctx.HoverPixel is null) return;

        var color = ctx.DrawColor;
        var dirtyRect = layer.Pixels.Fill(
            ctx.HoverPixel.Value,
            new SKColor(color.R, color.G, color.B, color.A));

        if (dirtyRect is PixelRect rect)
            ToolManager.InvalidatePixelData(ctx, layer, rect);
    }
}
