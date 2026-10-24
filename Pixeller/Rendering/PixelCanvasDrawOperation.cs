using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using System;
using System.Collections.Generic;

namespace Pixeller.Rendering;

internal sealed class PixelCanvasLayer
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int Columns { get; init; }
    public required int Rows { get; init; }
    public required SKImage?[] Tiles { get; init; }
    public required float Opacity { get; init; }
}

/// <summary>
/// Draws all image layers, the grid and the hover highlight in one Skia command
/// stream. At 1x and above the image is sampled by <c>PixelCanvasShader.sksl</c>
/// so cells share the overlay's snapped device-pixel boundaries. Below 1x the
/// tiles use Skia's image sampler, which interpolates the whole layer without a
/// runtime shader per tile.
/// </summary>
internal sealed class PixelCanvasDrawOperation(
    PixelCanvasLayout layout,
    IReadOnlyList<PixelCanvasLayer> layers,
    SKRuntimeEffect effect,
    BitmapInterpolationMode interpolation,
    PixelPoint? hoverPixel,
    Color? hoverColor,
    bool gridEnabled,
    Color gridColor,
    int gridMaxSize) : ICustomDrawOperation
{
    private static readonly SKColor Transparent = new(0, 0, 0, 0);

    private readonly PixelCanvasLayout _layout = layout;
    private readonly IReadOnlyList<PixelCanvasLayer> _layers = layers;
    private readonly SKRuntimeEffect _effect = effect;
    private readonly BitmapInterpolationMode _interpolation = interpolation;
    private readonly PixelPoint? _hoverPixel = hoverPixel;
    private readonly SKColor _hoverColor = hoverColor is Color color
        ? new SKColor(color.R, color.G, color.B, color.A)
        : Transparent;
    private readonly bool _gridEnabled = gridEnabled;
    private readonly SKColor _gridColor = new(gridColor.R, gridColor.G, gridColor.B, gridColor.A);
    private readonly int _gridMaxSize = gridMaxSize;

    public Rect Bounds => new(0, 0, _layout.Viewport.Width, _layout.Viewport.Height);

    // The operation covers the whole canvas. Returning true makes the Canvas
    // participate in normal pointer hit-testing; the operation's clip still
    // limits the hit area to the control.
    public bool HitTest(Point p) => true;

    public bool Equals(ICustomDrawOperation? other) => false;

    public void Dispose()
    {
    }

    public void Render(ImmediateDrawingContext context)
    {
        var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
        if (feature is null)
            return;

        using var lease = feature.Lease();
        var canvas = lease.SkCanvas;

        // The custom operation canvas is expressed in DIP and Avalonia applies
        // RenderScaling through TotalMatrix. Use the actual matrix value so the
        // shader, grid and hover use one physical-pixel grid.
        var renderScaling = Math.Abs(canvas.TotalMatrix.ScaleX);
        if (renderScaling <= 0)
            renderScaling = (float)_layout.RenderScaling;

        var layout = new PixelCanvasLayout(
            _layout.Viewport,
            _layout.ModelW,
            _layout.ModelH,
            _layout.Scale,
            _layout.Offset,
            renderScaling);

        if (layout.Scale <= 0 || layout.ModelW <= 0 || layout.ModelH <= 0)
            return;

        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, (float)layout.Viewport.Width, (float)layout.Viewport.Height));

        DrawLayers(canvas, layout);
        DrawHover(canvas, layout);
        DrawGrid(canvas, layout);

        canvas.Restore();
    }

    private void DrawLayers(SKCanvas canvas, PixelCanvasLayout layout)
    {
        if (_layers.Count == 0)
            return;

        var viewLeft = 0.0;
        var viewTop = 0.0;
        var viewRight = layout.Viewport.Width;
        var viewBottom = layout.Viewport.Height;
        var downscale = layout.Scale < 1;
        var sampling = GetSampling(_interpolation, layout.Scale > 1);

        foreach (var layer in _layers)
        {
            if (layer.Opacity <= 0 || layer.Width <= 0 || layer.Height <= 0)
                continue;

            var srcLeft = Math.Max(0.0, Math.Floor((viewLeft - layout.OriginX) / layout.Scale));
            var srcTop = Math.Max(0.0, Math.Floor((viewTop - layout.OriginY) / layout.Scale));
            var srcRight = Math.Min(layer.Width, Math.Ceiling((viewRight - layout.OriginX) / layout.Scale));
            var srcBottom = Math.Min(layer.Height, Math.Ceiling((viewBottom - layout.OriginY) / layout.Scale));

            if (srcRight <= srcLeft || srcBottom <= srcTop)
                continue;

            var tileX0 = Math.Max(0, (int)srcLeft / SkiaLayerCache.TileSize);
            var tileX1 = Math.Min(layer.Columns - 1, ((int)srcRight - 1) / SkiaLayerCache.TileSize);
            var tileY0 = Math.Max(0, (int)srcTop / SkiaLayerCache.TileSize);
            var tileY1 = Math.Min(layer.Rows - 1, ((int)srcBottom - 1) / SkiaLayerCache.TileSize);

            var alpha = (byte)Math.Clamp((int)MathF.Round(layer.Opacity * 255f), 0, 255);
            if (alpha == 0)
                continue;

            using var downscalePaint = downscale
                ? new SKPaint
                {
                    Color = new SKColor(255, 255, 255, alpha),
                    IsAntialias = false,
                }
                : null;

            for (var tileY = tileY0; tileY <= tileY1; tileY++)
            {
                for (var tileX = tileX0; tileX <= tileX1; tileX++)
                {
                    var image = layer.Tiles[tileY * layer.Columns + tileX];
                    if (image is null)
                        continue;

                    var srcX0 = tileX * SkiaLayerCache.TileSize;
                    var srcY0 = tileY * SkiaLayerCache.TileSize;
                    var srcX1 = Math.Min(layer.Width, srcX0 + SkiaLayerCache.TileSize);
                    var srcY1 = Math.Min(layer.Height, srcY0 + SkiaLayerCache.TileSize);
                    if (srcX1 <= srcX0 || srcY1 <= srcY0)
                        continue;

                    var imageLeft = Math.Max(0, srcX0 - 1);
                    var imageTop = Math.Max(0, srcY0 - 1);
                    var imageRight = Math.Min(layer.Width, srcX1 + 1);
                    var imageBottom = Math.Min(layer.Height, srcY1 + 1);
                    var imageW = imageRight - imageLeft;
                    var imageH = imageBottom - imageTop;
                    if (imageW <= 0 || imageH <= 0)
                        continue;

                    var continuous = _interpolation != BitmapInterpolationMode.None;
                    var left = continuous
                        ? layout.SrcToDipX(srcX0)
                        : layout.CellToDipX(srcX0);
                    var top = continuous
                        ? layout.SrcToDipY(srcY0)
                        : layout.CellToDipY(srcY0);
                    var right = continuous
                        ? layout.SrcToDipX(srcX1)
                        : layout.CellToDipX(srcX1);
                    var bottom = continuous
                        ? layout.SrcToDipY(srcY1)
                        : layout.CellToDipY(srcY1);

                    if (right <= viewLeft || bottom <= viewTop || left >= viewRight || top >= viewBottom)
                        continue;

                    if (downscalePaint is not null)
                    {
                        // Draw the tile with its one-pixel border so the linear
                        // sampler can read across the tile seam. The clip keeps
                        // adjacent tiles from painting over each other.
                        var outer = new SKRect(
                            (float)layout.SrcToDipX(imageLeft),
                            (float)layout.SrcToDipY(imageTop),
                            (float)layout.SrcToDipX(imageRight),
                            (float)layout.SrcToDipY(imageBottom));
                        var inner = new SKRect(
                            (float)left,
                            (float)top,
                            (float)right,
                            (float)bottom);

                        canvas.Save();
                        canvas.ClipRect(inner);
                        canvas.DrawImage(image, outer, sampling, downscalePaint);
                        canvas.Restore();
                        continue;
                    }

                    using var texture = image.ToShader(
                        SKShaderTileMode.Clamp,
                        SKShaderTileMode.Clamp,
                        sampling);

                    using var uniforms = new SKRuntimeEffectUniforms(_effect)
                    {
                        ["uOffset"] = new SKPoint(layout.OriginDeviceX, layout.OriginDeviceY),
                        ["uScale"] = new SKPoint(layout.ScaleDevice, layout.ScaleDevice),
                        ["uTileOrigin"] = new SKPoint(imageLeft, imageTop),
                        ["uTileSize"] = new SKPoint(imageW, imageH),
                        ["uPixelRatio"] = (float)layout.RenderScaling,
                        ["uSnapCells"] = continuous ? 0f : 1f,
                    };

                    using var shader = _effect.ToShader(
                        uniforms,
                        new SKRuntimeEffectChildren(_effect) { ["uImage"] = texture });

                    using var paint = new SKPaint
                    {
                        Shader = shader,
                        Color = new SKColor(255, 255, 255, alpha),
                        IsAntialias = false,
                    };

                    canvas.DrawRect(new SKRect((float)left, (float)top, (float)right, (float)bottom), paint);
                }
            }
        }
    }

    private static SKSamplingOptions GetSampling(BitmapInterpolationMode interpolation, bool isUpscaling) =>
        interpolation switch
        {
            BitmapInterpolationMode.None =>
                new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None),
            BitmapInterpolationMode.LowQuality =>
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None),
            BitmapInterpolationMode.MediumQuality =>
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear),
            BitmapInterpolationMode.HighQuality => isUpscaling
                ? new SKSamplingOptions(SKCubicResampler.Mitchell)
                : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear),
            _ => new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None),
        };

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
