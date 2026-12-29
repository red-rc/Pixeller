using DynamicData;
using DynamicData.Binding;
using Pixeller.AppServices;
using Pixeller.AppServices.Canvas;
using Pixeller.Models.LayerPanel;
using ReactiveUI.SourceGenerators;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive.Disposables;

namespace Pixeller.ViewModels;

public partial class LayerPanelVM : ReactiveObject, IDisposable
{
    private LayerManager? _layerManager;
    public ObservableCollectionExtended<LayerItem> LayerItems { get; } = [];
    private readonly SerialDisposable _layerManagerSubscription = new();
    private readonly CompositeDisposable _subscriptions = [];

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
            this.RaisePropertyChanged(nameof(IsOpacityControlVisible));
        }
    }

    [Reactive] public partial Action<LayerItem?>? SelectRequested { get; set; }

    public void SelectLayerItem(LayerItem? item)
    {
        SelLayerItem = item;
        SelectRequested?.Invoke(item);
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

    public bool IsOpacityControlVisible => SelLayerItem is not null;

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
        _subscriptions.Add(_layerManagerSubscription);
        _subscriptions.Add(Services.Settings.WhenAnyValue(x => x.Theme).Subscribe(_ =>
        {
            foreach (var item in LayerItems)
                item.RefreshIcons();
        }));
        _subscriptions.Add(Services.Settings.WhenAnyValue(x => x.Language).Subscribe(_ =>
        {
            foreach (var item in LayerItems)
                item.RefreshTags();
        }));
    }

    public void SetLayerManager(LayerManager? layerManager)
    {
        if (layerManager is null) return;

        _layerManagerSubscription.Disposable = null;

        foreach (var item in LayerItems) 
            item.Dispose();

        LayerItems.Clear();
        SelLayerItem = null;
        SelLayerItems = [];
        _layerManager = layerManager;

        _layerManagerSubscription.Disposable = _layerManager.Layers
            .ToObservableChangeSet()
            .Transform(layer => new LayerItem(layer))
            .OnItemRemoved(item => item.Dispose())
            .Bind(LayerItems)
            .Subscribe();

        SelectLayerItem(LayerItems.FirstOrDefault());

        if (SelLayerItem is not null)
        {
            OriginalWidth = SelLayerItem.Layer.Width;
            OriginalHeight = SelLayerItem.Layer.Height;
        }
    }

    public void Dispose()
    {
        _subscriptions.Dispose();

        foreach (var item in LayerItems.ToArray())
            item.Dispose();

        GC.SuppressFinalize(this);
    }
}
