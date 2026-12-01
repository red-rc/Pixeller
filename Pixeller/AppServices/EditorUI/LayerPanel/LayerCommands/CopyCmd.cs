using Avalonia.Controls;
using Avalonia.Input;
using Pixeller.AppServices.Canvas;
using Pixeller.Helpers;
using Pixeller.Models.Canvas;
using Pixeller.ViewModels;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Pixeller.AppServices.EditorUI.LayerPanel.LayerCommands;

public class CopyCmd(LayerPanelVM vm, ListBox layerListBox, TopLevel topLevel) : LayerCmdBase(vm, layerListBox, topLevel)
{
    public async Task Execute(LayerManager? layerManager)
    {
        if (Vm.SelLayerItems is null || Vm.SelLayerItems.Count == 0 || layerManager is null || !CanExecute) return;

        var layers = await GetLayersAsync(layerManager);
        if (layers is null || layers.Count == 0) return;

        if (TopLevel.Clipboard is not { } clipboard)
        {
            foreach (var layer in layers)
                layer.Dispose();

            return;
        }

        // The snapshot owns the copy-on-write layers. Replacing it releases the previous Ctrl+C;
        var token = LayerClipboard.Replace(layers);
        var item = DataTransferItem.Create(LayerClipboardSerializer.TokenFormat, Encoding.UTF8.GetBytes(token));

        var dataTransfer = new DataTransfer();
        dataTransfer.Add(item);

        await clipboard.SetDataAsync(dataTransfer);
    }

    public List<LayerModel>? GetSources()
    {
        if (Vm.SelLayerItems is null || Vm.SelLayerItems.Count == 0) return null;

        var ordered = GetOrdered(Vm.SelLayerItems);
        return ordered.Count == 0 ? null : [.. ordered.Select(x => x.Layer)];
    }

    public Task<List<LayerModel>?> GetLayersAsync(LayerManager layerManager)
    {
        if (Vm.SelLayerItems is null || Vm.SelLayerItems.Count == 0)
            return Task.FromResult<List<LayerModel>?>(null);

        var ordered = GetOrdered(Vm.SelLayerItems);
        if (ordered.Count == 0)
            return Task.FromResult<List<LayerModel>?>(null);

        var sources = ordered.Select(x => x.Layer).ToList();

        var layers = new List<LayerModel>(sources.Count);
        foreach (var source in sources)
        {
            layers.Add(new LayerModel(
                source.Width,
                source.Height,
                source.Pixels.Clone(),
                LayerNameHelper.GetLayerName(layerManager, source.Name))
            {
                Opacity = source.Opacity,
                IsVisible = source.IsVisible,
                IsLocked = source.IsLocked
            });
        }

        return Task.FromResult<List<LayerModel>?>(layers);
    }
}
