using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Pixeller.AppServices;
using Pixeller.AppServices.Bitmap;
using Pixeller.Models.Canvas;
using ReactiveUI.SourceGenerators;
using System;
using System.Reactive.Linq;

namespace Pixeller.Models.LayerPanel;

public partial class LayerItem: ReactiveObject, IDisposable
{
    public LayerModel Layer { get; }

    private PreviewData _renderData = new(0, 0, null, null);
    public PreviewData RenderData
    {
        get => _renderData;
        private set => this.RaiseAndSetIfChanged(ref _renderData, value);
    }

    private string _name;
    public string Name
    {
        get => _name;
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && value.Length < 256)
                this.RaiseAndSetIfChanged(ref _name, value);
        }
    }

    private bool _isVisible;
    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            Layer.IsVisible = value;
            this.RaiseAndSetIfChanged(ref _isVisible, value);
            this.RaisePropertyChanged(nameof(VisibleIconSource));
            HideShowTag = GetHideShowTag();
        }
    }

    private bool _isLocked;
    public bool IsLocked
    {
        get => _isLocked;
        set
        {
            Layer.IsLocked = value;
            this.RaiseAndSetIfChanged(ref _isLocked, value);
            this.RaisePropertyChanged(nameof(LockedIconSource));
            LockUnlockTag = GetLockUnlockTag();
        }
    }

    [Reactive] public partial bool IsEditing { get; set; }

    public IImage? VisibleIconSource => IsVisible
        ? Application.Current?.Resources["ShowIcon"] as IImage
        : Application.Current?.Resources["HideIcon"] as IImage;

    public IImage? LockedIconSource => IsLocked
        ? Application.Current?.Resources["LockIcon"] as IImage
        : Application.Current?.Resources["UnlockIcon"] as IImage;

    public void RefreshIcons()
    {
        this.RaisePropertyChanged(nameof(VisibleIconSource));
        this.RaisePropertyChanged(nameof(LockedIconSource));
    }

    [Reactive] public partial string HideShowTag { get; set; }
    [Reactive] public partial string LockUnlockTag { get; set; }

    private string GetHideShowTag() => IsVisible ? LocalizationService.Get("Hide") : LocalizationService.Get("Show");
    private string GetLockUnlockTag() => IsLocked ? LocalizationService.Get("Unlock") : LocalizationService.Get("Lock");

    public void RefreshTags()
    {
        HideShowTag = GetHideShowTag();
        LockUnlockTag = GetLockUnlockTag();
    }

    private const int ThumbSize = 36;

    public double ThumbWidth => ThumbBox(RenderData.Width);
    public double ThumbHeight => ThumbBox(RenderData.Height);

    private double ThumbBox(int extent)
    {
        var longest = Math.Max(1, Math.Max(RenderData.Width, RenderData.Height));
        return Math.Max(1, Math.Round(ThumbSize * extent / (double)longest));
    }

    public BitmapInterpolationMode ThumbInterpolationMode
        => ThumbWidth < RenderData.Width
            ? Services.Settings.InterpolationMode
            : BitmapInterpolationMode.None;

    private readonly IDisposable? _interpolationSubscription;

    public LayerItem(LayerModel layer)
    {
        Layer = layer;

        _renderData = new PreviewData(layer.Width, layer.Height, CreateThumb(), null);
        _name = layer.Name;
        _isVisible = layer.IsVisible;
        _isLocked = layer.IsLocked;

        HideShowTag = GetHideShowTag();
        LockUnlockTag = GetLockUnlockTag();

        _interpolationSubscription = Services.Settings
            .WhenAnyValue(x => x.InterpolationMode)
            .Subscribe(_ => this.RaisePropertyChanged(nameof(ThumbInterpolationMode)));

        Layer.ThumbnailUpdateRequested += UpdateThumb;
    }

    private WriteableBitmap CreateThumb()
    {
        var scale = Math.Min(1.0, (double)ThumbSize / Math.Max(Layer.Width, Layer.Height));
        var thumbW = Math.Max(1, (int)(Layer.Width * scale));
        var thumbH = Math.Max(1, (int)(Layer.Height * scale));

        return BitmapService.CreateBitmap(Layer.Pixels.CreateThumbnail(thumbW, thumbH), thumbW, thumbH);
    }

    private void UpdateThumb()
    {
        var bitmap = CreateThumb();
        var previous = RenderData.Bitmap;
        RenderData.Width = Layer.Width;
        RenderData.Height = Layer.Height;
        RenderData.Bitmap = bitmap;
        this.RaisePropertyChanged(nameof(ThumbWidth));
        this.RaisePropertyChanged(nameof(ThumbHeight));
        this.RaisePropertyChanged(nameof(ThumbInterpolationMode));
        previous?.Dispose();
    }

    public void Dispose()
    {
        Layer.ThumbnailUpdateRequested -= UpdateThumb;
        _interpolationSubscription?.Dispose();
        RenderData.Bitmap?.Dispose();
        RenderData.Bitmap = null;
        GC.SuppressFinalize(this);
    }
}
