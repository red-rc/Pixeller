using Pixeller.Models.Canvas;
using System.Runtime.CompilerServices;

namespace Pixeller.Rendering;

/// <summary>
/// Remembers which layer a duplicate came from, so its cache can share the
/// existing tile and level images instead of rebuilding them.
/// </summary>
internal static class LayerImageSharing
{
    private static readonly ConditionalWeakTable<LayerModel, LayerModel> Sources = new();
    private static readonly ConditionalWeakTable<LayerModel, SkiaLayerCache> Prebuilt = new();

    public static void Register(LayerModel duplicate, LayerModel source) =>
        Sources.AddOrUpdate(duplicate, source);

    public static bool TryGetSource(LayerModel duplicate, out LayerModel source) =>
        Sources.TryGetValue(duplicate, out source!);

    /// <summary>Hands a ready-made cache (a fork of a clipboard snapshot) to the renderer.</summary>
    public static void RegisterCache(LayerModel layer, SkiaLayerCache cache) =>
        Prebuilt.AddOrUpdate(layer, cache);

    public static bool TryTakeCache(LayerModel layer, out SkiaLayerCache cache)
    {
        if (Prebuilt.TryGetValue(layer, out var found))
        {
            Prebuilt.Remove(layer);
            cache = found;
            return true;
        }

        cache = null!;
        return false;
    }
}
