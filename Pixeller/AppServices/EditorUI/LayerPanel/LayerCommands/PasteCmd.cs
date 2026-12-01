using Avalonia.Controls;
using Pixeller.AppServices.Canvas;
using Pixeller.Helpers;
using Pixeller.Models.Canvas;
using Pixeller.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Pixeller.AppServices.EditorUI.LayerPanel.LayerCommands;

public class PasteCmd(LayerPanelVM vm, ListBox layerListBox, TopLevel topLevel) : LayerCmdBase(vm, layerListBox, topLevel)
{
    public async Task Execute(LayerManager? layerManager)
    {
        if (layerManager is null || !CanExecute || TopLevel.Clipboard is not { } clipboard) return;

        var token = await ClipboardImageService.GetLayerToken(clipboard);
        if (LayerClipboard.Take(token) is { Count: > 0 } snapshot)
        {
            InsertLayers([.. snapshot], layerManager);
            return;
        }

        var model = await ClipboardImageService.GetModel(clipboard);
        if (model is not null)
        {
            await LayerPasteHelper.InsertPastedAsync(model, layerManager, Vm);
            return;
        }

        var layers = await ClipboardImageService.GetLayers(clipboard);
        if (layers is null) return;

        try
        {
            InsertLayers(layers, layerManager);
        }
        finally
        {
            foreach (var layer in layers)
                layer.Dispose();
        }
    }

    public void InsertLayers(List<LayerModel> layers, LayerManager layerManager, bool clonePixels = true)
    {
        var activeLayerItem = Vm.LayerItems.FirstOrDefault(x => x.Layer == layerManager.ActiveLayer);
        var idx = activeLayerItem is not null ? Vm.LayerItems.IndexOf(activeLayerItem) : -1;
        idx = Math.Max(idx, 0);

        List<LayerModel> newLayers = [];
        for (var i = 0; i < layers.Count; i++)
        {
            var source = layers[i];
            var layer = clonePixels
                ? new LayerModel(
                    source.Width,
                    source.Height,
                    source.Pixels.Clone(),
                    LayerNameHelper.GetLayerName(layerManager, source.Name))
                {
                    Opacity = source.Opacity,
                    IsVisible = source.IsVisible,
                    IsLocked = source.IsLocked
                }
                : source;

            layerManager.Layers.Insert(idx + i, layer);
            newLayers.Add(layer);
        }

        RestoreSelection(newLayers);
    }
}
