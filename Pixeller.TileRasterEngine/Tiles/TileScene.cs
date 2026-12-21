using Avalonia;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Pixeller.TileRasterEngine.Tiles;

internal static class TileScene
{
    public static bool TryGetRange(
        int modelW,
        int modelH,
        SKRect viewport,
        float originX,
        float originY,
        float scale,
        out int tileX0,
        out int tileY0,
        out int tileX1,
        out int tileY1)
    {
        var columns = (modelW + TileGrid.TileSize - 1) / TileGrid.TileSize;
        var rows = (modelH + TileGrid.TileSize - 1) / TileGrid.TileSize;

        tileX0 = Math.Max(0, (int)Math.Floor((viewport.Left - originX) / scale / TileGrid.TileSize));
        tileY0 = Math.Max(0, (int)Math.Floor((viewport.Top - originY) / scale / TileGrid.TileSize));
        tileX1 = Math.Min(columns - 1, (int)Math.Floor((viewport.Right - originX) / scale / TileGrid.TileSize));
        tileY1 = Math.Min(rows - 1, (int)Math.Floor((viewport.Bottom - originY) / scale / TileGrid.TileSize));

        return tileX1 >= tileX0 && tileY1 >= tileY0;
    }

    public static void Draw(
        SKCanvas canvas,
        TileScenePlan plan,
        float originX,
        float originY,
        float scale,
        BitmapInterpolationMode mode,
        float renderScaling,
        GRContext? context)
    {
        if (plan.Count == 0 || scale <= 0)
            return;

        var renderScale = renderScaling > 0 ? renderScaling : 1f;
        var zoomDevice = scale * renderScale;

        var useMips = mode is BitmapInterpolationMode.MediumQuality or BitmapInterpolationMode.HighQuality;
        var sampling = TileSamplingFor(mode, zoomDevice);
        using var paint = new SKPaint { IsAntialias = false };

        for (var i = 0; i < plan.Items.Count; i++)
        {
            DrawTile(canvas,
                plan.Items[i],
                originX,
                originY,
                scale,
                useMips,
                sampling,
                renderScaling,
                context,
                paint);
        }
    }

    private static void DrawTile(
        SKCanvas canvas,
        TileDrawItem item,
        float originX,
        float originY,
        float scale,
        bool useMips,
        SKSamplingOptions sampling,
        float renderScaling,
        GRContext? context,
        SKPaint paint)
    {
        var tile = item.Tile;
        var bounds = item.Bounds;

        // Snapping only holds at or above 1:1; below it, cells would drift from their content.
        var snap = scale * renderScaling >= 1f;
        var left = snap ? Snap(originX + bounds.X * scale, renderScaling) : originX + bounds.X * scale;
        var top = snap ? Snap(originY + bounds.Y * scale, renderScaling) : originY + bounds.Y * scale;
        var right = snap ? Snap(originX + bounds.Right * scale, renderScaling) : originX + bounds.Right * scale;
        var bottom = snap ? Snap(originY + bounds.Bottom * scale, renderScaling) : originY + bounds.Bottom * scale;

        if (right <= left || bottom <= top)
            return;

        var dst = new SKRect(left, top, right, bottom);

        if (tile.TileKind == TileData.Kind.Solid)
        {
            var color = tile.SolidColor;
            paint.Shader = null;
            paint.Color = new SKColor(color.Red, color.Green, color.Blue, (byte)Math.Clamp(MathF.Round(color.Alpha * item.Opacity), 0f, 255f));
            canvas.DrawRect(dst, paint);
            return;
        }

        var texture = tile.Texture;
        if (texture is null) return;

        var image = texture.Base;

        if (useMips && context is not null)
        {
            using var lease = texture.AcquireMipmapped(context);
            if (lease.HasImage)
                image = lease.Image;
        }

        // Fit the whole texture, border ring included, to the snapped cell; clip so filtering reads across the seam.
        var outer = TileOuter(dst, bounds, image);
        paint.Shader = null;
        paint.Color = new SKColor(255, 255, 255, (byte)Math.Clamp(MathF.Round(item.Opacity * 255f), 0f, 255f));
        canvas.Save();
        canvas.ClipRect(dst);
        canvas.DrawImage(image.Image, new SKRect(0, 0, image.Width, image.Height), outer, sampling, paint);
        canvas.Restore();
    }

    // Derive texel scale from the actual level size so every level lands on the same device rect.
    internal static SKRect TileOuter(SKRect dst, PixelRect bounds, TileImage image)
    {
        var cellScaleX = dst.Width / bounds.Width;
        var cellScaleY = dst.Height / bounds.Height;
        var texelScaleX = cellScaleX * TileGrid.TextureSize / image.Width;
        var texelScaleY = cellScaleY * TileGrid.TextureSize / image.Height;
        var imageLeft = dst.Left - TileGrid.Border * cellScaleX;
        var imageTop = dst.Top - TileGrid.Border * cellScaleY;

        return new SKRect(
            imageLeft,
            imageTop,
            imageLeft + image.Width * texelScaleX,
            imageTop + image.Height * texelScaleY);
    }

    private static float Snap(float value, float renderScaling)
        => renderScaling > 0 ? MathF.Floor(value * renderScaling + 0.5f) / renderScaling : value;

    private static readonly SKCubicResampler UpscaleCubic = new(0f, 0.25f);
    public static SKSamplingOptions TileSamplingFor(BitmapInterpolationMode mode, float zoom = 1f) => mode switch
    {
        BitmapInterpolationMode.None => new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None),
        BitmapInterpolationMode.HighQuality => zoom < 1f
            ? new SKSamplingOptions(maxAniso: 4)
            : new SKSamplingOptions(UpscaleCubic),
        _ => new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear),
    };
}
