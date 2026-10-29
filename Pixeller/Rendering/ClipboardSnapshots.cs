using Pixeller.Models.Canvas;
using System;
using System.Collections.Generic;

namespace Pixeller.Rendering;

/// <summary>
/// Holds the layer images of the last in-app copy. A paste forks these forks,
/// so it shares every tile that the source has not changed since the copy.
/// </summary>
internal static class ClipboardSnapshots
{
    public static readonly string TokenFormat = "x-pixeller-layers-token";

    private static ClipboardState? _current;

    public static string? Token => _current?.Token;

    public static void Replace(IReadOnlyList<LayerModel> sources, IReadOnlyList<LayerModel> copies)
    {
        var state = new ClipboardState(Guid.NewGuid().ToString("N"));
        var complete = sources.Count == copies.Count && sources.Count > 0;

        for (var i = 0; complete && i < sources.Count; i++)
        {
            if (!SkiaLayerCache.TryGetLive(sources[i], out var cache))
            {
                complete = false;
                break;
            }

            state.Entries.Add((copies[i], SkiaLayerCache.Fork(cache, sources[i])));
        }

        if (!complete)
        {
            foreach (var (_, cache) in state.Entries)
                cache.Dispose();

            state.Entries.Clear();
        }

        var previous = _current;
        _current = complete ? state : null;

        if (previous is not null)
        {
            foreach (var (_, cache) in previous.Entries)
                cache.Dispose();
        }
    }

    public static IReadOnlyList<(LayerModel Copy, SkiaLayerCache Cache)>? Take(string? token) =>
        token is not null && _current is not null && _current.Token == token ? _current.Entries : null;

    public static SkiaLayerCache Fork(LayerModel layer, SkiaLayerCache snapshot) =>
        SkiaLayerCache.Fork(snapshot, layer);

    private sealed class ClipboardState(string token)
    {
        public string Token { get; } = token;
        public List<(LayerModel Copy, SkiaLayerCache Cache)> Entries { get; } = [];
    }
}
