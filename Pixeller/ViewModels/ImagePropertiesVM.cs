using Avalonia.Controls;
using Pixeller.AppServices;
using Pixeller.AppServices.Bitmap;
using Pixeller.AppServices.ImageProcessing;
using Pixeller.Helpers;
using Pixeller.Models.Canvas;
using Pixeller.TileRasterEngine;
using ReactiveUI.SourceGenerators;
using System;
using System.Collections.Generic;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading.Tasks;

namespace Pixeller.ViewModels;

public partial class ImagePropertiesVM : ViewBase
{
    private readonly record struct SourceSnapshot(byte[] Data, int SrcW, int SrcH, BitDepth BitDepth, Palette? Palette);
    private readonly record struct IndexedCache(byte[] Data, Palette? SrcPalette, Palette Palette, bool Dither, BitDepth BitDepth);

    public ImagePropertiesUCVM ImageProps { get; }

    private readonly ObservableAsPropertyHelper<bool> _isBusy;
    public bool IsBusy => _isBusy.Value;
    [Reactive] public partial bool IsConverting { get; set; }

    public ReactiveCommand<RxVoid, RxVoid> ResetCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> CancelCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> SaveCommand { get; }

    private readonly Window _dialog;
    private Dictionary<uint, int>? _histogram;
    private bool _disposed;
    private readonly CompositeDisposable _subscriptions = [];

    private readonly SourceSnapshot _src;
    private IndexedCache? _indexedCache;

    public ImagePropertiesVM(Window dialog, PixelModel model, EditorVM editorVM, bool isExport = false)
    {
        _dialog = dialog;
        _src = new SourceSnapshot(model.Data, model.Width, model.Height, model.BitDepth, model.Palette);

        ImageProps = new ImagePropertiesUCVM(model);

        this.WhenAnyValue(x => x.IsExporting, x => x.IsConverting, static (exporting, converting) => exporting || converting)
            .ToProperty(this, x => x.IsBusy, out _isBusy);

        _subscriptions.Add(ImageProps.WhenAnyValue(x => x.Width, x => x.Height).Subscribe(_ => UpdatePreview(model, true)));
        _subscriptions.Add(ImageProps.WhenAnyValue(x => x.ColorModeName, x => x.BitDepthName).Skip(1).Subscribe(_ => UpdatePreview(model)));
        _subscriptions.Add(ImageProps.WhenAnyValue(x => x.Model.Palette).Skip(1).Subscribe(_ => UpdatePreview(model)));

        ResetCommand = ReactiveCommand.Create(() => 
        {
            if (IsConverting) return;

            IsConverting = true;
            try
            {
                model.BitDepth = _src.BitDepth;
                model.Palette = _src.Palette;
                _indexedCache = null;
                ImageProps.LoadFrom(model);
            }
            finally
            {
                IsConverting = false;
            }

            ApplyPreview(_src.Data, _src.SrcW, _src.SrcH);
        });

        CancelCommand = ReactiveCommand.Create(() =>
        {
            ImageProps.LoadFrom(model);
            dialog.Close();
        });

        SaveCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            if (IsConverting) return;

            if (!isExport)
            {
                // Undo history is not wired yet, so dispose the operation after applying it.
                using var op = editorVM.ApplyImageModeChange(ImageProps, model);
            }
            else
            {
                var data = ImageProps.Width == _src.SrcW && ImageProps.Height == _src.SrcH
                    ? _src.Data
                    : PixelBuffer.Resize(_src.Data, _src.SrcW, _src.SrcH, ImageProps.Width, ImageProps.Height);

                var finalModel = ImageProps.GetFinalPixelModel(
                    data, model.Name, model.Extension, model.Palette, model.DicomDataset);

                var file = await ImageExportService.PickExportFileAsync(dialog, finalModel);
                if (file is null) return;

                await RunExportAsync(ImageExportService.ExportImageAsync(file, finalModel));
            }

            dialog.Close();
        });

        dialog.Closed += OnDialogClosed;
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        _disposed = true;
        _subscriptions.Dispose();

        IsConverting = false;
        IsWaitCursor = false;
        IsExporting = false;
        _isBusy.Dispose();

        _dialog.Closed -= OnDialogClosed;
    }

    private void UpdatePreview(PixelModel model, bool sizeTrigger = false)
    {
        if (_disposed || IsConverting) return;

        IsConverting = true;
        _ = UpdatePreviewAsync(model, sizeTrigger);
    }

    private async Task UpdatePreviewAsync(PixelModel model, bool sizeTrigger)
    {
        var srcData = _src.Data;
        var srcW = _src.SrcW;
        var srcH = _src.SrcH;
        var srcBitDepth = _src.BitDepth;
        var srcPalette = _src.Palette;
        var modelPalette = model.Palette;
        var modelColorMode = model.ColorMode;
        var colorMode = ImageProps.ColorMode;
        var bitDepth = ImageProps.BitDepth;
        var width = ImageProps.Width;
        var height = ImageProps.Height;
        var histogram = _histogram;
        var indexedCache = _indexedCache;

        try
        {
            await WaitCursorHelper.RunWithWaitCursorAsync(async () =>
            {
                if (sizeTrigger)
                {
                    var resized = await Task.Run(() => PixelBuffer.Resize(srcData, srcW, srcH, width, height));
                    if (_disposed) return;

                    ApplyPreview(resized, width, height);
                    return;
                }

                if (colorMode == modelColorMode &&
                    (colorMode != ColorMode.Indexed || bitDepth == srcBitDepth && ReferenceEquals(modelPalette, srcPalette)))
                {
                    if (width == srcW && height == srcH)
                    {
                        ApplyPreview(srcData, width, height);
                        return;
                    }

                    var resized = await Task.Run(() => PixelBuffer.Resize(srcData, srcW, srcH, width, height));
                    if (_disposed) return;

                    ApplyPreview(resized, width, height);
                    return;
                }

                byte[] result;

                if (colorMode == ColorMode.Indexed)
                {
                    var userPalette = modelPalette is { IsSetByUser: true } p ? p : null;

                    var cache = indexedCache;
                    byte[] newData;
                    Palette palette;

                    if (cache is { } c && (userPalette is null ||
                        userPalette.Colors.Count <= PaletteService.GetPaletteMaxColorCount(bitDepth)
                        && ReferenceEquals(c.Palette, userPalette))
                        && ReferenceEquals(c.SrcPalette, userPalette)
                        && c.Dither == (userPalette?.Dither ?? true)
                        && (userPalette is not null || c.BitDepth == bitDepth))
                    {
                        newData = c.Data;
                        palette = c.Palette;
                    }
                    else
                    {
                        var (quantizedData, quantizedPalette) = await Task.Run(
                            () => BitmapService.GetQuantized(srcData, srcW, bitDepth, userPalette, ref histogram));

                        newData = quantizedData;
                        palette = quantizedPalette;
                        indexedCache = new IndexedCache(newData, userPalette, palette, palette.Dither, bitDepth);
                    }

                    if (_disposed) return;

                    result = newData;
                    _histogram = histogram;
                    _indexedCache = indexedCache;
                    model.Palette = palette;
                    model.BitDepth = bitDepth;
                }
                else
                {
                    result = await Task.Run(() => colorMode switch
                    {
                        ColorMode.L => ImageConverterService.ToGrayscale(ImageConverterService.ToRgb(srcData)),
                        ColorMode.LA => ImageConverterService.ToGrayscale(srcData),
                        ColorMode.RGB or ColorMode.BGR => ImageConverterService.ToRgb(srcData),
                        ColorMode.RG => ImageConverterService.ToRedGreen(srcData),
                        ColorMode.A => ImageConverterService.ToAlpha(srcData),
                        _ => srcData
                    });
                }

                if (_disposed) return;

                ImageProps.Model.BitDepth = bitDepth;

                if (width != srcW || height != srcH)
                    result = await Task.Run(() => PixelBuffer.Resize(result, srcW, srcH, width, height));

                if (_disposed) return;

                ApplyPreview(result, width, height);
            }, v =>
            {
                if (!_disposed) IsWaitCursor = v;
            }, 300);
        }
        finally
        {
            IsConverting = false;
        }
    }

    private void ApplyPreview(byte[] data, int width, int height)
    {
        ImageProps.RenderBitmap?.Dispose();
        ImageProps.RenderBitmap = BitmapService.CreateBitmap(data, width, height);
        ImageProps.PushRenderData();
    }
}
