using SkiaSharp;
using System;
using System.Collections.Generic;

namespace Pixeller.Rendering.Tiles;

// Uploads tile pixels as GPU mipmapped textures; Skia builds the mip chain on the GPU.
internal sealed class GpuTilePipeline(GRContext context)
{
    public GRContext Context { get; } = context;

    public SKImage UploadMipmapped(SKImage image)
    {
        try
        {
            return image.ToTextureImage(Context, mipmapped: true) ?? image;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Tile mipmap upload failed: {ex.Message}");
            return image;
        }
    }

    public TileImage[]? BuildLevels(TileImage source, int maxLevel)
    {
        if (maxLevel <= 0)
            return null;

        var levels = new List<TileImage>(maxLevel);
        try
        {
            var current = source;
            for (var level = 0; level < maxLevel; level++)
            {
                var next = Reduce(current);
                if (next is null)
                    break;

                levels.Add(next.Value);
                current = next.Value;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Tile level build failed: {ex.Message}");
        }

        return levels.Count == 0 ? null : [.. levels];
    }

    private TileImage? Reduce(TileImage source)
    {
        var width = Math.Max(1, (source.Width + 1) / 2);
        var height = Math.Max(1, (source.Height + 1) / 2);
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);

        using var surface = SKSurface.Create(Context, true, info);
        if (surface is null)
            return null;

        surface.Canvas.DrawImage(
            source.Image,
            SKRect.Create(width, height),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None),
            null);

        // Snapshot is reference counted and independent of the surface; the level set owns it.
        var reduced = surface.Snapshot();
        return reduced is null ? null : new TileImage(reduced, width, height);
    }
}
