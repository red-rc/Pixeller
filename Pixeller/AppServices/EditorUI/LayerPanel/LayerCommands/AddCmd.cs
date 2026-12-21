using Avalonia.Controls;
using Pixeller.AppServices.Canvas;
using Pixeller.Helpers;
using Pixeller.Models.Canvas;
using Pixeller.ViewModels;
using System;
using System.Linq;

namespace Pixeller.AppServices.EditorUI.LayerPanel.LayerCommands;

public class AddCmd(LayerPanelVM vm, ListBox layerListBox, TopLevel topLevel) : LayerCmdBase(vm, layerListBox, topLevel)
{
    public void Execute(LayerManager? layerManager)
    {
        if (layerManager is null || !CanExecute) return;

        var newLayer = new LayerModel(
            Vm.OriginalWidth,
            Vm.OriginalHeight,
            LayerNameHelper.GetNewLayerName(layerManager)
        );

        var targetIndex = layerManager.ActiveLayer is null ? 0 : Math.Max(0, layerManager.Layers.IndexOf(layerManager.ActiveLayer));
        layerManager.Layers.Insert(targetIndex, newLayer);

        var item = Vm.LayerItems.FirstOrDefault(x => x.Layer == newLayer);
        if (item is null) return;
        LayerListBox.SelectedItems?.Clear();
        LayerListBox.SelectedItems?.Add(item);
    }
}
