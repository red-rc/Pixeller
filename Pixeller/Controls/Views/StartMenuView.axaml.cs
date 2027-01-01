using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Pixeller.AppServices;
using Pixeller.AppServices.EditorUI;
using Pixeller.Helpers;
using Pixeller.TileRasterEngine;
using Pixeller.ViewModels;
using System.Linq;
using Pixeller.AppServices.Shell;

namespace Pixeller.Controls.Views;

public partial class StartMenuView : UserControl, IMipPrewarmHost
{
    private readonly ImageDropHandler _dropHandler;
    private TilePrewarmState? _prewarmState;

    public StartMenuView()
    {
        InitializeComponent();

        _dropHandler = new ImageDropHandler(
            o => (DataContext as StartMenuVM)?.DragBgOpacity = o,
            v => (DataContext as StartMenuVM)?.IsDragImageVisible = v);

        DragDrop.AddDragOverHandler(this, OnDragOver);
        DragDrop.AddDragLeaveHandler(this, OnDragLeave);
        DragDrop.AddDropHandler(this, OnDrop);
        AddHandler(KeyDownEvent, OnHotkeys, RoutingStrategies.Tunnel);

        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => Focus());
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
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        MipPrewarmHelper.Unregister(this);
        _prewarmState?.Abandon();
        _prewarmState = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnDragOver(object? sender, DragEventArgs e) => _dropHandler.HandleDragOver(e);
    private async void OnDragLeave(object? sender, RoutedEventArgs e) => await _dropHandler.HandleDragLeave();

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is not StartMenuVM vm) return;

        var files = ImageDropHandler.GetFiles(e);
        var file = files.OfType<IStorageFile>().FirstOrDefault();

        vm.DragBgOpacity = 0;
        vm.IsDragImageVisible = false;

        var editor = await vm.RunLoadAsync(() => ActionService.LoadEditorAsync(file, vm.ReportProgress));
        if (editor is null) return;

        Services.Navigation.NavigateTo(editor);
    }

    public async void OnHotkeys(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Control || e.Key != Key.V || DataContext is not StartMenuVM vm) return;

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;

        var layers = await ClipboardImageService.GetLayerManager(clipboard);
        if (layers is { } l)
        {
            Services.Navigation.NavigateTo(new EditorVM(l.Model, l.Layers));
            return;
        }

        var editor = await vm.RunLoadAsync(() => ActionService.LoadClipboardEditorAsync(clipboard, vm.ReportProgress), true);
        if (editor is null) return;

        Services.Navigation.NavigateTo(editor);
    }
}