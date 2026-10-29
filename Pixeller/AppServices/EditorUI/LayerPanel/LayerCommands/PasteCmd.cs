using Avalonia.Controls;
using Pixeller.AppServices.Canvas;
using Pixeller.Helpers;
using Pixeller.Models.Canvas;
using Pixeller.Rendering;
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

        var model = await ClipboardImageService.GetModel(clipboard);
        if (model is not null)
        {
            LayerPasteHelper.InsertPasted(model, layerManager, Vm);
            return;
        }

        var token = await ClipboardImageService.GetLayerToken(clipboard);
        var snapshot = ClipboardSnapshots.Take(token);
        if (snapshot is { Count: > 0 })
        {
            InsertSnapshot(snapshot, layerManager);
            return;
        }

        var layers = await ClipboardImageService.GetLayers(clipboard);
        if (layers is null) return;

        InsertLayers(layers, layerManager);
    }

    public void InsertLayers(List<LayerModel> layers, LayerManager layerManager, IReadOnlyList<LayerModel>? shareSources = null, bool cloneData = true)
    {
        var activeLayerItem = Vm.LayerItems.FirstOrDefault(x => x.Layer == layerManager.ActiveLayer);
        var idx = activeLayerItem is not null ? Vm.LayerItems.IndexOf(activeLayerItem) : -1;
        idx = Math.Max(idx, 0);

        List<LayerModel> newLayers = [];
        for (var i = 0; i < layers.Count; i++)
        {
            var layer = cloneData
                ? new LayerModel(
                    layers[i].Width,
                    layers[i].Height,
                    (byte[])layers[i].Data.Clone(),
                    LayerNameHelper.GetLayerName(layerManager, layers[i].Name),
                    layers[i].IsEmpty)
                {
                    Opacity = layers[i].Opacity,
                    IsVisible = layers[i].IsVisible,
                    IsLocked = layers[i].IsLocked
                }
                : layers[i];

            layerManager.Layers.Insert(idx + i, layer);

            if (shareSources is not null && i < shareSources.Count)
                Pixeller.Rendering.LayerImageSharing.Register(layer, shareSources[i]);

            newLayers.Add(layer);
        }

        RestoreSelection(newLayers);
    }

    private void InsertSnapshot(
        IReadOnlyList<(LayerModel Copy, SkiaLayerCache Cache)> snapshot,
        LayerManager layerManager)
    {
        var activeLayerItem = Vm.LayerItems.FirstOrDefault(x => x.Layer == layerManager.ActiveLayer);
        var idx = activeLayerItem is not null ? Vm.LayerItems.IndexOf(activeLayerItem) : -1;
        idx = Math.Max(idx, 0);

        List<LayerModel> newLayers = [];
        for (var i = 0; i < snapshot.Count; i++)
        {
            var copy = snapshot[i].Copy;
            var layer = new LayerModel(
                copy.Width,
                copy.Height,
                (byte[])copy.Data.Clone(),
                LayerNameHelper.GetLayerName(layerManager, copy.Name),
                copy.IsEmpty)
            {
                Opacity = copy.Opacity,
                IsVisible = copy.IsVisible,
                IsLocked = copy.IsLocked
            };

            LayerImageSharing.RegisterCache(layer, ClipboardSnapshots.Fork(layer, snapshot[i].Cache));
            layerManager.Layers.Insert(idx + i, layer);
            newLayers.Add(layer);
        }

        RestoreSelection(newLayers);
    }
}
