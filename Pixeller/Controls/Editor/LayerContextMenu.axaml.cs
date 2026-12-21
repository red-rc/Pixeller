using Avalonia.Controls;
using Avalonia.Interactivity;
using Pixeller.AppServices;
using Pixeller.AppServices.Shell;
using Pixeller.Models.Canvas;
using Pixeller.Models.LayerPanel;
using Pixeller.TileRasterEngine.Tiles;
using Pixeller.ViewModels;
using System;

namespace Pixeller.Controls.Editor;

public partial class LayerContextMenu : UserControl
{
    private readonly ILayerPanelContext _ctx = null!;
    private readonly Action _closeFlyout = null!;

    public LayerContextMenu(ILayerPanelContext ctx, Action closeFlyout)
    {
        InitializeComponent();

        _ctx = ctx;
        _closeFlyout = closeFlyout;

        var hasMultipleLayers = ctx.GetLayers() is { Count: > 1 };
        MergeItem.IsEnabled = hasMultipleLayers;
    }

    public LayerContextMenu() => InitializeComponent();

    private void RenameClick(object? sender, RoutedEventArgs e)
    {
        _ctx.RenameClick(sender, e);
        _closeFlyout();
    }

    private void DuplicateClick(object? sender, RoutedEventArgs e)
    {
        _ctx.DuplicateClick(sender, e);
        _closeFlyout();
    }

    private void GroupClick(object? sender, RoutedEventArgs e)
    {

    }

    private void MergeClick(object? sender, RoutedEventArgs e)
    {
        var canvasCtx = _ctx.GetCanvasContext();
        var activeLayer = _ctx.GetActiveLayer();
        var selLayers = _ctx.GetSelLayers();

        if (canvasCtx is not null && activeLayer is not null && selLayers is { Count: > 1 } && selLayers.Contains(activeLayer))
        {
            using var merged = LayerPixels.Composite(selLayers, activeLayer.Width, activeLayer.Height);
            activeLayer.Pixels.ReplaceWith(merged);
            activeLayer.Opacity = 1f;
            activeLayer.NotifyPixelsChanged();
            activeLayer.RequestThumbnailUpdate();
            canvasCtx.InvalidatePixels();

            foreach (var item in selLayers)
                if (item != activeLayer)
                    _ctx.GetLayers()?.Remove(item);
        }

        _closeFlyout();
    }

    private void TransformClick(object? sender, RoutedEventArgs e)
    {

    }

    private async void ExportClick(object? sender, RoutedEventArgs e)
    {
        var layer = _ctx.GetActiveLayer();
        if (layer is null || Services.Navigation.GetViewModel() is not EditorVM editorVM) return;

        await ActionService.ShowExportWindow(new PixelModel
        { 
            Name = layer.Name,
            Width = layer.Width,
            Height = layer.Height,
            ColorMode = ColorMode.RGBA,
            BitDepth = BitDepth.Bit8,
            Data = layer.Pixels.ToPixels()
        }, editorVM);

        _closeFlyout();
    }

    private void FiltersClick(object? sender, RoutedEventArgs e)
    {

    }

    private void DeleteClick(object? sender, RoutedEventArgs e)
    {
        _ctx.DeleteClick(sender, e);
        _closeFlyout();
    }
}