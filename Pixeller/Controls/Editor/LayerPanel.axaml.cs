using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Pixeller.AppServices;
using Pixeller.AppServices.Canvas;
using Pixeller.AppServices.EditorUI.LayerPanel;
using Pixeller.Models.Canvas;
using Pixeller.Models.LayerPanel;
using Pixeller.UI;
using Pixeller.ViewModels;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive.Linq;

namespace Pixeller.Controls.Editor;

public partial class LayerPanel : UserControl, ILayerPanelContext
{
    private readonly LayerPanelVM? _vm;
    public LayerPanelVM ViewModel => _vm!;
    public ICanvasContext? GetCanvasContext() =>
        Services.Navigation.GetViewModel() is EditorVM vm ? vm.Canvas : null;

    public static readonly StyledProperty<LayerManager?> LayerManagerProperty =
        AvaloniaProperty.Register<LayerPanel, LayerManager?>(nameof(LayerManager));

    public LayerManager? LayerManager
    {
        get => GetValue(LayerManagerProperty);
        set => SetValue(LayerManagerProperty, value);
    }

    private Point _mousePressPos;
    private bool _dragging;

    public LayerCmdList LayerCommands { get; private set; } = null!;
    private LayerDnDManager DndManager { get; set; } = null!;
    private IDisposable? _transformSubscription;

    private void AddClick(object? sender, RoutedEventArgs e) => LayerCommands?.AddCmd.Execute(LayerManager);
    public void DeleteClick(object? sender, RoutedEventArgs e) => LayerCommands?.DeleteCmd.Execute(LayerManager);
    public void DuplicateClick(object? sender, RoutedEventArgs e) => LayerCommands?.DuplicateCmd.Execute(LayerManager);
    public void GroupClick(object? sender, RoutedEventArgs e) => LayerCommands?.GroupCmd.Execute(LayerManager);

    private void ToTheTopClick(object? sender, RoutedEventArgs e) => LayerCommands?.MoveCmd.Execute(LayerManager, true);
    private void ToTheBottomClick(object? sender, RoutedEventArgs e) => LayerCommands?.MoveCmd.Execute(LayerManager, false);

    public void RenameClick(object? sender, RoutedEventArgs e) => ShowAndFocusTextBox();

    public LayerModel? GetActiveLayer() => LayerManager?.ActiveLayer;
    public ObservableCollection<LayerModel>? GetLayers() => LayerManager?.Layers;
    public ObservableCollection<LayerModel> GetSelLayers()
    {
        return new ObservableCollection<LayerModel>(
            _vm?.SelLayerItems?
                .OrderBy(LayerListBox.Items.IndexOf)
                .Select(x => x.Layer)
                .Where(x => x != null)!
        );
    }

    public LayerPanel()
    {
        _vm = new LayerPanelVM();
        DataContext = _vm;
        InitializeComponent();

        LayerListBox.AddHandler(PointerPressedEvent, OnItemPointerPressed, RoutingStrategies.Tunnel);
        LayerListBox.AddHandler(PointerMovedEvent, OnItemPointerMoved, RoutingStrategies.Tunnel);
        LayerListBox.AddHandler(PointerReleasedEvent, OnItemPointerReleased, RoutingStrategies.Tunnel);
        LayerListBox.AddHandler(PointerPressedEvent, OnLockButtonPointerPressed, RoutingStrategies.Tunnel);

        this.GetObservable(LayerManagerProperty).Subscribe(_ =>
        {
            _vm?.SetLayerManager(LayerManager);
            DndManager?.LayerManager = LayerManager;
            SubscribeTransformState();
        });
    }

    private void SubscribeTransformState()
    {
        _transformSubscription?.Dispose();
        _transformSubscription = null;

        if (Services.Navigation.GetViewModel() is not EditorVM editorVM) return;

        _transformSubscription = editorVM.WhenAnyValue(e => e.IsTransforming).Subscribe(isTransforming =>
        {
            for (var i = 0; i < LayerListBox.ItemCount; i++)
            {
                if (LayerListBox.ContainerFromIndex(i) is ListBoxItem item)
                    item.Classes.Set("disabled", isTransforming);
            }
        });
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        var topLevel = TopLevel.GetTopLevel(this)!;

        if (_vm is null) return;
        LayerCommands = new LayerCmdList(_vm, LayerListBox, topLevel);
        DndManager = new LayerDnDManager(LayerListBox, FloatingHost, CountBadge, CountBadgeText, LayerManager);
    }

    private void LayerListBox_PointerPressed(object? sender, PointerPressedEventArgs e) => LayerListBox.SelectedItems?.Clear();

    private void LayerListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        => _vm?.SelLayerItems = new ObservableCollection<LayerItem>(LayerListBox.SelectedItems?.OfType<LayerItem>() ?? []);

    private void OnItemPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Services.Navigation.GetViewModel() is EditorVM editorVM && editorVM.IsTransforming)
        {
            e.Handled = true;
            return;
        }

        if (e.Source is not Control source) return;

        if (AncestorElementNotNull<InstantToggleButton>(source))
        {
            if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
            {
                e.Handled = true;
                return;
            }
            else if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
        }

        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed && AncestorElementNotNull<ListBoxItem>(source))
        {
            if (AncestorElementNotNull<InstantToggleButton>(source) || AncestorElementNotNull<Preview>(source)) return;
            ShowFlyout(e.GetPosition(this));
        }

        if (!CanPress(e)) return;

        var pressedListBoxItem = source?.FindAncestorOfType<ListBoxItem>();

        if (pressedListBoxItem is not null
            && e.GetCurrentPoint(this).Properties.IsRightButtonPressed
            && LayerListBox.SelectedItems?.Count < 2)
        {
            LayerListBox.SelectedItems?.Clear();
            pressedListBoxItem.IsSelected = true;
        }

        var selected = LayerListBox.SelectedItems?
            .Cast<LayerItem>()
            .OrderBy(LayerListBox.Items.IndexOf)
            .Select(item => LayerListBox.ContainerFromItem(item) as ListBoxItem)
            .OfType<ListBoxItem>()
            .ToList() ?? [];

        if (pressedListBoxItem is not null && !selected.Contains(pressedListBoxItem))
            DndManager.DraggedItems = [pressedListBoxItem];
        else
            DndManager.DraggedItems = selected;

        _mousePressPos = e.GetPosition(this);
        DndManager.ItemHeight = (int)(DndManager.DraggedItems.FirstOrDefault()?.Bounds.Height ?? 0);
    }

    private void OnItemPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!CanStartDrag(e)) return;

        var dx = e.GetPosition(this).X - _mousePressPos.X;
        var dy = e.GetPosition(this).Y - _mousePressPos.Y;

        if (!_dragging)
        {
            if (dx * dx + dy * dy < 100) return;
            DndManager.StartDragVisual();
        }

        _dragging = true;

        if (DndManager.DraggedItems.Count > 3)
        {
            CountBadge.IsVisible = true;
            CountBadgeText.Text = $"{DndManager.DraggedItems.Count} layers";
            Avalonia.Controls.Canvas.SetLeft(CountBadge, e.GetPosition(this).X + 5);
            Avalonia.Controls.Canvas.SetTop(CountBadge, e.GetPosition(this).Y + 5);
        }

        DndManager.AutoScrollIfNeeded(e);
        var target = DndManager.GetTargetIndex(e);

        if (target != DndManager.TargetIdx)
        {
            DndManager.TargetIdx = target;
            DndManager.AnimateItems();
        }

        if (FloatingHost.Children.Count > 0)
        {
            for (var i = 0; i < FloatingHost.Children.Count; i++)
            {
                var top = Math.Clamp(
                    e.GetPosition(FloatingHost).Y + i * DndManager.ItemHeight,
                    i * DndManager.ItemHeight,
                    LayerListBox.Bounds.Height + i * DndManager.ItemHeight);
                Avalonia.Controls.Canvas.SetTop(FloatingHost.Children[i], top);
            }
        }
    }

    private void OnItemPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _dragging = false;
        DndManager.ResetItemsTransform();

        if (DndManager.TargetIdx.HasValue && DndManager.DraggedItems.Count > 0 && LayerManager is not null)
            DndManager.MoveGroupTo(DndManager.TargetIdx.Value);

        DndManager.CleanupDrag();
    }

    private void OnLockButtonPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is not Control source) return;

        var toggleButton = source.FindAncestorOfType<InstantToggleButton>(includeSelf: true);
        if (toggleButton is not { Tag: "Lock/Unlock" } || toggleButton.DataContext is not LayerItem clickedItem) return;

        var newValue = !clickedItem.IsLocked;

        if (_vm?.SelLayerItems is { Count: > 0 } sel && sel.Any(i => i == clickedItem))
        {
            foreach (var item in sel)
                item.IsLocked = newValue;
        }
        else
            clickedItem.IsLocked = newValue;

        e.Handled = true;
    }

    private void TextBlock_DoubleTapped(object? sender, TappedEventArgs e) => ShowAndFocusTextBox(sender);

    private void RenameTextBox_KeyDown(object? sender, KeyEventArgs e)
    {
        var textBox = (TextBox)sender!;
        var item = textBox.DataContext as LayerItem;

        switch (e.Key)
        {
            case Key.Enter:
                item?.Layer.Name = textBox.Text?.Trim() ?? "";
                item?.IsEditing = false;
                e.Handled = true;
                break;
            case Key.Escape:
                item?.Name = "";
                item?.IsEditing = false;
                e.Handled = true;
                break;
            case Key.Left:
            case Key.Right:
                e.Handled = true;
                break;
        }
    }

    private void RenameTextBox_LostFocus(object? sender, FocusChangedEventArgs e)
    {
        var textBox = (TextBox)sender!;
        var item = textBox.DataContext as LayerItem;

        Dispatcher.UIThread.Post(() =>
        {
            if (textBox.IsFocused) return;
            item?.IsEditing = false;
            item?.Layer.Name = textBox.Text?.Trim() ?? "";
        }, DispatcherPriority.Input);
    }

    private void ShowAndFocusTextBox(object? sender = null)
    {
        TextBlock? textBlock;

        if (sender is not null)
            textBlock = (TextBlock)sender;
        else if (_vm?.SelLayerItem is not null)
        {
            var container = LayerListBox.ContainerFromItem(_vm.SelLayerItem);
            textBlock = container?.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault();
        }
        else
            return;

        if (textBlock is null) return;

        var grid = textBlock.FindAncestorOfType<Grid>();
        var textBox = grid?.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "RenameTextBox");

        (textBlock.DataContext as LayerItem)?.IsEditing = true;
        Dispatcher.UIThread.Post(() =>
        {
            textBox?.Focus();
            textBox?.SelectAll();
        }, DispatcherPriority.Loaded);
    }

    private void ShowFlyout(Point point)
    {
        var flyout = new Flyout
        {
            Placement = PlacementMode.Pointer,
            ShowMode = FlyoutShowMode.Standard,
            VerticalOffset = -6
        };

        flyout.Content = new LayerContextMenu(this, flyout.Hide);

        flyout.Popup.Opened += (_, _) =>
        {
            if (flyout.Popup.Child is not FlyoutPresenter presenter) return;

            var content = presenter.GetVisualDescendants().OfType<LayerContextMenu>().FirstOrDefault();
            if (content is null) return;

            var popupScreenPos = content.PointToScreen(new Point(0, 0));
            var clickScreenPos = this.PointToScreen(point);

            var dx = popupScreenPos.X < clickScreenPos.X ? 6 : -6;

            flyout.Popup.HorizontalOffset = dx;
        };

        flyout.ShowAt(LayerListBox, showAtPointer: true);
    }

    private bool CanStartDrag(PointerEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || LayerManager is null || LayerManager.Layers.Count <= 1
            || DndManager.DraggedItems.Count == 0
            || Services.Navigation.GetViewModel() is not EditorVM editorVM || editorVM.IsTransforming
            || AncestorElementNotNull<ScrollBar>(e.Source as Control)) return false;

        return true;
    }

    private bool CanPress(PointerEventArgs e)
    {
        var properties = e.GetCurrentPoint(this).Properties;

        if (!(properties.IsLeftButtonPressed || properties.IsRightButtonPressed)
            || _dragging
            || LayerManager?.Layers.Count <= 1
            || AncestorElementNotNull<ScrollBar>(e.Source as Control)) return false;

        return true;
    }

    private static bool AncestorElementNotNull<T>(Control? source) where T : Control
        => source?.FindAncestorOfType<T>(includeSelf: true) is not null;
}