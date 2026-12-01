using DynamicData;
using DynamicData.Binding;
using Pixeller.AppServices;
using Pixeller.AppServices.Canvas;
using Pixeller.Models.LayerPanel;
using System;
using System.Collections.ObjectModel;
using System.Linq;

namespace Pixeller.ViewModels;

public class LayerPanelVM : ReactiveObject
{
    private LayerManager? _layerManager;
    public ObservableCollectionExtended<LayerItem> LayerItems { get; } = [];
    private IDisposable? _layerManagerSubscription;

    public int OriginalWidth;
    public int OriginalHeight;

    public LayerItem? SelLayerItem
    {
        get;
        set
        {
            if (value == field) return;

            this.RaiseAndSetIfChanged(ref field, value);

            if (value is not null && _layerManager is not null)
                _layerManager.ActiveLayer = value.Layer;

            this.RaisePropertyChanged(nameof(Opacity));
        }
    }

    public ObservableCollection<LayerItem>? SelLayerItems
    {
        get;
        set
        {
            if (value == field || value is null) return;
            this.RaiseAndSetIfChanged(ref field, value);
        }
    }

    public byte Opacity
    {
        get => (byte)((_layerManager?.ActiveLayer?.Opacity ?? 1f) * 100);
        set
        {
            if (_layerManager?.ActiveLayer is null)
                return;

            foreach (var item in SelLayerItems ?? [])
                item.Layer.Opacity = value / 100f;

            this.RaisePropertyChanged(nameof(Opacity));
        }
    }

    public LayerPanelVM()
    {
        Services.Settings.WhenAnyValue(x => x.Theme).Subscribe(_ =>
        {
            foreach (var item in LayerItems)
                item.RefreshIcons();
        });
        Services.Settings.WhenAnyValue(x => x.Language).Subscribe(_ =>
        {
            foreach (var item in LayerItems)
                item.RefreshTags();
        });
    }

    public void SetLayerManager(LayerManager? layerManager)
    {
        if (layerManager is null) return;

        _layerManagerSubscription?.Dispose();

        foreach (var item in LayerItems) 
            item.Dispose();

        LayerItems.Clear();
        SelLayerItem = null;
        _layerManager = layerManager;

        _layerManagerSubscription = _layerManager.Layers
            .ToObservableChangeSet()
            .Transform(layer => new LayerItem(layer))
            .OnItemRemoved(item => item.Dispose())
            .Bind(LayerItems)
            .Subscribe();

        SelLayerItem = LayerItems.FirstOrDefault();

        if (SelLayerItem is not null)
        {
            OriginalWidth = SelLayerItem.Layer.Width;
            OriginalHeight = SelLayerItem.Layer.Height;
        }
    }
}
