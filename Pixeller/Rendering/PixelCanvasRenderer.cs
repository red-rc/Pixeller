using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Pixeller.AppServices.Canvas;
using Pixeller.Models.Canvas;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Numerics;

namespace Pixeller.Rendering;

/// <summary>
/// Owns the SkSL effect and the per-layer Skia texture caches. One instance is
/// reused by <see cref="UI.Canvas"/> for its whole lifetime.
/// </summary>
internal sealed class PixelCanvasRenderer : IDisposable
{
    private const string ShaderResourceName = "Pixeller.Rendering.PixelCanvasShader.sksl";

    private readonly Dictionary<LayerModel, SkiaLayerCache> _caches = [];
    private readonly List<SkiaLayerCache> _retired = [];
    private readonly SKRuntimeEffect? _effect;
    public bool IsAvailable => _effect is not null;

    public PixelCanvasRenderer() => _effect = LoadEffect();

    public PixelCanvasDrawOperation? CreateOperation(
        IReadOnlyList<LayerModel> layers,
        IReadOnlyDictionary<LayerModel, LayerRenderCache> renderCache,
        PixelModel model,
        Rect viewport,
        double scale,
        Vector2 offset,
        double renderScaling,
        BitmapInterpolationMode interpolation,
        PixelPoint? hoverPixel,
        Color? hoverColor,
        bool gridEnabled,
        Color gridColor,
        int gridMaxSize)
    {
        if (_effect is null || model.Width <= 0 || model.Height <= 0 || scale <= 0)
            return null;

        var layout = new PixelCanvasLayout(
            viewport.Size,
            model.Width,
            model.Height,
            scale,
            offset,
            renderScaling);

        // Reconcile caches with the current layer set. Removed layers are kept
        // alive for one more frame because a recorded operation can still draw
        // from their tile images.
        RetireRemovedLayers(layers);

        foreach (var cache in _caches.Values)
            cache.ReleaseRetiredImages();

        foreach (var layer in layers)
        {
            if (!_caches.TryGetValue(layer, out var cache))
            {
                cache = new SkiaLayerCache();
                _caches[layer] = cache;
                cache.Ensure(layer);

                if (renderCache.TryGetValue(layer, out var initialState))
                {
                    initialState.RenderBitmapDirty = false;
                    initialState.DirtyRect = null;
                }

                continue;
            }

            var full = cache.Ensure(layer);

            if (renderCache.TryGetValue(layer, out var state))
            {
                if (full)
                {
                    // A full refresh already contains the latest data, including
                    // any dirty rectangle that is still queued.
                    state.RenderBitmapDirty = false;
                    state.DirtyRect = null;
                }
                else if (state.RenderBitmapDirty && state.DirtyRect is PixelRect dirtyRect)
                {
                    cache.Update(layer, dirtyRect);
                    state.RenderBitmapDirty = false;
                    state.DirtyRect = null;
                }
            }
        }

        var snapshots = new List<PixelCanvasLayer>(layers.Count);
        for (var i = layers.Count - 1; i >= 0; i--)
        {
            var layer = layers[i];
            if (!layer.IsVisible || !_caches.TryGetValue(layer, out var cache))
                continue;

            snapshots.Add(new PixelCanvasLayer
            {
                Width = cache.Width,
                Height = cache.Height,
                Columns = cache.Columns,
                Rows = cache.Rows,
                Tiles = cache.Images,
                Opacity = Math.Clamp(layer.Opacity, 0f, 1f),
            });
        }

        return new PixelCanvasDrawOperation(
            layout,
            snapshots,
            _effect,
            interpolation,
            hoverPixel,
            hoverColor,
            gridEnabled,
            gridColor,
            gridMaxSize);
    }

    private void RetireRemovedLayers(IReadOnlyList<LayerModel> layers)
    {
        foreach (var retired in _retired)
            retired.Dispose();
        _retired.Clear();

        if (_caches.Count == 0)
            return;

        List<LayerModel>? removed = null;
        foreach (var layer in _caches.Keys)
        {
            var found = false;
            for (var i = 0; i < layers.Count; i++)
            {
                if (ReferenceEquals(layers[i], layer))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
                (removed ??= []).Add(layer);
        }

        if (removed is null)
            return;

        foreach (var layer in removed)
        {
            _retired.Add(_caches[layer]);
            _caches.Remove(layer);
        }
    }

    public static PixelPoint? GetPixelAt(ICanvasContext context, Point position, double renderScaling)
    {
        if (context.Model is null)
            return null;

        return PixelCanvasLayout.Create(context.Model, context, renderScaling).PixelAt(position);
    }

    private static SKRuntimeEffect? LoadEffect()
    {
        var assembly = typeof(PixelCanvasRenderer).Assembly;
        using var stream = assembly.GetManifestResourceStream(ShaderResourceName);
        if (stream is null)
        {
            Debug.WriteLine($"Pixel canvas shader resource '{ShaderResourceName}' was not found.");
            return null;
        }

        using var reader = new StreamReader(stream);
        var effect = SKRuntimeEffect.CreateShader(reader.ReadToEnd(), out var errors);
        if (effect is null)
            Debug.WriteLine($"Pixel canvas shader failed to compile: {errors}");

        return effect;
    }

    public void Dispose()
    {
        foreach (var cache in _caches.Values)
            cache.Dispose();

        foreach (var cache in _retired)
            cache.Dispose();

        _caches.Clear();
        _retired.Clear();
        _effect?.Dispose();
    }
}