using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Pixeller.AppServices;
using Pixeller.Rendering.Tiles;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Pixeller.Rendering;

// Draws the tile scene, grid and hover highlight in one Skia command stream.
internal sealed class TileCanvasDrawOperation(
    TileScenePlan plan,
    Size viewport,
    int modelW,
    int modelH,
    double scale,
    Vector2 offset,
    double renderScaling,
    BitmapInterpolationMode interpolation,
    PixelPoint? hoverPixel,
    Color? hoverColor,
    bool gridEnabled,
    Color gridColor,
    int gridMaxSize,
    IReadOnlySet<TileCoord>? dirtyTiles) : ICustomDrawOperation
{
    private static readonly SKColor Transparent = new(0, 0, 0, 0);

    private static class Fps
    {
        private const float Margin = 8;
        private const float PaddingX = 8;
        private const float PaddingY = 5;

        public static readonly SKTypeface Typeface =
            SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;
        public static readonly SKFont Font = new(Typeface, 16);
        public static readonly SKPaint Text = new() { Color = SKColors.White, IsAntialias = true };
        public static readonly SKPaint Background = new()
        {
            Color = new SKColor(0, 0, 0, 160),
            IsAntialias = true,
        };

        public static void Draw(SKCanvas canvas, double value)
        {
            var label = $"{value:0} fps";
            var textW = Font.MeasureText(label, Text);
            var metrics = Font.Metrics;
            var textH = metrics.Descent - metrics.Ascent;

            // Coordinates are in DIPs; the canvas matrix applies render scaling, so the HUD keeps
            // a fixed visual size at any DPI and the box is sized from the measured text.
            var rect = new SKRect(
                Margin,
                Margin,
                Margin + textW + PaddingX * 2,
                Margin + textH + PaddingY * 2);

            canvas.DrawRect(rect, Background);
            canvas.DrawText(
                label,
                rect.Left + PaddingX,
                rect.Top + PaddingY - metrics.Ascent,
                SKTextAlign.Left,
                Font,
                Text);
        }
    }

    private static readonly ConditionalWeakTable<GRContext, GpuTilePipeline> Pipelines = [];

    private readonly TileScenePlan _plan = plan;
    private readonly Size _viewport = viewport;
    private readonly int _modelW = modelW;
    private readonly int _modelH = modelH;
    private readonly double _scale = scale;
    private readonly Vector2 _offset = offset;
    private readonly double _renderScaling = renderScaling > 0 ? renderScaling : 1;
    private readonly BitmapInterpolationMode _interpolation = interpolation;
    private readonly PixelPoint? _hoverPixel = hoverPixel;
    private readonly SKColor _hoverColor = hoverColor is Color color
        ? new SKColor(color.R, color.G, color.B, color.A)
        : Transparent;
    private readonly bool _gridEnabled = gridEnabled;
    private readonly SKColor _gridColor = new(gridColor.R, gridColor.G, gridColor.B, gridColor.A);
    private readonly int _gridMaxSize = gridMaxSize;
    private readonly IReadOnlySet<TileCoord>? _dirtyTiles = dirtyTiles;

    public Rect Bounds => new(0, 0, _viewport.Width, _viewport.Height);

    public bool HitTest(Point p) => true;
    public bool Equals(ICustomDrawOperation? other) => false;
    public void Dispose() => _plan.Dispose();

    public void Render(ImmediateDrawingContext context)
    {
        var fps = ResourceManager.DeveloperMode ? FrameCounter.Canvas.Tick() : 0;
        var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
        if (feature is null)
            return;

        using var lease = feature.Lease();
        var canvas = lease.SkCanvas;

        var renderScaling = Math.Abs(canvas.TotalMatrix.ScaleX);
        if (renderScaling <= 0)
            renderScaling = (float)_renderScaling;

        var layout = new PixelCanvasLayout(
            _viewport,
            _modelW,
            _modelH,
            _scale,
            _offset,
            renderScaling);

        if (layout.Scale <= 0 || layout.ModelW <= 0 || layout.ModelH <= 0)
            return;

        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, (float)layout.Viewport.Width, (float)layout.Viewport.Height));

        var deviceScale = layout.Scale * layout.RenderScaling;
        var document = deviceScale >= 1
            ? new SKRect(
                layout.CellToDipX(0),
                layout.CellToDipY(0),
                layout.CellToDipX(layout.ModelW),
                layout.CellToDipY(layout.ModelH))
            : new SKRect(
                (float)layout.SrcToDipX(0),
                (float)layout.SrcToDipY(0),
                (float)layout.SrcToDipX(layout.ModelW),
                (float)layout.SrcToDipY(layout.ModelH));

        var pipeline = ResolvePipeline(lease.GrContext);
        TileScene.WarmTiles(
            _plan,
            _dirtyTiles,
            pipeline,
            _interpolation,
            (float)deviceScale);

        canvas.Save();
        canvas.ClipRect(document);
        TileScene.Draw(
            canvas,
            _plan,
            (float)layout.OriginX,
            (float)layout.OriginY,
            (float)layout.Scale,
            _interpolation,
            (float)layout.RenderScaling,
            pipeline);
        canvas.Restore();

        DrawHover(canvas, layout);
        DrawGrid(canvas, layout);

        if (fps > 0)
            Fps.Draw(canvas, fps);

        canvas.Restore();
    }

    private static GpuTilePipeline? ResolvePipeline(GRContext? context)
        => context is null ? null : Pipelines.GetValue(context, value => new GpuTilePipeline(value));

    private void DrawHover(SKCanvas canvas, PixelCanvasLayout layout)
    {
        if (_hoverPixel is not PixelPoint pixel ||
            _hoverColor.Alpha == 0 ||
            layout.Scale < 1 ||
            (uint)pixel.X >= (uint)layout.ModelW ||
            (uint)pixel.Y >= (uint)layout.ModelH)
            return;

        var left = layout.CellToDipX(pixel.X);
        var top = layout.CellToDipY(pixel.Y);
        var right = layout.CellToDipX(pixel.X + 1);
        var bottom = layout.CellToDipY(pixel.Y + 1);

        using var paint = new SKPaint
        {
            Color = _hoverColor,
            IsAntialias = false,
        };

        canvas.DrawRect(new SKRect(left, top, right, bottom), paint);
    }

    private void DrawGrid(SKCanvas canvas, PixelCanvasLayout layout)
    {
        if (!_gridEnabled || layout.Scale < 1 || layout.ModelW <= 0 || layout.ModelH <= 0)
            return;

        if (layout.Viewport.Width / layout.Scale > _gridMaxSize ||
            layout.Viewport.Height / layout.Scale > _gridMaxSize)
            return;

        var startX = Math.Max(0, (int)Math.Floor((0 - layout.OriginX) / layout.Scale));
        var endX = Math.Min(layout.ModelW, (int)Math.Ceiling((layout.Viewport.Width - layout.OriginX) / layout.Scale));
        var startY = Math.Max(0, (int)Math.Floor((0 - layout.OriginY) / layout.Scale));
        var endY = Math.Min(layout.ModelH, (int)Math.Ceiling((layout.Viewport.Height - layout.OriginY) / layout.Scale));

        var top = layout.CellToDipY(0);
        var bottom = layout.CellToDipY(layout.ModelH);
        var left = layout.CellToDipX(0);
        var right = layout.CellToDipX(layout.ModelW);
        var half = (float)(0.5 / layout.RenderScaling);

        using var paint = new SKPaint
        {
            Color = _gridColor,
            IsAntialias = false,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = (float)(1 / layout.RenderScaling),
        };

        for (var x = startX; x <= endX; x++)
        {
            var position = layout.CellToDipX(x) + half;
            canvas.DrawLine(position, top, position, bottom, paint);
        }

        for (var y = startY; y <= endY; y++)
        {
            var position = layout.CellToDipY(y) + half;
            canvas.DrawLine(left, position, right, position, paint);
        }
    }
}
