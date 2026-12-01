using Avalonia;
using Pixeller.Helpers;
using Pixeller.Models.Canvas;
using Pixeller.Models.Tools;
using SkiaSharp;
using System.Linq;

namespace Pixeller.AppServices.Tools.Implementations;

public class Pen : ITool
{
    private PixelPoint? _lastPixel;
    private LayerModel? _lastLayer;
    private bool _strokeActive;

    public void OnPointerExited(ICanvasContext ctx) => EndStroke(ctx);
    public void OnPointerMoved(ICanvasContext ctx) => Paint(ctx);
    public void OnPointerPressed(ICanvasContext ctx) => Paint(ctx);
    public void OnPointerReleased(ICanvasContext ctx) => EndStroke(ctx);

    private void Paint(ICanvasContext ctx)
    {
        var layer = ctx.LayerManager.ActiveLayer;
        if (ctx.HoverPixel is null || layer is null) return;

        if (!ReferenceEquals(_lastLayer, layer))
        {
            EndStroke(ctx);
            _lastPixel = null;
            _lastLayer = layer;
        }

        if (!_strokeActive)
        {
            var color = ctx.DrawColor;
            layer.Pixels.BeginStroke(new SKColor(color.R, color.G, color.B, color.A));
            _strokeActive = true;
        }

        var current = ctx.HoverPixel.Value;
        var from = _lastPixel ?? current;
        var pixels = LineHelper.GetLine(from, current).ToList();

        layer.Pixels.AddStrokePixels(pixels);
        _lastPixel = current;
        ctx.InvalidatePixels();
    }

    private void EndStroke(ICanvasContext ctx)
    {
        if (!_strokeActive || _lastLayer is null)
        {
            _lastPixel = null;
            _lastLayer = null;
            return;
        }

        var dirty = _lastLayer.Pixels.EndStroke();
        ToolManager.NotifyStrokeCommitted(ctx, _lastLayer, dirty);
        _strokeActive = false;
        _lastPixel = null;
        _lastLayer = null;
    }
}
