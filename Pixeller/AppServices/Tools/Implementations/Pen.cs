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
    private bool _strokeCancelled;

    public void OnPointerExited(ICanvasContext ctx) => EndStroke(ctx, clearCancelled: false);
    public void OnPointerMoved(ICanvasContext ctx) => Paint(ctx);
    public void OnPointerPressed(ICanvasContext ctx)
    {
        _strokeCancelled = false;
        Paint(ctx);
    }
    public void OnPointerReleased(ICanvasContext ctx) => EndStroke(ctx, clearCancelled: true);

    public bool CancelStroke(ICanvasContext ctx)
    {
        if (!_strokeActive) return false;
        _lastLayer?.Pixels.CancelStroke();
        _strokeActive = false;
        _strokeCancelled = true;
        _lastPixel = null;
        _lastLayer = null;
        ctx.InvalidatePixels();
        return true;
    }

    private void Paint(ICanvasContext ctx)
    {
        if (_strokeCancelled) return;
        var layer = ctx.LayerManager.ActiveLayer;
        if (ctx.HoverPixel is null || layer is null) return;

        if (!ReferenceEquals(_lastLayer, layer))
        {
            EndStroke(ctx, clearCancelled: false);
            _lastPixel = null;
            _lastLayer = layer;
        }

        if (!_strokeActive)
        {
            var color = ctx.DrawColor;
            if (color.A != 0)
                layer.Pixels.BeginStroke(new SKColor(color.R, color.G, color.B, color.A));
            else
                layer.Pixels.BeginStroke(new SKColor(color.R, color.G, color.B, color.A), erase: true);

            _strokeActive = true;
        }

        var current = ctx.HoverPixel.Value;
        var from = _lastPixel ?? current;
        var pixels = LineHelper.GetLine(from, current).ToList();

        layer.Pixels.AddStrokePixels(pixels);
        _lastPixel = current;
        ctx.InvalidatePixels();
    }

    private void EndStroke(ICanvasContext ctx, bool clearCancelled)
    {
        if (clearCancelled)
            _strokeCancelled = false;

        if (!_strokeActive || _lastLayer is null)
        {
            ResetStrokeState();
            return;
        }

        var dirty = _lastLayer.Pixels.EndStroke();
        ToolManager.NotifyStrokeCommitted(ctx, _lastLayer, dirty);
        ResetStrokeState();
    }

    private void ResetStrokeState()
    {
        _strokeActive = false;
        _lastPixel = null;
        _lastLayer = null;
    }
}
