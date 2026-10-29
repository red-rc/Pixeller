using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Pixeller.AppServices;
using Pixeller.AppServices.Bitmap;
using Pixeller.AppServices.Settings;
using Pixeller.Helpers;
using Pixeller.Models.Canvas;
using System;
using System.Numerics;
using System.Reactive.Linq;

namespace Pixeller.UI;

public class Checkerboard : Control
{
    private static ISettingsManager Settings => Services.Settings;

    public static readonly StyledProperty<PixelModel> ModelProperty =
        AvaloniaProperty.Register<Checkerboard, PixelModel>(nameof(Model));

    public PixelModel Model 
    { 
        get => GetValue(ModelProperty); 
        set => SetValue(ModelProperty, value); 
    }

    public static readonly StyledProperty<int> DataWidthProperty =
        AvaloniaProperty.Register<Checkerboard, int>(nameof(DataWidth));

    public int DataWidth 
    { 
        get => GetValue(DataWidthProperty); 
        set => SetValue(DataWidthProperty, value); 
    }

    public static readonly StyledProperty<int> DataHeightProperty =
        AvaloniaProperty.Register<Checkerboard, int>(nameof(DataHeight));

    public int DataHeight 
    { 
        get => GetValue(DataHeightProperty); 
        set => SetValue(DataHeightProperty, value); 
    }

    public static readonly StyledProperty<double?> FixedTileSizeProperty =
        AvaloniaProperty.Register<Checkerboard, double?>(nameof(FixedTileSize));

    public double? FixedTileSize
    {
        get => GetValue(FixedTileSizeProperty);
        set => SetValue(FixedTileSizeProperty, value);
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

    private DrawingBrush? _checkerboardBrush;
    private readonly BoxShadows _shadow = Application.Current?.Resources["CardShadow"] as BoxShadows? ?? default;

    public Checkerboard()
    {
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);

        Settings.WhenAnyValue(x => x.ScaleCheckerboardWithCanvas, x => x.CheckerboardScale).Subscribe(_ => UpdateCheckerboardBrush());

        Observable.Switch(this.WhenAnyValue(x => x.Model)
            .Where(model => model is not null)
            .Select(model => model.WhenAnyValue(m => m.Width, m => m.Height, m => m.Data)))
            .Subscribe(_ => InvalidateVisual());

        // The offset only moves the already-tiled pattern, so it must never
        // touch the brush: assigning a new transform to a shared DrawingBrush
        // on every frame invalidates the visual in a loop.
        this.GetObservable(OffsetProperty).Subscribe(_ => InvalidateVisual());
        this.GetObservable(ScaleProperty).Subscribe(_ => UpdateCheckerboardBrush());
        this.GetObservable(DataWidthProperty).Subscribe(_ => InvalidateVisual());
        this.GetObservable(DataHeightProperty).Subscribe(_ => InvalidateVisual());
    }

    private void UpdateCheckerboardBrush()
    {
        _checkerboardBrush ??= CreateBaseBrush();

        var tileSize = Settings.ScaleCheckerboardWithCanvas
            ? Scale * (int)Settings.CheckerboardScale * 2
            : MaxScale / 4;

        SetTileSize(tileSize);
        InvalidateVisual();
    }

    private void SetTileSize(double tileSize)
    {
        _checkerboardBrush ??= CreateBaseBrush();

        var destination = new RelativeRect(0, 0, tileSize, tileSize, RelativeUnit.Absolute);
        if (!_checkerboardBrush.DestinationRect.Equals(destination))
            _checkerboardBrush.DestinationRect = destination;
    }

    private static DrawingBrush CreateBaseBrush()
    {
        var imageDrawing = new ImageDrawing
        {
            ImageSource = BitmapService.CreateBitmap(BitmapService.CreateCheckerBoardPixelData(2, 2), 2, 2),
            Rect = new Rect(0, 0, 2, 2)
        };

        return new DrawingBrush(imageDrawing)
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.Fill,
        };
    }

    private void DrawShadow(DrawingContext context, Rect rect)
    {
        // Tiny previews (layer thumbs) do not need a blurred shadow, and it is
        // re-rasterized with the window on every canvas frame.
        if (Bounds.Width < 64 || Bounds.Height < 64)
            return;

        const double shadowReach = 16;

        var visible = rect.Intersect(new Rect(Bounds.Size).Inflate(shadowReach));
        if (visible.Width <= 0 || visible.Height <= 0) return;

        context.DrawRectangle(null, null, visible, 0, 0, _shadow);
    }

    public override void Render(DrawingContext context)
    {
        _checkerboardBrush ??= CreateBaseBrush();

        if (FixedTileSize is double fixedSize)
        {
            if (Bounds.Width != Bounds.Height)
                throw new InvalidOperationException(LocalizationService.Get("PreviewSquareError"));

            var rect = PreviewHelper.GetAspectRect(Bounds.Width, DataWidth, DataHeight);

            DrawShadow(context, rect);

            SetTileSize(fixedSize);
            context.FillRectangle(_checkerboardBrush, rect);
        }
        else
        {
            var (bmpW, bmpH, offsetX, offsetY) = CanvasHelper.GetBitmapRenderInfo(Scale, Offset, Bounds, Model);
            if (bmpW <= 0 || bmpH <= 0) return;

            var left = Math.Round(offsetX);
            var top = Math.Round(offsetY);
            var width = Math.Round(offsetX + bmpW) - left;
            var height = Math.Round(offsetY + bmpH) - top;

            DrawShadow(context, new Rect(left, top, width, height));

            // Translate the drawing instead of the shared brush. Reassigning the
            // brush transform from Render invalidates the control every frame.
            using (context.PushTransform(Matrix.CreateTranslation(left, top)))
                context.FillRectangle(_checkerboardBrush, new Rect(0, 0, width, height));
        }
    }
}