using Avalonia.Controls;
using Pixeller.AppServices;
using Pixeller.AppServices.Bitmap;
using Pixeller.AppServices.ImageProcessing;
using Pixeller.Models.Canvas;
using Pixeller.TileRasterEngine;
using System;
using System.Collections.Generic;

namespace Pixeller.ViewModels;

public enum PreviewTrigger { Size, Other }

public class ImagePropertiesVM : ViewBase
{
    public ImagePropertiesUCVM ImageProps { get; }

    public ReactiveCommand<RxVoid, RxVoid> ResetCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> CancelCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> SaveCommand { get; }

    private Dictionary<uint, int>? _histogram;
    private bool _isConverting;
    private readonly byte[] _srcData;
    private readonly int _srcW;
    private readonly int _srcH;
    private readonly BitDepth _srcBitDepth;
    private readonly Palette? _srcPalette;

    private (byte[] Data, Palette? SrcPalette, Palette Palette, bool Dither, BitDepth BitDepth)? _indexedCache;

    public ImagePropertiesVM(Window dialog, PixelModel model, EditorVM editorVM, bool isExport = false)
    {
        _srcData = model.Data;
        _srcW = model.Width;
        _srcH = model.Height;
        _srcBitDepth = model.BitDepth;
        _srcPalette = model.Palette;

        ImageProps = new ImagePropertiesUCVM(model);

        ImageProps.WhenAnyValue(x => x.Width, x => x.Height).Subscribe(_ => UpdatePreview(model, PreviewTrigger.Size));
        ImageProps.WhenAnyValue(x => x.ColorModeName, x => x.BitDepthName).Subscribe(_ => UpdatePreview(model, PreviewTrigger.Other));
        ImageProps.WhenAnyValue(x => x.Model.Palette).Subscribe(_ => UpdatePreview(model, PreviewTrigger.Other));

        ResetCommand = ReactiveCommand.Create(() => 
        {
            _isConverting = true;
            try
            {
                model.BitDepth = _srcBitDepth;
                model.Palette = _srcPalette;
                _indexedCache = null;
                ImageProps.LoadFrom(model);
            }
            finally
            {
                _isConverting = false;
            }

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
                editorVM.Canvas?.InvalidatePixels();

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

    private byte[] ConvertData(PixelModel model)
    {
        if (ImageProps.ColorMode == model.ColorMode && 
            (ImageProps.ColorMode != ColorMode.Indexed || ImageProps.BitDepth == _srcBitDepth && ReferenceEquals(model.Palette, _srcPalette)))
        {
            return _srcData;
        }

        byte[] result;

        if (ImageProps.ColorMode == ColorMode.Indexed)
        {
            var srcPalette = ImageProps.Model.Palette is { IsSetByUser: true } p ? p : null;

            var cache = _indexedCache;
            byte[] newData;
            Palette palette;

            if (cache is { } c && (srcPalette is null || 
                srcPalette.Colors.Count <= PaletteService.GetPaletteMaxColorCount(ImageProps.BitDepth)
                && ReferenceEquals(c.Palette, srcPalette))
                && ReferenceEquals(c.SrcPalette, srcPalette)
                && c.Dither == (srcPalette?.Dither ?? true)
                && (srcPalette is not null || c.BitDepth == ImageProps.BitDepth))
            {
                newData = c.Data;
                palette = c.Palette;
            }
            else
            {
                var (quantizedData, quantizedPalette) =
                    BitmapService.GetQuantized(_srcData, _srcW, ImageProps.BitDepth, srcPalette, ref _histogram);

                newData = quantizedData;
                palette = quantizedPalette;
                _indexedCache = (newData, srcPalette, palette, palette.Dither, ImageProps.BitDepth);
            }

            result = newData;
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
        if (_isConverting) return;

        byte[]? previewData;

        if (trigger != PreviewTrigger.Size)
        {
            _isConverting = true;
            try
            {
                previewData = ConvertData(model);
            }
            finally
            {
                _isConverting = false;
            }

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