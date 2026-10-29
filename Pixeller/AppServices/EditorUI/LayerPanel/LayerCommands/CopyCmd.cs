using Avalonia.Controls;
using Avalonia.Input;
using Pixeller.AppServices.Canvas;
using Pixeller.Helpers;
using Pixeller.Models.Canvas;
using Pixeller.ViewModels;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Pixeller.AppServices.EditorUI.LayerPanel.LayerCommands;

public class CopyCmd(LayerPanelVM vm, ListBox layerListBox, TopLevel topLevel) : LayerCmdBase(vm, layerListBox, topLevel)
{
    public async Task Execute(LayerManager? layerManager)
    {
        if (Vm.SelLayerItems is null || Vm.SelLayerItems.Count == 0 || layerManager is null || !CanExecute) return;

        var sources = GetSources();
        var layers = GetLayers(layerManager);
        if (TopLevel.Clipboard is not { } clipboard || layers is null || layers.Count == 0) return;

        var shared = sources is not null && sources.Count == layers.Count;
        if (shared)
            Pixeller.Rendering.ClipboardSnapshots.Replace(sources!, layers);

        var item = await Task.Run(() => 
            DataTransferItem.Create(LayerClipboardSerializer.FormatId, LayerClipboardSerializer.Serialize(layers)));

        var dataTransfer = new DataTransfer();
        dataTransfer.Add(item);

        if (shared && Pixeller.Rendering.ClipboardSnapshots.Token is string token)
        {
            dataTransfer.Add(DataTransferItem.Create(
                LayerClipboardSerializer.TokenFormat,
                System.Text.Encoding.UTF8.GetBytes(token)));
        }

        await clipboard.SetDataAsync(dataTransfer);
    }

    public List<LayerModel>? GetSources()
    {
        if (Vm.SelLayerItems is null || Vm.SelLayerItems.Count == 0) return null;

        var ordered = GetOrdered(Vm.SelLayerItems);
        return ordered.Count == 0 ? null : [.. ordered.Select(x => x.Layer)];
    }

    public List<LayerModel>? GetLayers(LayerManager layerManager)
    {
        if (Vm.SelLayerItems is null || Vm.SelLayerItems.Count == 0) return null;

        var ordered = GetOrdered(Vm.SelLayerItems);
        if (ordered.Count == 0) return null;

        List<LayerModel> layers = [.. ordered.Select(x => new LayerModel(
            x.Layer.Width,
            x.Layer.Height,
            (byte[])x.Layer.Data.Clone(),
            LayerNameHelper.GetLayerName(layerManager, x.Layer.Name),
            x.Layer.IsEmpty)
        {
            Opacity = x.Layer.Opacity,
            IsVisible = x.Layer.IsVisible,
            IsLocked = x.Layer.IsLocked
        })];

        return layers;
    }
}