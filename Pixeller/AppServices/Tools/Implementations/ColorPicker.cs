using Avalonia.Media;
using Pixeller.Models.Canvas;
using Pixeller.Models.Tools;

namespace Pixeller.AppServices.Tools.Implementations;

public class ColorPicker : ITool
{
    public void OnPointerExited(ICanvasContext ctx)
    {

    }

    public void OnPointerMoved(ICanvasContext ctx)
    {

    }

    public void OnPointerPressed(ICanvasContext ctx) => PickColor(ctx);

    public void OnPointerReleased(ICanvasContext ctx)
    {

    }

    private static void PickColor(ICanvasContext ctx)
    {
        var layer = ctx.LayerManager.ActiveLayer;
        if (layer is null || ctx.HoverPixel is null) return;

        var color = layer.Pixels.ColorAt(ctx.HoverPixel.Value);
        if (color.Alpha != 0)
            ctx.PickedColor = Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);
    }
}
