using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Pixeller.AppServices;
using Pixeller.AppServices.Bitmap;
using Pixeller.Models.Canvas;
using ReactiveUI.SourceGenerators;
using System;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading;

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

    // The displayed box follows the bitmap currently in RenderData, not the
    // layer size. A layer resize therefore keeps the old thumbnail at its old
    // aspect until the rebuilt bitmap and the box switch together.
    public double ThumbWidth => ThumbBox(RenderData.Width);
    public double ThumbHeight => ThumbBox(RenderData.Height);

    private double ThumbBox(int extent)
    {
        var longest = Math.Max(1, Math.Max(RenderData.Width, RenderData.Height));
        return Math.Max(1, Math.Round(ThumbSize * extent / (double)longest));
    }

    public BitmapInterpolationMode ThumbInterpolationMode
        => ThumbWidth < RenderData.Width && Services.Settings is { } settings
            ? settings.InterpolationMode
            : BitmapInterpolationMode.None;

    private readonly CompositeDisposable _subscriptions = [];
    private int _thumbQueue;
    private int _thumbGeneration;
    private bool _disposed;

    public LayerItem(LayerModel layer)
    {
        Layer = layer;

        _renderData = new PreviewData(layer.Width, layer.Height, CreateThumb(), null);
        Layer.ClearThumbDirty();
        _name = layer.Name;
        _isVisible = layer.IsVisible;
        _isLocked = layer.IsLocked;

        HideShowTag = GetHideShowTag();
        LockUnlockTag = GetLockUnlockTag();

        _subscriptions.Add(Layer
            .WhenAnyValueUnsafe(x => x.Width, x => x.Height, x => x.ThumbVersion, x => x.Pixels)
            .Skip(1)
            .Subscribe(_ => ScheduleThumbUpdate()));

        if (Services.Settings is { } settings)
        {
            _subscriptions.Add(settings
                .WhenAnyValue(x => x.InterpolationMode)
                .Subscribe(_ => this.RaisePropertyChanged(nameof(ThumbInterpolationMode))));
        }

        Layer.ThumbnailUpdateRequested += OnThumbnailUpdateRequested;
    }

    private void OnThumbnailUpdateRequested()
    {
        // This request covers every change that queued a coalesced rebuild;

        Interlocked.Increment(ref _thumbGeneration);
        Volatile.Write(ref _thumbQueue, 0);
        UpdateThumb();
    }

    // Size, tile-version, and pixel bursts coalesce into one queued UI rebuild;
    // "LayerModel.ThumbnailUpdateRequested" updates immediately.
    private void ScheduleThumbUpdate()
    {
        if (_disposed || Interlocked.CompareExchange(ref _thumbQueue, 1, 0) != 0)
            return;

        var generation = Volatile.Read(ref _thumbGeneration);
        Dispatcher.UIThread.Post(
            () => ApplyQueuedThumbUpdate(generation),
            DispatcherPriority.Background);
    }

    private void ApplyQueuedThumbUpdate(int generation)
    {
        if (_disposed || generation != Volatile.Read(ref _thumbGeneration))
            return;

        Volatile.Write(ref _thumbQueue, 0);
        UpdateThumb();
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
        if (_disposed)
            return;

        Layer.ClearThumbDirty();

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
        _disposed = true;
        Interlocked.Increment(ref _thumbGeneration);
        Volatile.Write(ref _thumbQueue, 0);
        Layer.ThumbnailUpdateRequested -= OnThumbnailUpdateRequested;
        _subscriptions.Dispose();
        RenderData.Bitmap?.Dispose();
        RenderData.Bitmap = null;
        GC.SuppressFinalize(this);
    }
}
