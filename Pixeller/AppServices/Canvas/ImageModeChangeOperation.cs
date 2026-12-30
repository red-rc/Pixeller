using Pixeller.AppServices.ImageProcessing;
using Pixeller.Models.Canvas;
using Pixeller.ViewModels;
using System;

namespace Pixeller.AppServices.Canvas;

public sealed class ImageModeChangeOperation : IReversibleOperation
{
    private readonly EditorVM _editorVM;
    private readonly ImagePropertiesUCVM _imageProps;
    private readonly PixelModel _preparedModel;
    private readonly CanvasEditSnapshot _snapshot;
    private bool _applied;
    private bool _disposed;

    public ImageModeChangeOperation(
        EditorVM editorVM,
        ImagePropertiesUCVM imageProps,
        PixelModel preparedModel)
    {
        ArgumentNullException.ThrowIfNull(editorVM);
        ArgumentNullException.ThrowIfNull(imageProps);
        ArgumentNullException.ThrowIfNull(preparedModel);

        _editorVM = editorVM;
        _imageProps = imageProps;
        _preparedModel = preparedModel;
        _snapshot = CanvasEditSnapshot.Capture(editorVM.Model, editorVM.LayerManager);
    }

    public void Apply()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_applied) return;

        _imageProps.SaveTo(_editorVM, _preparedModel);
        _editorVM.Canvas?.InvalidatePixels();

        var mode = _editorVM.Model.ColorMode;
        var layers = _editorVM.LayerManager;

        if (mode == ColorMode.Indexed && _editorVM.Model.Palette is not null)
            layers.ToIndexed(_editorVM.Model.Palette, _editorVM.Model.Width);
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

        _applied = true;
    }

    public void Revert()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_applied) return;

        _snapshot.ApplyTo(_editorVM.Model, _editorVM.LayerManager);
        _editorVM.Canvas?.InvalidatePixels();
        _applied = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _snapshot.Dispose();
        GC.SuppressFinalize(this);
    }
}
