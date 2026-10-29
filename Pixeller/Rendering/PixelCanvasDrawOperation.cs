using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Pixeller.AppServices;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Pixeller.Rendering;

internal sealed class PixelCanvasLayer
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int Columns { get; init; }
    public required int Rows { get; init; }
    public required int Level { get; init; }
    public required int CoarseLevel { get; init; }
    public required float CoarseWeight { get; init; }
    public required SKImage?[] Tiles { get; init; }
    public required SKImage?[]? CoarseTiles { get; init; }
    public required SKImage?[] BaseTiles { get; init; }

    /// <summary>Tiles hidden by an opaque layer above; nothing has to be drawn there.</summary>
    public bool[]? SkipTiles { get; init; }

    public required float Opacity { get; init; }
}

/// <summary>
/// Draws all image layers, the grid and the hover highlight in one Skia command
/// stream. At 1x and above the image is sampled by <c>PixelCanvasShader.sksl</c>
/// so cells share the overlay's snapped device-pixel boundaries. Below 1x the
/// image is drawn from pre-reduced level tiles through Skia's image sampler.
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
    private static readonly SKTypeface HudTypeface = SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default;
    private static readonly SKFont HudFont = new(HudTypeface, 14);
    private static readonly SKPaint HudBackground = new() { Color = new SKColor(0, 0, 0, 140), IsAntialias = true };
    private static readonly SKPaint HudText = new() { Color = SKColors.White, IsAntialias = true };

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
        var fps = ResourceManager.DeveloperMode ? FrameCounter.Tick() : 0;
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

        if (ResourceManager.DeveloperMode)
        {
            canvas.DrawRect(new SKRect(6, 6, 96, 30), HudBackground);
            canvas.DrawText($"fps {fps:0}", 12, 24, SKTextAlign.Left, HudFont, HudText);
        }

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
        var sampling = GetSampling(_interpolation, layout.ScaleDevice > 1);

        // The coarse level is always stretched by up to 2x in the blend, so a
        // bilinear pass is enough there; only the fine level uses cubic. When the
        // coarse level stands alone it keeps the cubic sampler.
        var coarseSampling = _interpolation == BitmapInterpolationMode.HighQuality
            ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None)
            : sampling;

        // A level that falls back to base tiles is only a short-lived placeholder
        // (import/open). Mipmapped linear looks smooth there; cubic without mips
        // aliases badly at these scales.
        var baseSampling = _interpolation == BitmapInterpolationMode.HighQuality
            ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)
            : sampling;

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
                ? new SKPaint { IsAntialias = false }
                : null;

            for (var tileY = tileY0; tileY <= tileY1; tileY++)
            {
                for (var tileX = tileX0; tileX <= tileX1; tileX++)
                {
                    var index = tileY * layer.Columns + tileX;
                    if (layer.SkipTiles is not null && layer.SkipTiles[index])
                        continue;

                    if (downscalePaint is null)
                    {
                        DrawShadedTile(canvas, layout, layer, tileX, tileY, alpha, sampling);
                        continue;
                    }

                    // Blend the two neighbouring levels in premultiplied space.
                    // Drawing the coarse level first with a derived alpha and then
                    // the fine one makes the result (1-t)*fine + t*coarse while the
                    // layer coverage still matches its opacity. Near the ends of a
                    // band the other level contributes so little that skipping its
                    // whole pass is invisible and saves a full image fill.
                    var t = layer.CoarseWeight;
                    if (layer.CoarseTiles is null || t <= 0.06f || layer.CoarseLevel <= layer.Level)
                    {
                        downscalePaint.Color = new SKColor(255, 255, 255, alpha);
                        DrawDownscaleTile(canvas, layout, layer, tileX, tileY, layer.Level, layer.Tiles, layer.CoarseTiles, layer.CoarseLevel, downscalePaint, sampling, baseSampling);
                        continue;
                    }

                    if (t >= 0.94f)
                    {
                        downscalePaint.Color = new SKColor(255, 255, 255, alpha);
                        DrawDownscaleTile(canvas, layout, layer, tileX, tileY, layer.CoarseLevel, layer.CoarseTiles!, layer.Tiles, layer.Level, downscalePaint, sampling, baseSampling);
                        continue;
                    }

                    var o = alpha / 255f;
                    var fineAlpha = (byte)Math.Clamp((int)MathF.Round((1 - t) * alpha), 0, 255);
                    var coarseAlpha = (byte)Math.Clamp(
                        (int)MathF.Round(255f * t * o / (1f - (1f - t) * o)), 0, 255);

                    if (coarseAlpha > 0)
                    {
                        downscalePaint.Color = new SKColor(255, 255, 255, coarseAlpha);
                        DrawDownscaleTile(canvas, layout, layer, tileX, tileY, layer.CoarseLevel, layer.CoarseTiles!, layer.Tiles, layer.Level, downscalePaint, coarseSampling, baseSampling);
                    }

                    if (fineAlpha > 0)
                    {
                        downscalePaint.Color = new SKColor(255, 255, 255, fineAlpha);
                        DrawDownscaleTile(canvas, layout, layer, tileX, tileY, layer.Level, layer.Tiles, layer.CoarseTiles, layer.CoarseLevel, downscalePaint, sampling, baseSampling);
                    }
                }
            }
        }
    }

    private void DrawShadedTile(
        SKCanvas canvas,
        PixelCanvasLayout layout,
        PixelCanvasLayer layer,
        int tileX,
        int tileY,
        byte alpha,
        SKSamplingOptions sampling)
    {
        var image = layer.Tiles[tileY * layer.Columns + tileX];
        if (image is null)
            return;

        var srcX0 = tileX * SkiaLayerCache.TileSize;
        var srcY0 = tileY * SkiaLayerCache.TileSize;
        var srcX1 = Math.Min(layer.Width, srcX0 + SkiaLayerCache.TileSize);
        var srcY1 = Math.Min(layer.Height, srcY0 + SkiaLayerCache.TileSize);
        if (srcX1 <= srcX0 || srcY1 <= srcY0)
            return;

        var imageLeft = Math.Max(0, srcX0 - SkiaLayerCache.TileBorder);
        var imageTop = Math.Max(0, srcY0 - SkiaLayerCache.TileBorder);
        var imageRight = Math.Min(layer.Width, srcX1 + SkiaLayerCache.TileBorder);
        var imageBottom = Math.Min(layer.Height, srcY1 + SkiaLayerCache.TileBorder);
        var imageW = imageRight - imageLeft;
        var imageH = imageBottom - imageTop;
        if (imageW <= 0 || imageH <= 0)
            return;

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

        if (right <= 0 || bottom <= 0 || left >= layout.Viewport.Width || top >= layout.Viewport.Height)
            return;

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

    private void DrawDownscaleTile(
        SKCanvas canvas,
        PixelCanvasLayout layout,
        PixelCanvasLayer layer,
        int tileX,
        int tileY,
        int level,
        SKImage?[] tiles,
        SKImage?[]? fallbackTiles,
        int fallbackLevel,
        SKPaint paint,
        SKSamplingOptions sampling,
        SKSamplingOptions baseSampling)
    {
        var index = tileY * layer.Columns + tileX;

        // A reduced tile can still be in the background build after a zoom. Use
        // the other level of the pair; sampling a full-size base tile at a small
        // scale is far more expensive and turns a zoom into a frame drop.
        var image = tiles[index];
        if (image is null && fallbackTiles is not null)
        {
            image = fallbackTiles[index];
            level = fallbackLevel;
        }

        if (image is null)
            return;

        if (level == 0)
            sampling = baseSampling;

        var srcX0 = tileX * SkiaLayerCache.TileSize;
        var srcY0 = tileY * SkiaLayerCache.TileSize;
        var srcX1 = Math.Min(layer.Width, srcX0 + SkiaLayerCache.TileSize);
        var srcY1 = Math.Min(layer.Height, srcY0 + SkiaLayerCache.TileSize);
        if (srcX1 <= srcX0 || srcY1 <= srcY0)
            return;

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

        if (right <= 0 || bottom <= 0 || left >= layout.Viewport.Width || top >= layout.Viewport.Height)
            return;

        // Level 0 still uses the base tile, so the reduced grid starts at the
        // base tile size.
        var block = 1 << level;
        var nominal = SkiaLayerCache.TileSize >> level;
        var border = level > 0
            ? SkiaLayerCache.LevelBorder
            : SkiaLayerCache.TileBorder;
        var levelW = Math.Max(1, (layer.Width + block - 1) >> level);
        var levelH = Math.Max(1, (layer.Height + block - 1) >> level);

        var imageX0 = Math.Max(0, tileX * nominal - border);
        var imageY0 = Math.Max(0, tileY * nominal - border);
        var imageX1 = Math.Min(levelW, tileX * nominal + nominal + border);
        var imageY1 = Math.Min(levelH, tileY * nominal + nominal + border);
        var levelImageW = imageX1 - imageX0;
        var levelImageH = imageY1 - imageY0;
        if (levelImageW <= 0 || levelImageH <= 0)
            return;

        // The image border lets the kernel read across tile seams; the clip keeps
        // adjacent tiles from painting over each other.
        var outer = new SKRect(
            (float)layout.SrcToDipX(imageX0 << level),
            (float)layout.SrcToDipY(imageY0 << level),
            (float)layout.SrcToDipX(imageX1 << level),
            (float)layout.SrcToDipY(imageY1 << level));
        var inner = new SKRect(
            (float)left,
            (float)top,
            (float)right,
            (float)bottom);

        canvas.Save();
        canvas.ClipRect(inner);
        canvas.DrawImage(image, outer, sampling, paint);
        canvas.Restore();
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
                : new SKSamplingOptions(SKCubicResampler.CatmullRom),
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
