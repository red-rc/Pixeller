using Avalonia.Media;
using Pixeller.AppServices.Bitmap.Quantization;
using Pixeller.Models.Canvas;
using System;
using System.Collections.Generic;

namespace Pixeller.AppServices.Canvas;

public sealed class ReplacePaletteOperation : IReversibleOperation
{
    private readonly PixelModel _model;
    private readonly LayerManager _layerManager;
    private readonly Palette _palette;
    private readonly CanvasEditSnapshot _snapshot;
    private readonly List<Color> _beforeColors;
    private readonly List<Color> _afterColors;
    private readonly Dictionary<uint, uint> _pixelMap = [];
    private bool _applied;
    private bool _disposed;

    public ReplacePaletteOperation(
        PixelModel model,
        LayerManager layerManager,
        Palette palette,
        IReadOnlyList<Color> newColors)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(layerManager);
        ArgumentNullException.ThrowIfNull(palette);
        ArgumentNullException.ThrowIfNull(newColors);
        if (newColors.Count == 0)
            throw new ArgumentException("New palette must contain at least one color.", nameof(newColors));

        _model = model;
        _layerManager = layerManager;
        _palette = palette;
        _afterColors = [.. newColors];
        _snapshot = CanvasEditSnapshot.Capture(model, layerManager);
        _beforeColors = [.. palette.Colors];

        var pairCount = Math.Min(_beforeColors.Count, _afterColors.Count);
        for (var index = 0; index < pairCount; index++)
        {
            var srcColor = _beforeColors[index];
            var dstColor = _afterColors[index];
            var srcPacked = QuantizationService.Pack(srcColor.R, srcColor.G, srcColor.B, srcColor.A);
            var dstPacked = QuantizationService.Pack(dstColor.R, dstColor.G, dstColor.B, dstColor.A);
            if (srcPacked == dstPacked) continue;
            _pixelMap.TryAdd(srcPacked, dstPacked);
        }
    }

    public void Apply()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_applied) return;

        _palette.ReplaceColors(_afterColors);
        _layerManager.ReplaceColors(_pixelMap);
        _applied = true;
    }

    public void Revert()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_applied) return;

        _snapshot.ApplyTo(_model, _layerManager);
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
