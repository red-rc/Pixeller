using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using DynamicData;
using DynamicData.Binding;
using Pixeller.AppServices;
using Pixeller.AppServices.Bitmap;
using Pixeller.AppServices.Canvas;
using Pixeller.AppServices.Settings;
using Pixeller.AppServices.Tools;
using Pixeller.AppServices.Tools.Implementations;
using Pixeller.Helpers;
using Pixeller.Models.Canvas;
using Pixeller.Models.Tools;
using Pixeller.TileRasterEngine;
using Pixeller.TileRasterEngine.Tiles;
using Pixeller.ViewModels;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reactive.Disposables;
using System.Reactive.Linq;

namespace Pixeller.UI;

public class Canvas : Control, ICanvasContext
{
    private static ISettingsManager Settings => Services.Settings;

    public static readonly StyledProperty<PixelModel> ModelProperty =
        AvaloniaProperty.Register<Canvas, PixelModel>(nameof(Model));

    public PixelModel Model
    {
        get => GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    public static readonly StyledProperty<Vector2> OffsetProperty =
        AvaloniaProperty.Register<Canvas, Vector2>(nameof(Offset));

    public Vector2 Offset
    {
        get => GetValue(OffsetProperty);
        set => SetValue(OffsetProperty, value);
    }
    
    public static readonly StyledProperty<double> ScaleProperty =
        AvaloniaProperty.Register<Canvas, double>(nameof(Scale));

    public double Scale
    {
        get => GetValue(ScaleProperty);
        set => SetValue(ScaleProperty, value);
    }

    public static readonly StyledProperty<int> MaxScaleProperty =
        AvaloniaProperty.Register<Canvas, int>(nameof(MaxScale));

    public int MaxScale
    {
        get => GetValue(MaxScaleProperty);
        set => SetValue(MaxScaleProperty, value);
    }

    public static readonly StyledProperty<ToolType> SelectedToolProperty =
        AvaloniaProperty.Register<Canvas, ToolType>(nameof(SelectedTool));
    
    public ToolType SelectedTool
    {
        get => GetValue(SelectedToolProperty);
        set => SetValue(SelectedToolProperty, value);
    }

    private ITool _currentTool = new Empty();

    public static bool CanEdit => Services.Navigation.GetViewModel() is EditorVM editorVM && !editorVM.IsTransforming;

    public static readonly StyledProperty<PixelPoint?> HoverPixelProperty =
        AvaloniaProperty.Register<Canvas, PixelPoint?>(nameof(HoverPixel));

    public PixelPoint? HoverPixel
    {
        get => GetValue(HoverPixelProperty);
        set
        {
            if (HoverPixel == value) return;
            _hoverPixelColor = null;
            SetValue(HoverPixelProperty, value);
            InvalidateVisual();
        }
    }

    private Color? _hoverPixelColor;

    public static readonly StyledProperty<Color> PickedColorProperty =
        AvaloniaProperty.Register<Canvas, Color>(nameof(PickedColor));
    
    public Color PickedColor
    {
        get => GetValue(PickedColorProperty);
        set => SetValue(PickedColorProperty, value);
    }

    public Color DrawColor => Model is null
        ? PickedColor
        : ColorResolver.Resolve(PickedColor, Model.ColorMode, Model.Palette, Model.BitDepth);

    public LayerManager LayerManager { get; private set; } = null!;
    private CompositeDisposable? _layersSubscription;

    private double RenderScaling => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;

    public Canvas()
    {
        Settings.WhenAnyValue(x => x.InterpolationMode, x => x.InterpolateOnlyWhenScalingDown)
            .Subscribe(_ => UpdateInterpolationMode());

        Settings.WhenAnyValue(x => x.GridColor).Subscribe(_ => InvalidateVisual());
        Settings.WhenAnyValue(x => x.EnableGrid, x => x.GridMaxSize).Subscribe(_ => InvalidateVisual());

        var modelChanges = this.WhenAnyValue(x => x.Model).Where(m => m is not null);

        // One resize call for the final pair of dimensions.
        Observable.Switch(modelChanges.Select(m => Observable.FromEvent(
            handler => m.SizeChanged += handler,
            handler => m.SizeChanged -= handler)))
            .Subscribe(_ =>
            {
                if (LayerManager is null || Model is null) return;

                LayerManager.ResizeLayers(Model.Width, Model.Height);
                InvalidateVisual();
            });

        Observable.Switch(modelChanges.Select(m => m.WhenAnyValue(x => x.Palette)))
            .Subscribe(_ => InvalidateVisual());

        this.GetObservable(SelectedToolProperty).Subscribe(newTool => _currentTool = ToolManager.Get(newTool));
        this.GetObservable(OffsetProperty).Subscribe(_ => InvalidateVisual());
        this.GetObservable(ScaleProperty).Subscribe(_ => UpdateInterpolationMode());
    }

    private BitmapInterpolationMode CurrentInterpolationMode()
        => Settings.InterpolateOnlyWhenScalingDown
            ? (Scale < 1 ? Settings.InterpolationMode : BitmapInterpolationMode.None)
            : Settings.InterpolationMode;

    private void UpdateInterpolationMode()
    {
        var mode = CurrentInterpolationMode();

        if (RenderOptions.GetBitmapInterpolationMode(this) != mode)
            RenderOptions.SetBitmapInterpolationMode(this, mode);

        InvalidateVisual();
    }

    public void AttachLayerManager(LayerManager layerManager)
    {
        _layersSubscription?.Dispose();

        LayerManager = layerManager;
        _hoverPixelColor = null;

        var changeSet = LayerManager.Layers.ToObservableChangeSet();

        _layersSubscription = new CompositeDisposable(
            changeSet
                .OnItemRemoved(layer => layer.Dispose())
                .Subscribe(_ =>
                {
                    _hoverPixelColor = null;
                    InvalidateVisual();
                }),
            changeSet
                .MergeMany(layer => layer.WhenAnyValue(x => x.Pixels))
                .Subscribe(_ =>
                {
                    _hoverPixelColor = null;
                    InvalidateVisual();
                }),
            changeSet
                .MergeMany(layer => layer.WhenAnyValue(x => x.IsVisible, x => x.Opacity))
                .Subscribe(_ =>
                {
                    _hoverPixelColor = null;
                    InvalidateVisual();
                })
        );
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        if (LayerManager is null ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ||
            LayerManager.ActiveLayer is { IsVisible: false } or { IsLocked: true } || !CanEdit) return;

        HoverPixel = Model is null
            ? null
            : new PixelCanvasLayout(Bounds.Size, Model.Width, Model.Height, Scale, Offset, RenderScaling).PixelAt(e.GetPosition(this));

        _currentTool.OnPointerPressed(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        var point = e.GetCurrentPoint(this);
        var hover = Model is null
            ? null
            : new PixelCanvasLayout(Bounds.Size, Model.Width, Model.Height, Scale, Offset, RenderScaling).PixelAt(e.GetPosition(this));

        HoverPixel = Scale >= 1 || point.Properties.IsLeftButtonPressed ? hover : null;

        if (LayerManager is null || !point.Properties.IsLeftButtonPressed
            || LayerManager.ActiveLayer is { IsVisible: false } or { IsLocked: true } || !CanEdit) return;

        _currentTool.OnPointerMoved(this);
    }
    
    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        HoverPixel = null;
        _currentTool.OnPointerExited(this);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (LayerManager is not null)
            _currentTool.OnPointerReleased(this);

        InvalidateVisual();
    }

    private HashSet<TileCoord> _paintDirty = [];
    private readonly List<TileLayer> _renderLayers = [];

    public void InvalidatePixels()
    {
        _hoverPixelColor = null;
        InvalidateVisual();
    }

    public void NotifyPixelsPainted(IEnumerable<TileCoord> dirtyTiles)
    {
        foreach (var tile in dirtyTiles)
            _paintDirty.Add(tile);
    }

    private Color? GetHoverColor()
    {
        if (HoverPixel is not PixelPoint pixel)
            return null;

        _hoverPixelColor ??= CanvasHelper.GetHighlightColor(BitmapService.GetCompositePixelColor(LayerManager.Layers, pixel));
        return _hoverPixelColor;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        if (Model is null || LayerManager is null || Model.Width <= 0 || Model.Height <= 0) return;

        foreach (var layer in LayerManager.Layers)
        {
            if (!layer.Pixels.IsStroking)
                continue;

            var committed = layer.Pixels.FlushStroke();
            if (committed.Length > 0)
                NotifyPixelsPainted(committed);
        }

        _renderLayers.Clear();
        for (var i = LayerManager.Layers.Count - 1; i >= 0; i--)
        {
            var layer = LayerManager.Layers[i];
            if (layer.IsVisible && layer.Opacity > 0)
                _renderLayers.Add(new TileLayer(layer.Pixels.Grid, layer.Opacity, true));
        }

        HashSet<TileCoord>? paintDirty = null;
        if (_paintDirty.Count > 0)
        {
            paintDirty = _paintDirty;
            _paintDirty = [];
        }

        var viewport = new SKRect(0, 0, (float)Bounds.Width, (float)Bounds.Height);
        var layout = new PixelCanvasLayout(Bounds.Size, Model.Width, Model.Height, Scale, Offset, RenderScaling);

        var plan = TileScenePlan.Rent();
        plan.Build(
            _renderLayers,
            Model.Width,
            Model.Height,
            viewport,
            (float)layout.OriginX,
            (float)layout.OriginY,
            (float)layout.Scale);

        var hoverColor = Scale >= 1 ? GetHoverColor() : null;

        var operation = new TileCanvasDrawOperation(
            plan,
            Bounds.Size,
            Model.Width,
            Model.Height,
            Scale,
            Offset,
            RenderScaling,
            CurrentInterpolationMode(),
            HoverPixel,
            hoverColor,
            Settings.EnableGrid,
            ColorHelper.HexToColor(Settings.GridColor),
            Settings.GridMaxSize,
            paintDirty,
            ResourceManager.DeveloperMode);
        context.Custom(operation);
    }
}
