using Avalonia;
using Avalonia.Media.Imaging;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Threading;

namespace Pixeller.Rendering.Tiles;

internal readonly record struct TileLayer(TileGrid Grid, float Opacity, bool Visible);
internal readonly record struct TileDrawItem(TileCoord Coord, TileData Tile, PixelRect Bounds, float Opacity);

// Per-frame retained draw list; top-down scan for occlusion, bottom-up draw order.
internal sealed class TileScenePlan : IDisposable
{
    private static readonly Stack<TileScenePlan> Pool = [];
    private static readonly Lock PoolLock = new();

    private readonly List<TileDrawItem> _items = [];
    private bool[] _covered = [];
    private bool _returned;

    public int Count => _items.Count;
    public IReadOnlyList<TileDrawItem> Items => _items;

    public static TileScenePlan Rent()
    {
        lock (PoolLock)
        {
            if (Pool.Count == 0)
                return new TileScenePlan();

            var plan = Pool.Pop();
            plan._returned = false;
            return plan;
        }
    }

    public void Build(
        IReadOnlyList<TileLayer> layers,
        int modelW,
        int modelH,
        SKRect viewport,
        float originX,
        float originY,
        float scale)
    {
        Reset();

        if (layers.Count == 0 || modelW <= 0 || modelH <= 0 || scale <= 0)
            return;

        if (!TileScene.TryGetRange(
            modelW,
            modelH,
            viewport,
            originX,
            originY,
            scale,
            out var tileX0,
            out var tileY0,
            out var tileX1,
            out var tileY1))
        {
            return;
        }

        var visibleW = tileX1 - tileX0 + 1;
        var visibleH = tileY1 - tileY0 + 1;
        var visibleCount = visibleW * visibleH;
        if (_covered.Length < visibleCount)
            _covered = new bool[visibleCount];

        Array.Clear(_covered, 0, visibleCount);

        // Top-down: a covered slot is never drawn by a lower layer, so stop once all are covered.
        var coveredCount = 0;
        for (var layerIndex = layers.Count - 1; layerIndex >= 0; layerIndex--)
        {
            var layer = layers[layerIndex];
            if (!layer.Visible || layer.Opacity <= 0f)
                continue;

            for (var tileY = tileY0; tileY <= tileY1; tileY++)
            {
                var localRow = (tileY - tileY0) * visibleW;
                for (var tileX = tileX0; tileX <= tileX1; tileX++)
                {
                    var localIndex = localRow + tileX - tileX0;
                    if (_covered[localIndex])
                        continue;

                    var tile = layer.Grid.Get(tileX, tileY);
                    if (tile is null || !tile.Retain())
                        continue;

                    var coord = new TileCoord(tileX, tileY);
                    _items.Add(new TileDrawItem(
                        coord,
                        tile,
                        layer.Grid.Bounds(tileX, tileY),
                        layer.Opacity));

                    if (layer.Opacity >= 1f && tile.IsOpaque)
                    {
                        _covered[localIndex] = true;
                        coveredCount++;
                    }
                }
            }

            if (coveredCount == visibleCount)
                break;
        }

        _items.Reverse();
    }

    private void Reset()
    {
        for (var i = 0; i < _items.Count; i++)
            _items[i].Tile.Release();

        _items.Clear();
    }

    public void Dispose()
    {
        if (_returned)
            return;

        _returned = true;
        Reset();

        lock (PoolLock)
            Pool.Push(this);
    }
}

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
        GpuTilePipeline? pipeline)
    {
        if (plan.Count == 0 || scale <= 0)
            return;

        var renderScale = renderScaling > 0 ? renderScaling : 1f;
        var zoomDevice = scale * renderScale;
        var useMips = mode == BitmapInterpolationMode.MediumQuality && zoomDevice < 1f;
        var useLevels = mode == BitmapInterpolationMode.HighQuality && zoomDevice < 1f;
        var level = useLevels
            ? TileSampling.LevelForZoom(zoomDevice, TileTexture.MaxLevels)
            : 0;
        var sampling = TileSampling.For(mode, zoomDevice, level);

        using var paint = new SKPaint { IsAntialias = false };

        for (var i = 0; i < plan.Items.Count; i++)
        {
            DrawTile(
                canvas,
                plan.Items[i],
                originX,
                originY,
                scale,
                useMips,
                useLevels,
                level,
                sampling,
                renderScaling,
                pipeline,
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
        bool useLevels,
        int level,
        SKSamplingOptions sampling,
        float renderScaling,
        GpuTilePipeline? pipeline,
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
        if (texture is null)
            return;

        var image = texture.Base;

        if (useLevels && pipeline is not null && level > 0)
        {
            using var lease = texture.AcquireLevels(pipeline, level);
            if (lease.HasImage)
                image = lease.Image;
        }
        else if (useMips && pipeline is not null)
        {
            using var lease = texture.AcquireMipmapped(pipeline);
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

    // Synchronous, no budget: a changed tile must never be drawn from a stale base level.
    public static void WarmTiles(
        TileScenePlan plan,
        IReadOnlySet<TileCoord>? dirtyTiles,
        GpuTilePipeline? pipeline,
        BitmapInterpolationMode mode,
        float zoomDevice)
    {
        if (pipeline is null || dirtyTiles is null || dirtyTiles.Count == 0)
            return;

        var useMips = mode == BitmapInterpolationMode.MediumQuality && zoomDevice < 1f;
        var useLevels = mode == BitmapInterpolationMode.HighQuality && zoomDevice < 1f;
        if (!useMips && !useLevels)
            return;

        var level = useLevels
            ? TileSampling.LevelForZoom(zoomDevice, TileTexture.MaxLevels)
            : 0;
        if (useLevels && level <= 0)
            return;

        for (var i = 0; i < plan.Items.Count; i++)
        {
            var item = plan.Items[i];
            if (!dirtyTiles.Contains(item.Coord))
                continue;

            if (item.Tile.Texture is not { } texture)
                continue;

            if (useLevels)
                texture.WarmLevels(pipeline, level);
            else
                texture.WarmMipmap(pipeline);
        }
    }

    private static float Snap(float value, float renderScaling)
        => renderScaling > 0 ? MathF.Floor(value * renderScaling + 0.5f) / renderScaling : value;
}
