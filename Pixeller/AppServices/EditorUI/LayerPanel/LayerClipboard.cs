using Pixeller.Models.Canvas;
using System;
using System.Collections.Generic;

namespace Pixeller.AppServices.EditorUI.LayerPanel;

/// <summary>
/// In-process clipboard for layer copies. Ctrl+C stores copy-on-write layer
/// snapshots, so it does not materialise or duplicate any tile pixels; Ctrl+V
/// clones them again and pays only for the tiles that are actually edited.
/// </summary>
internal static class LayerClipboard
{
    private static List<LayerModel> _layers = [];
    private static string? _token;

    public static string Replace(IReadOnlyList<LayerModel> layers)
    {
        DisposeLayers();

        _layers = [.. layers];
        _token = Guid.NewGuid().ToString("N");
        return _token;
    }

    public static IReadOnlyList<LayerModel>? Take(string? token)
        => token is not null && token == _token ? _layers : null;

    private static void DisposeLayers()
    {
        foreach (var layer in _layers)
            layer.Dispose();

        _layers.Clear();
        _token = null;
    }
}
