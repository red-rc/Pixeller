using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Pixeller.AppServices;
using Pixeller.AppServices.EditorUI;
using Pixeller.AppServices.ImageProcessing;
using Pixeller.AppServices.Shell;
using Pixeller.Helpers;
using Pixeller.Models.Canvas;
using Pixeller.TileRasterEngine;
using Pixeller.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;

namespace Pixeller.Controls.Views;

public partial class EditorView : UserControl, IMipPrewarmHost
{
    private readonly LayoutManager _layoutManager;
    private TilePrewarmState? _prewarmState;
    private readonly TooltipManager _tooltipManager;
    private readonly ImageDropHandler _dropHandler;
    private readonly PanelDragController _dragController;
    private HotkeysService? _hotkeysService;

    private IDisposable? _modelSubscription;
    private IDisposable? _settingsSubscription;
    private EditorVM? _subscribedVM;
    private TopLevel? _topLevel;
    private Window? _window;

    private EditorVM? ViewModel => DataContext as EditorVM;

    private readonly List<LayerModel> _addedLayers = [];

    private double _mousePressX;
    private Point? _zoomOrigin;

    private readonly DispatcherTimer _zoomTimer = new(DispatcherPriority.Render) 
    { 
        Interval = TimeSpan.FromMilliseconds(16) 
    };
    private double _pendingZoomLog;
    private Point? _zoomPos;

    private void OnCancelClick(object? sender, RoutedEventArgs e) => OnCancel();
    private void OnConfirmClick(object? sender, RoutedEventArgs e) => OnConfirm();

    private void OnCancel()
    {
        if (ViewModel is null) return;
        if (_addedLayers.Count == 0) return;

        foreach (var layer in _addedLayers)
            ViewModel.LayerManager.Layers.Remove(layer);

        var vm = LayerPanelControl.ViewModel;
        if (vm is null) return;

        if (LayerPanelControl.LayerManager?.Layers.Count > 0)
        {
            var index = Math.Clamp(1, 0, vm.LayerItems.Count - 1);
            LayerPanelControl.LayerListBox.SelectedItems?.Clear();
            LayerPanelControl.LayerListBox.SelectedItems?.Add(vm.LayerItems[index]);
        }

        CompleteConfirmation();
    }

    private void OnConfirm() => CompleteConfirmation();

    private void CompleteConfirmation()
    {
        if (ViewModel is null) return;

        _addedLayers.Clear();
        ViewModel.IsConfirmPanelVisible = false;
    }

    public EditorView()
    {
        InitializeComponent();

        _zoomTimer.Tick += OnZoomTick;

        _layoutManager = new LayoutManager(MainLayout, RectHost, CanvasPanel);
        _tooltipManager = new TooltipManager(Tooltip, TooltipText, RectHost);

        _dropHandler = new ImageDropHandler(
            o => ViewModel?.DragBgOpacity = o,
            v => ViewModel?.IsDragImageVisible = v);

        _dragController = new PanelDragController(MainLayout, FloatingHost, RectHost, _layoutManager);

        DataContextChanged += OnDataContextChanged;
    }

    void IMipPrewarmHost.SetPrewarmState(TilePrewarmState? state) => _prewarmState = state;

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        if (_prewarmState is { } state)
            context.Custom(new TilePrewarmOperation(state));
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        MipPrewarmHelper.Register(this);

        SubscribeTopLevel();
        AttachViewModel();

        if (ViewModel is not null)
        {
            ViewModel.SetCanvas(CanvasControl);
            LayerPanelControl.LayerManager = ViewModel.LayerManager;
            SubscribeModel();
        }

        _layoutManager.InitializeRects();
        _layoutManager.LoadLayout();

        _settingsSubscription?.Dispose();
        _settingsSubscription = Services.Settings.WhenAnyValue(x => x.Layout).Subscribe(_ => _layoutManager.LoadLayout());

        MainLayout.LayoutUpdated += OnMainLayoutLayoutUpdated;

        Dispatcher.UIThread.Post(InvalidateCanvas, DispatcherPriority.Background);
        Dispatcher.UIThread.Post(FocusRoot);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        MipPrewarmHelper.Unregister(this);
        _prewarmState?.Abandon();
        _prewarmState = null;
        UnsubscribeTopLevel();
        DisposeEditorSubscriptions();
        ViewModel?.EndImport();
        base.OnDetachedFromVisualTree(e);
    }

    private void DisposeEditorSubscriptions()
    {
        _modelSubscription?.Dispose();
        _modelSubscription = null;

        _settingsSubscription?.Dispose();
        _settingsSubscription = null;

        _subscribedVM?.LayersPasted -= OnLayersPasted;
        _subscribedVM = null;

        MainLayout.LayoutUpdated -= OnMainLayoutLayoutUpdated;
        _zoomTimer.Stop();
        _hotkeysService = null;
    }

    private void SubscribeTopLevel()
    {
        if (_topLevel is not null) return;

        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel is null) return;

        _topLevel.AddHandler(KeyDownEvent, OnHotkeys, RoutingStrategies.Tunnel);
        _window = _topLevel as Window;
        _window?.Activated += OnWindowActivated;
    }

    private void UnsubscribeTopLevel()
    {
        if (_topLevel is null) return;

        _topLevel.RemoveHandler(KeyDownEvent, OnHotkeys);
        _window?.Activated -= OnWindowActivated;
        _window = null;
        _topLevel = null;
    }

    private void OnWindowActivated(object? sender, EventArgs e)
    {
        if (ViewModel?.IsConfirmPanelVisible != true) return;
        Dispatcher.UIThread.Post(FocusRoot, DispatcherPriority.Input);
    }

    private void InvalidateCanvas() => CanvasControl.InvalidateVisual();

    protected override void OnInitialized()
    {
        base.OnInitialized();

        DragDrop.AddDragOverHandler(this, OnDragOver);
        DragDrop.AddDragLeaveHandler(this, OnDragLeave);
        DragDrop.AddDropHandler(this, OnDrop);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (DataContext is not EditorVM vm || vm.IsTransforming) return;
        _dropHandler.HandleDragOver(e);
    }

    private async void OnDragLeave(object? sender, RoutedEventArgs e)
        => await _dropHandler.HandleDragLeave();

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is not EditorVM vm || vm.IsTransforming || vm.IsImporting || vm.IsWaitCursor) return;

        var files = ImageDropHandler.GetFiles(e).ToList();

        vm.DragBgOpacity = 0;
        vm.IsDragImageVisible = false;
        if (files.Count == 0) return;

        vm.BeginImport(files.Count);

        try
        {
            var results = await Task.WhenAll(files.Select(async f =>
            {
                var errors = new List<string>();
                var model = await ImageImportService.GetPixelModelFromFile(f, false, errors);

                if (model is null && errors.Count == 0)
                    errors.Add(LocalizationService.Get("ImageLoadingError"));

                return (Model: model, Errors: errors);
            }));
            if (ViewModel is null || LayerPanelControl.ViewModel is not { } panelVm) return;

            for (var i = 0; i < results.Length; i++)
            {
                var model = results[i].Model;
                if (model is null) continue;

                await LayerPasteHelper.InsertPastedAsync(model, vm.LayerManager, panelVm, true);

                if (results.Length > 2)
                    vm.ReportProgress(100.0 * (i + 1) / results.Length);
            }

            foreach (var result in results)
            {
                foreach (var error in result.Errors)
                    await ActionService.ShowError(error);
            }
        }
        finally
        {
            if (_addedLayers.Count > 0)
                vm.IsConfirmPanelVisible = true;

            InvalidateCanvas();
            vm.EndImport();
            Dispatcher.UIThread.Post(FocusRoot, DispatcherPriority.Input);
        }
    }

    public void OnLayersPasted(List<LayerModel> layers, EditorVM vm)
    {
        _addedLayers.AddRange(layers);
        if (_addedLayers.Count < 1) return;

        LayerPanelControl.LayerListBox.SelectedItems?.Clear();
        foreach (var layer in _addedLayers)
        {
            var item = LayerPanelControl.ViewModel?.LayerItems.FirstOrDefault(x => x.Layer == layer);
            if (item is not null) LayerPanelControl.LayerListBox.SelectedItems?.Add(item);
        }
    }

    private void AttachViewModel()
    {
        var vm = ViewModel;
        if (ReferenceEquals(_subscribedVM, vm)) return;

        _subscribedVM?.LayersPasted -= OnLayersPasted;

        _subscribedVM = vm;
        _addedLayers.Clear();

        vm?.LayersPasted += OnLayersPasted;
    }

    private async void OnHotkeys(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.LeftCtrl) return;

        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if (focused is TextBox or NumericUpDown) return;

        _hotkeysService ??= new HotkeysService(
            LayerPanelControl.LayerCommands, 
            ViewModel, 
            OnCancel, 
            OnConfirm, 
            CanvasControl.CancelActiveStroke, 
            LayerPanelControl.MoveListSelection);

        var (handled, needsFocus) = await _hotkeysService.Handle(e.KeyModifiers, e.Key);
        if (!handled) return;

        e.Handled = true;
        if (needsFocus) Dispatcher.UIThread.Post(FocusRoot);
    }

    private void FocusRoot()
    {
        var focused = _topLevel?.FocusManager?.GetFocusedElement();
        if (focused is TextBox or NumericUpDown) return;

        if (_window is { IsActive: false }) _window.Activate();
        if (!Root.Focus())
            _topLevel?.FocusManager?.Focus(Root);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        AttachViewModel();
        _hotkeysService = null;
        SubscribeModel();

        if (ViewModel is not null)
        {
            ViewModel.SetCanvas(CanvasControl);
            LayerPanelControl.LayerManager = ViewModel.LayerManager;

            ViewModel.AdjustCanvas(CanvasPanel.Bounds.Width, CanvasPanel.Bounds.Height, resetView: true);

            Dispatcher.UIThread.Post(FocusRoot);
            Dispatcher.UIThread.Post(InvalidateCanvas, DispatcherPriority.Background);
        }
    }

    private void SubscribeModel()
    {
        _modelSubscription?.Dispose();
        _modelSubscription = null;
        if (ViewModel is null) return;

        // One model resize raises one SizeChanged after both dimensions are applied.
        _modelSubscription = Observable.Switch(ViewModel.WhenAnyValue(x => x.Model)
            .Select(model => Observable.FromEvent(
                handler => model.SizeChanged += handler,
                handler => model.SizeChanged -= handler)))
            .Subscribe(_ =>
            {
                if (CanvasPanel.Bounds is not { Width: > 0, Height: > 0 }) return;
                ViewModel.AdjustCanvas(CanvasPanel.Bounds.Width, CanvasPanel.Bounds.Height, resetView: true);
            });
    }

    private void QueueZoom(double factor, double steps, Point? pos)
    {
        _pendingZoomLog += Math.Log(factor) * steps;
        _zoomPos = pos;
        if (!_zoomTimer.IsEnabled) _zoomTimer.Start();
    }

    private void OnZoomTick(object? sender, EventArgs e)
    {
        if (ViewModel is null) 
        { 
            _zoomTimer.Stop(); 
            _pendingZoomLog = 0; 
            return; 
        }

        var step = Math.Abs(_pendingZoomLog) < 0.01 ? _pendingZoomLog : _pendingZoomLog * 0.5;
        ViewModel.ZoomBy((float)Math.Exp(step), true, _zoomPos);
        _pendingZoomLog -= step;

        if (Math.Abs(_pendingZoomLog) < 1e-4)
        {
            _pendingZoomLog = 0;
            _zoomTimer.Stop();
        }
    }

    private void CanvasPanel_OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (ViewModel == null || e.NewSize.Width <= 0 || e.NewSize.Height <= 0) return;
        ViewModel.AdjustCanvas(e.NewSize.Width, e.NewSize.Height);

        Dispatcher.UIThread.Post(FocusRoot, DispatcherPriority.Input);
    }

    private void CanvasPanel_OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (ViewModel == null || e.GetCurrentPoint(CanvasPanel).Properties.IsRightButtonPressed) return;
        QueueZoom(1.1, e.Delta.Y, e.GetPosition(CanvasPanel));
    }

    private void CanvasPanel_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel == null || !ViewModel.Tools.IsHandEnabled) return;

        if (e.GetCurrentPoint(CanvasPanel).Properties.IsRightButtonPressed && !ViewModel.IsPositionSet)
            ViewModel.StartDragging(e.GetPosition(CanvasPanel));

        if (e.GetCurrentPoint(CanvasPanel).Properties.IsLeftButtonPressed)
        {
            _zoomOrigin = e.GetPosition(CanvasPanel);
            _mousePressX = e.GetPosition(this).X;
        }
    }

    private void CanvasPanel_OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (ViewModel == null || !ViewModel.Tools.IsHandEnabled) return;

        if (e.GetCurrentPoint(CanvasPanel).Properties.IsRightButtonPressed && ViewModel.IsPositionSet)
            ViewModel.UpdateDragging(e.GetPosition(CanvasPanel));   

        if (e.GetCurrentPoint(CanvasPanel).Properties.IsLeftButtonPressed && _mousePressX > 0)
        {
            var dx = e.GetPosition(this).X - _mousePressX;

            if (Math.Abs(dx) >= 5)
            {
                QueueZoom(1.05, Math.Sign(dx), _zoomOrigin);
                _mousePressX = e.GetPosition(this).X;
            }
        }
    }

    private void CanvasPanel_OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (ViewModel == null) return;
        ViewModel.IsPositionSet = false;
        _zoomOrigin = null;
        _mousePressX = -1;
    }

    private void OnMainLayoutLayoutUpdated(object? sender, EventArgs e) => _layoutManager.UpdateRectPositions();

    private void Root_PointerMoved(object? sender, PointerEventArgs e)
    {
        var buttons = LayerPanelControl.GetVisualDescendants().OfType<Button>()
            .Concat(ToolbarPanel.StackPanel.Children.OfType<Button>())
            .Concat(PaletteColorViewControl.GetVisualDescendants().OfType<Button>());

        _tooltipManager.OnPointerMoved(e, buttons);
    } 

    private async void Panel_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || ViewModel == null || ViewModel.IsTransforming) return;
        _dragController.OnPointerPressed(this, e);
    }

    private void Panel_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not Control draggedPanel
            || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || ViewModel == null
            || ViewModel.IsTransforming) return;

        _dragController.OnPointerMoved(draggedPanel, this, e);
    }

    private void Panel_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _dragController.OnPointerReleased(sender as Control, e);
        _tooltipManager.Hide();
    }
}