using Avalonia;
using Avalonia.Media;
using Pixeller.AppServices;
using Pixeller.AppServices.Canvas;
using Pixeller.AppServices.Tools;
using Pixeller.Helpers;
using Pixeller.Models.Canvas;
using Pixeller.UI;
using ReactiveUI.SourceGenerators;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;

namespace Pixeller.ViewModels;

public partial class EditorVM : ViewBase, IDisposable
{
    [Reactive] public partial double DragBgOpacity { get; set; } = 0;
    [Reactive] public partial bool IsDragImageVisible { get; set; } = false;
    [Reactive] public partial bool IsConfirmPanelVisible { get; set; } = false;
    [Reactive] public partial Canvas? Canvas { get; set; }
    [Reactive] public partial PixelModel Model { get; set; }

    public PixelModel GetPreparedModel()
    {
        return new PixelModel
        {
            Name = Model.Name,
            Extension = Model.Extension,
            Width = Model.Width,
            Height = Model.Height,
            ColorMode = Model.ColorMode,
            BitDepth = Model.BitDepth,
            ColorSpace = Model.ColorSpace,
            SrcColorSpace = Model.SrcColorSpace,
            AlphaFormat = Model.AlphaFormat,
            DpiX = Model.DpiX,
            DpiY = Model.DpiY,
            Palette = Model.Palette,
            Data = LayerManager.GetCompositePixelData(Model.Width, Model.Height),
            DicomDataset = Model.DicomDataset,
            IccProfile = Model.IccProfile,
            Compression = Model.Compression,
            Quality = Model.Quality
        };
    }

    private LayerManager _layerManager = new();
    public LayerManager LayerManager
    {
        get => _layerManager;
        private set => this.RaiseAndSetIfChanged(ref _layerManager, value);
    }

    private Palette? _subscribedPalette;
    private IDisposable? _paletteSubscription;
    private IDisposable? _hoverPixelSubscription;
    private bool _disposed;

    public ReactiveCommand<RxVoid, RxVoid> ClearUnusedColorsCommand { get; }

    public event Action<List<LayerModel>, EditorVM>? LayersPasted;
    public void NotifyLayersPasted(List<LayerModel> layers) => LayersPasted?.Invoke(layers, this);

    private double _lastPanelWidth = -1;
    private double _lastPanelHeight = -1;
    private bool _viewAdjusted;

    private Point _startMousePosition;
    private Vector2 _startOffset;
    public bool IsPositionSet;
    
    [Reactive] public partial Vector2 Offset { get; set; }

    private const int ScaleStep = 8;

    public double Scale
    {
        get;
        set
        {
            this.RaiseAndSetIfChanged(ref field, Math.Clamp(value, MinScale, MaxScale));
            UpdateScaleText();
            this.RaisePropertyChanged(nameof(ScaleText));
        }
    }

    public double MinScale { get; private set; }
    [Reactive] public partial int MaxScale { get; set; }
    public double BaseScale { get; private set; }

    public ToolSelection Tools { get; private set; } = new();
    [Reactive] public partial Color PickedColor { get; set; } = Colors.Red;

    [Reactive] public partial string? CoordinatesText { get; set; }
    [Reactive] public partial string? ScaleText { get; set; }

    private readonly ObservableAsPropertyHelper<bool> _isTransforming;
    public bool IsTransforming => _isTransforming.Value;

    public void SetCanvas(Canvas canvas)
    {
        if (_disposed) return;

        if (ReferenceEquals(Canvas, canvas) &&
            ReferenceEquals(canvas.LayerManager, LayerManager) &&
            _hoverPixelSubscription is not null)
        {
            canvas.AttachLayerManager(LayerManager);
            return;
        }

        Canvas = canvas;
        canvas.AttachLayerManager(LayerManager);

        _hoverPixelSubscription?.Dispose();
        _hoverPixelSubscription = Canvas.WhenAnyValueUnsafe(x => x.HoverPixel).Subscribe(coord =>
        {
            CoordinatesText = coord is null
                ? "X: - Y: -"
                : $"X: {coord.Value.X} Y: {coord.Value.Y}";

            this.RaisePropertyChanged(nameof(CoordinatesText));
        });
    }

    public static async Task<EditorVM> CreateAsync(PixelModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var width = model.Width;
        var height = model.Height;
        var name = model.Name;

        if (string.IsNullOrEmpty(name))
            name = $"{LocalizationService.Get("Layer")} 1";

        var data = model.Data;
        var fillColor = model.UniformFill;

        var layer = await Task.Run(() => fillColor is { } fill
            ? new LayerModel(width, height, fill, name)
            : data is not null
            ? new LayerModel(width, height, data, name)
            : new LayerModel(width, height, SKColors.Transparent, name));

        var layerManager = new LayerManager();
        layerManager.AddFirstLayer(layer);

        await MipPrewarmHelper.PrewarmAsync(layer.Pixels);
        return new EditorVM(model, layerManager);
    }

    public EditorVM(PixelModel model, LayerManager? layerManager = null)
    {
        Model = model;
        model.Data = [];
        model.UniformFill = null;
        if (layerManager is not null) _layerManager = layerManager;

        this.WhenAnyValueUnsafe(vm => vm.IsConfirmPanelVisible).ToProperty(this, vm => vm.IsTransforming, out _isTransforming);

        _paletteSubscription = this.WhenAnyValueUnsafe(vm => vm.Model.Palette).Subscribe(AttachPalette);
        ClearUnusedColorsCommand = ReactiveCommand.Create(ClearUnusedColors);
    }

    private void ClearUnusedColors() => LayerManager.ClearUnusedColors(Model.Palette);

    public IReversibleOperation ApplyPaletteReplace(IReadOnlyList<Color> newColors)
    {
        if (Model.Palette is not { } palette)
            throw new InvalidOperationException("Image palette is null.");

        var operation = new ReplacePaletteOperation(Model, LayerManager, palette, newColors);
        operation.Apply();
        return operation;
    }

    public IReversibleOperation ApplyImageModeChange(ImagePropertiesUCVM imageProps, PixelModel preparedModel)
    {
        var operation = new ImageModeChangeOperation(this, imageProps, preparedModel);
        operation.Apply();
        return operation;
    }

    private void AttachPalette(Palette? palette)
    {
        if (_disposed || ReferenceEquals(_subscribedPalette, palette)) return;

        _subscribedPalette?.ColorChanged -= OnPaletteColorChanged;
        _subscribedPalette = palette;
        _subscribedPalette?.ColorChanged += OnPaletteColorChanged;
    }

    private void OnPaletteColorChanged(object? sender, PaletteColorChangedEventArgs e)
        => LayerManager.ReplaceColor(e.OldColor, e.NewColor);

    public void StartDragging(Point startMousePos)
    {
        _viewAdjusted = true;
        _startMousePosition = startMousePos;
        _startOffset = Offset;
        IsPositionSet = true;
    }

    public void UpdateDragging(Point currentMousePos)
    {
        var dx = (float)(currentMousePos.X - _startMousePosition.X);
        var dy = (float)(currentMousePos.Y - _startMousePosition.Y);
        Offset = new Vector2(_startOffset.X + dx, _startOffset.Y + dy);
    }

    public void ZoomBy(float factor, bool applyCursorOffset = false, Point? mousePos = null, double scrollDelta = 0)
    {
        _viewAdjusted = true;
        var oldEffective = Scale;

        if (scrollDelta != 0)
            Scale *= Math.Pow(factor, scrollDelta);
        else
            Scale *= factor;

        var newEffective = Scale;

        if (_lastPanelWidth <= 0 || _lastPanelHeight <= 0) return;

        var scaleRatio = (float)(newEffective / oldEffective);

        if (applyCursorOffset && mousePos is Point mouse)
        {
            var center = new Point(_lastPanelWidth / 2, _lastPanelHeight / 2);
            var screenVec = new Vector2(
                (float)mouse.X - (float)center.X - Offset.X,
                (float)mouse.Y - (float)center.Y - Offset.Y);

            Offset += screenVec * (1 - scaleRatio);
        }
        else
            Offset *= scaleRatio;
    }

    public void AdjustCanvas(double width, double height, bool resetView = false)
    {
        if (resetView) _viewAdjusted = false;

        var modelWidth = Model?.Width ?? 0;
        var modelHeight = Model?.Height ?? 0;
        if (width <= 0 || height <= 0 || modelWidth <= 0 || modelHeight <= 0) return;

        var borderSize = modelWidth > modelHeight ? width : height;
        var minRatio = Math.Min(width / modelWidth, height / modelHeight);

        MinScale = minRatio * 0.5;
        MaxScale = (int)(Math.Ceiling(borderSize / 8 / ScaleStep) * ScaleStep);
        BaseScale = Math.Max(MinScale, minRatio * 0.8);

        if (!_viewAdjusted)
        {
            Scale = BaseScale;
            Offset = Vector2.Zero;
        }

        _lastPanelWidth = width;
        _lastPanelHeight = height;
    }

    private void UpdateScaleText()
    {
        if (MinScale <= 0 || MaxScale <= MinScale)
        {
            ScaleText = "0%";
            return;
        }

        var logMin = Math.Log(MinScale);
        var logMax = Math.Log(MaxScale);
        var logCur = Math.Log(Math.Clamp(Scale, MinScale, MaxScale));

        var progress = (logCur - logMin) / (logMax - logMin);
        ScaleText = $"{progress * 100:0}%";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _hoverPixelSubscription?.Dispose();
        _hoverPixelSubscription = null;

        _paletteSubscription?.Dispose();
        _paletteSubscription = null;
        _subscribedPalette?.ColorChanged -= OnPaletteColorChanged;
        _subscribedPalette = null;

        ClearUnusedColorsCommand.Dispose();
        _isTransforming.Dispose();
        LayersPasted = null;

        LayerManager.Dispose();

        GC.SuppressFinalize(this);
    }
}