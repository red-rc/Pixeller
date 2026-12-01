using Avalonia.Controls;
using Pixeller.AppServices.Canvas;
using Pixeller.ViewModels;
using System.Threading.Tasks;

namespace Pixeller.AppServices.EditorUI.LayerPanel.LayerCommands;

public class DuplicateCmd(LayerPanelVM vm, ListBox layerListBox, TopLevel topLevel) : LayerCmdBase(vm, layerListBox, topLevel)
{
    public async Task Execute(LayerManager? layerManager)
    {
        if (layerManager is null || !CanExecute) return;

        var copy = new CopyCmd(Vm, LayerListBox, TopLevel);
        var sources = copy.GetSources();
        if (sources is null || sources.Count == 0) return;

        var layers = await copy.GetLayersAsync(layerManager);
        if (layers is null || layers.Count == 0) return;

        new PasteCmd(Vm, LayerListBox, TopLevel).InsertLayers(layers, layerManager, clonePixels: false);
    }
}