using Avalonia.Controls;
using Pixeller.AppServices;
using Pixeller.AppServices.Bitmap;
using Pixeller.AppServices.ImageProcessing;
using Pixeller.Models.Canvas;
using Pixeller.TileRasterEngine;
using System;
using System.Collections.Generic;

namespace Pixeller.ViewModels;

public enum PreviewTrigger { Size, Palette, Other }

public class ImagePropertiesVM : ViewBase
{
    public ImagePropertiesUCVM ImageProps { get; }

    public ReactiveCommand<RxVoid, RxVoid> ResetCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> CancelCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> SaveCommand { get; }

    private Dictionary<uint, int>? _histogram;
    private readonly byte[] _srcData;
    private readonly int _srcW;
    private readonly int _srcH;

    public ImagePropertiesVM(Window dialog, PixelModel model, EditorVM editorVM, bool isExport = false)
    {
        _srcData = model.Data;
        _srcW = model.Width;
        _srcH = model.Height;

        ImageProps = new ImagePropertiesUCVM(model);

        ImageProps.WhenAnyValue(x => x.Width, x => x.Height).Subscribe(_ => UpdatePreview(model, PreviewTrigger.Size));
        ImageProps.WhenAnyValue(x => x.ColorModeName, x => x.BitDepthName).Subscribe(_ => UpdatePreview(model, PreviewTrigger.Other));
        ImageProps.WhenAnyValue(x => x.Model.Palette).Subscribe(_ => UpdatePreview(model, PreviewTrigger.Palette));

        ResetCommand = ReactiveCommand.Create(() => {
            ImageProps.LoadFrom(model);
            ImageProps.RenderBitmap?.Dispose();
            ImageProps.RenderBitmap = BitmapService.CreateBitmap(_srcData, _srcW, _srcH);
            ImageProps.PushRenderData();
        });

        CancelCommand = ReactiveCommand.Create(() =>
        {
            ImageProps.LoadFrom(model);
            dialog.Close();
        });

        SaveCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            if (!isExport)
            {
                ImageProps.SaveTo(editorVM, model);

                var mode = editorVM.Model.ColorMode;
                var layers = editorVM.LayerManager;

                if (mode == ColorMode.Indexed && editorVM.Model.Palette is not null)
                    layers.ToIndexed(editorVM.Model.Palette, editorVM.Model.Width);
                else if (mode == ColorMode.L)
                    layers.ToGrayscale();
                else if (mode == ColorMode.LA)
                    layers.ToGrayscaleAlpha();
                else if (mode is ColorMode.RGB or ColorMode.BGR)
                    layers.ToRgb();
                else if (mode == ColorMode.RG)
                    layers.ToRedGreen();
                else if (mode == ColorMode.A)
                    layers.ToAlpha();
            }
            else
            {
                var data = ImageProps.Width == _srcW && ImageProps.Height == _srcH
                    ? _srcData
                    : ResizeData(_srcData, _srcW, _srcH);

                var finalModel = ImageProps.GetFinalPixelModel(
                    data, model.Name, model.Extension, model.Palette, model.DicomDataset);

                var file = await ImageExportService.PickExportFileAsync(dialog, finalModel);
                if (file is null) return;

                await RunExportAsync(ImageExportService.ExportImageAsync(file, finalModel));
            }

            dialog.Close();
        });
    }

    private byte[] ResizeData(byte[] data, int srcW, int srcH)
        => PixelBuffer.Resize(data, srcW, srcH, ImageProps.Width, ImageProps.Height);

    private byte[] ConvertData(PixelModel model, PreviewTrigger trigger)
    {
        if (ImageProps.ColorMode == model.ColorMode)
            return _srcData;

        byte[] result;

        if (ImageProps.ColorMode == ColorMode.Indexed)
        {
            if (trigger == PreviewTrigger.Palette)
                ImageProps.isPaletteSetByUser = true;

            var srcPalette = ImageProps.isPaletteSetByUser ? ImageProps.Model.Palette : null;

            var (quantized, palette) = 
                BitmapService.GetQuantized(_srcData, _srcW, ImageProps.BitDepth, srcPalette, ref _histogram);

            if (palette != srcPalette)
                ImageProps.isPaletteSetByUser = false;

            result = quantized;
            model.Palette = palette;
            model.BitDepth = ImageProps.BitDepth;
        }
        else
        {
            result = ImageProps.ColorMode switch
            {
                ColorMode.L => ImageConverterService.ToGrayscale(ImageConverterService.ToRgb(_srcData)),
                ColorMode.LA => ImageConverterService.ToGrayscale(_srcData),
                ColorMode.RGB or ColorMode.BGR => ImageConverterService.ToRgb(_srcData),
                ColorMode.RG => ImageConverterService.ToRedGreen(_srcData),
                ColorMode.A => ImageConverterService.ToAlpha(_srcData),
                _ => _srcData
            };
        }

        ImageProps.Model.BitDepth = ImageProps.BitDepth;

        return result;
    }

    private void UpdatePreview(PixelModel model, PreviewTrigger trigger)
    {
        byte[]? previewData;

        if (trigger != PreviewTrigger.Size)
        {
            previewData = ConvertData(model, trigger);

            if (ImageProps.Width != _srcW || ImageProps.Height != _srcH)
                previewData = ResizeData(previewData, _srcW, _srcH);
        }
        else
            previewData = ResizeData(_srcData, _srcW, _srcH);
        
        ImageProps.RenderBitmap?.Dispose();
        ImageProps.RenderBitmap = BitmapService.CreateBitmap(previewData, ImageProps.Width, ImageProps.Height);

        ImageProps.PushRenderData();
    }
}