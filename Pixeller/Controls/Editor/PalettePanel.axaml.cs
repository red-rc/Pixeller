using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Pixeller.AppServices;
using Pixeller.AppServices.Bitmap;
using Pixeller.AppServices.PaletteProcessing;
using Pixeller.AppServices.Shell;
using Pixeller.Models.Canvas;
using Pixeller.UI;
using Pixeller.ViewModels;
using ReactiveUI.SourceGenerators;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using System.Windows.Input;

namespace Pixeller.Controls.Editor;

public partial class SwatchItem(int index) : ReactiveObject
{
    private SolidColorBrush? _colorBrush;
    private Color _colorBrushColor;

    public int Index { get; } = index;
    [Reactive] public partial Color Color { get; set; }
    [Reactive] public partial bool IsUsed { get; set; }
    [Reactive] public partial bool IsActive { get; set; }
    [Reactive] public partial bool IsSelected { get; set; }
    [Reactive] public partial bool IsLocked { get; set; }
    [Reactive] public partial bool IsTransparentSlot { get; set; }
    [Reactive] public partial double VisualOpacity { get; set; }
    [Reactive] public partial IBrush? VisualBackground { get; set; }

    public IBrush GetColorBrush(Color color)
    {
        if (_colorBrush is null || _colorBrushColor != color)
        {
            _colorBrushColor = color;
            _colorBrush = new SolidColorBrush(color);
        }

        return _colorBrush;
    }
}

public partial class PalettePanel : UserControl
{
    public const int SwatchCount = 256;

    public IReadOnlyList<SwatchItem> Swatches
        => field ??= [.. Enumerable.Range(0, SwatchCount).Select(i => new SwatchItem(i))];

    public static readonly StyledProperty<Palette?> ImagePaletteProperty =
        AvaloniaProperty.Register<PalettePanel, Palette?>(nameof(ImagePalette));

    public static readonly StyledProperty<ColorMode> CurrentColorModeProperty =
        AvaloniaProperty.Register<PalettePanel, ColorMode>(nameof(CurrentColorMode));

    public static readonly StyledProperty<Color> PickedColorProperty =
        AvaloniaProperty.Register<PalettePanel, Color>(nameof(PickedColor));

    public static readonly StyledProperty<BitDepth> CurrentBitDepthProperty =
        AvaloniaProperty.Register<PalettePanel, BitDepth>(nameof(CurrentBitDepth));

    public static readonly StyledProperty<ICommand?> ClearUnusedColorsCommandProperty =
        AvaloniaProperty.Register<PalettePanel, ICommand?>(nameof(ClearUnusedColorsCommand));

    public static readonly StyledProperty<bool> IsPaletteBusyProperty =
        AvaloniaProperty.Register<PalettePanel, bool>(nameof(IsPaletteBusy));

    public Palette? ImagePalette
    {
        get => GetValue(ImagePaletteProperty);
        set => SetValue(ImagePaletteProperty, value);
    }

    public ColorMode CurrentColorMode
    {
        get => GetValue(CurrentColorModeProperty);
        set => SetValue(CurrentColorModeProperty, value);
    }

    public Color PickedColor
    {
        get => GetValue(PickedColorProperty);
        set => SetValue(PickedColorProperty, value);
    }

    public BitDepth CurrentBitDepth
    {
        get => GetValue(CurrentBitDepthProperty);
        set => SetValue(CurrentBitDepthProperty, value);
    }

    public ICommand? ClearUnusedColorsCommand
    {
        get => GetValue(ClearUnusedColorsCommandProperty);
        set => SetValue(ClearUnusedColorsCommandProperty, value);
    }

    public bool IsPaletteBusy
    {
        get => GetValue(IsPaletteBusyProperty);
        private set => SetValue(IsPaletteBusyProperty, value);
    }

    private bool IsIndexedMode => CurrentColorMode == ColorMode.Indexed;
    private int IndexedCapacity => Math.Min(PaletteService.GetPaletteMaxColorCount(CurrentBitDepth), SwatchCount);

    private int _indexedCapacity = SwatchCount;

    private readonly Color?[] _localSlots = new Color?[SwatchCount];

    private readonly PalettePickerColorView _picker = new()
    {
        IsColorPaletteVisible = false,
        IsAlphaEnabled = false,
        IsAlphaVisible = false
    };
    private readonly Flyout _flyout;
    private SwatchItem? _editing;
    private Color _colorAtOpen;
    private bool _pendingNewSlot;
    private bool _suppressPickerStore;
    private bool _visualAttached;
    private InputElement? _waitCursorTarget;
    private int _selectedIndex = -1;
    private Border? _pendingBorder;
    private SwatchItem? _pendingSwatch;
    private Palette? _lastPaletteRef;
    private Palette? _subscribedPalette;
    private int _lastPaletteCount = -1;
    private int _lastIndexedCapacity = -1;

    static PalettePanel()
    {
        ImagePaletteProperty.Changed.AddClassHandler<PalettePanel>((p, _) =>
        {
            if (!p._visualAttached) return;
            p.AttachPalette(p.ImagePalette);
            if (p.IsIndexedMode) p.Load();
        });
        CurrentColorModeProperty.Changed.AddClassHandler<PalettePanel>((p, _) =>
        {
            p._picker.CurrentColorMode = p.CurrentColorMode;
            p.PART_CleanUpBtn?.IsEnabled = !p.IsPaletteBusy && p.IsIndexedMode;
            if (p._visualAttached) p.OnColorModeChanged();
        });
        CurrentBitDepthProperty.Changed.AddClassHandler<PalettePanel>((p, _) =>
        {
            if (p._visualAttached && p.IsIndexedMode) p.Load();
        });
        PickedColorProperty.Changed.AddClassHandler<PalettePanel>((p, _) =>
        {
            if (p._visualAttached) p.RefreshPaletteState();
        });
        IsPaletteBusyProperty.Changed.AddClassHandler<PalettePanel>((p, e) => p.OnPaletteBusyChanged((bool)e.NewValue!));
    }

    private void OnPaletteBusyChanged(bool busy)
    {
        if (busy)
        {
            _waitCursorTarget = (InputElement?)TopLevel.GetTopLevel(this) ?? this;
            WaitCursor.SetIsActive(_waitCursorTarget, true);
        }
        else if (_waitCursorTarget is { } target)
        {
            WaitCursor.SetIsActive(target, false);
            _waitCursorTarget = null;
        }
    }

    public PalettePanel()
    {
        InitializeComponent();
        PART_CleanUpBtn.Click += OnCleanUpClick;
        PART_CleanUpBtn.IsEnabled = IsIndexedMode;
        PART_ImportBtn.Click += OnImportClick;
        PART_ExportBtn.Click += OnExportClick;

        _flyout = new Flyout
        {
            Placement = PlacementMode.Top,
            Content = new Border 
            { 
                Padding = new Thickness(6), 
                Child = new Border
                { 
                    Classes = { "ShadowBorder" }, 
                    CornerRadius = new CornerRadius(5), 
                    Child = new Border
                    {
                        CornerRadius = new CornerRadius(5),
                        ClipToBounds = true,
                        Child = _picker
                    }
                } 
            }
        };
        _flyout.Closed += (_, _) => OnFlyoutClosed();

        _picker.GetObservable(ColorView.ColorProperty).Subscribe(c =>
        {
            if (_suppressPickerStore || _editing is null || IsIndexedMode && !_pendingNewSlot) return;
            var editingIndex = _editing.Index;
            _selectedIndex = editingIndex;
            var color = IsIndexedMode ? NormalizePickedColor(c) : c;
            StoreColor(editingIndex, color);
            PickedColor = color;
        });

        _picker.ResetRequested += (_, _) => OnResetRequested();
        _picker.RemoveRequested += (_, _) => OnRemoveRequested();
        _picker.SaveRequested += (_, _) => OnSaveRequested();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _visualAttached = true;
        AttachPalette(ImagePalette);
        SwatchesControl.ItemsSource ??= Swatches;
        Load();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _visualAttached = false;
        AttachPalette(null);
        _flyout.Hide();

        if (_waitCursorTarget is { } target)
        {
            WaitCursor.SetIsActive(target, false);
            _waitCursorTarget = null;
        }

        base.OnDetachedFromVisualTree(e);
    }

    private void AttachPalette(Palette? palette)
    {
        if (ReferenceEquals(_subscribedPalette, palette)) return;

        _subscribedPalette?.ColorsChanged -= OnPaletteColorsChanged;
        _subscribedPalette = palette;
        _subscribedPalette?.ColorsChanged += OnPaletteColorsChanged;
    }

    private void OnPaletteColorsChanged(object? sender, EventArgs e)
    {
        if (_visualAttached && IsIndexedMode)
            Load();
    }

    private void CancelPendingOpen()
    {
        _pendingBorder = null;
        _pendingSwatch = null;
    }

    private void OnColorModeChanged()
    {
        CancelPendingOpen();
        _flyout.Hide();
        _editing = null;
        _colorAtOpen = default;
        _pendingNewSlot = false;
        _picker.ShowSaveButton = false;
        Load();
    }

    private void OnFlyoutClosed()
    {
        if (_pendingBorder is not null || _pendingSwatch is not null)
        {
            Dispatcher.UIThread.Post(ShowPendingOpen, DispatcherPriority.Render);
            return;
        }

        _editing = null;
        _colorAtOpen = default;
        _pendingNewSlot = false;
    }

    private void OnResetRequested()
    {
        if (_editing is null) return;
        _picker.Color = _colorAtOpen;
    }

    private void OnCleanUpClick(object? sender, RoutedEventArgs e)
    {
        if (IsPaletteBusy || !IsIndexedMode) return;

        if (ClearUnusedColorsCommand is { } command && command.CanExecute(null))
            command.Execute(null);

        RefreshPaletteState();
    }

    private void SetPaletteBusy(bool busy)
    {
        IsPaletteBusy = busy;
        PART_ImportBtn.IsEnabled = !busy;
        PART_ExportBtn.IsEnabled = !busy;
        PART_CleanUpBtn.IsEnabled = !busy && IsIndexedMode;
    }

    private void RefreshPaletteState()
    {
        if (IsIndexedMode)
        {
            var palette = ImagePalette;
            var count = palette?.Colors.Count ?? -1;
            var capacity = IndexedCapacity;

            if (!ReferenceEquals(palette, _lastPaletteRef)
                || count != _lastPaletteCount
                || capacity != _lastIndexedCapacity)
            {
                Load();
                return;
            }
        }

        UpdateSelection();
    }

    private void OnRemoveRequested()
    {
        CancelPendingOpen();
        if (_editing is null) return;

        var index = _editing.Index;
        _selectedIndex = -1;

        if (IsIndexedMode)
        {
            if (ImagePalette is { } palette && index >= 0 && index < palette.Colors.Count)
            {
                palette.RemoveColor(index);
                Load(index);
            }
            else
                UpdateSelection();
        }
        else
        {
            if (index is >= 0 and < SwatchCount)
            {
                _localSlots[index] = null;
                ApplySlotState(index);
                UpdateSelection();
            }
        }

        _flyout.Hide();
        _editing = null;
        _colorAtOpen = default;
        _pendingNewSlot = false;
    }

    private void Load(int start = 0)
    {
        var capacity = IndexedCapacity;
        _indexedCapacity = capacity;

        for (var i = start; i < SwatchCount; i++)
            ApplySlotState(i);

        UpdateSelection();
        _lastPaletteRef = ImagePalette;
        _lastPaletteCount = ImagePalette?.Colors.Count ?? -1;
        _lastIndexedCapacity = capacity;
    }

    private void ApplySlotState(int index)
    {
        if (index is < 0 or >= SwatchCount) return;

        var swatch = Swatches[index];
        if (IsIndexedMode)
        {
            var palette = ImagePalette;
            var count = palette?.Colors.Count ?? 0;
            var capacity = _indexedCapacity;
            var used = palette is not null && index < Math.Min(count, capacity);
            swatch.IsUsed = used;
            swatch.IsLocked = index < capacity && !used && index > count;
            swatch.IsActive = index < capacity && (used || index == count);
            swatch.Color = used ? palette!.Colors[index] : Colors.Transparent;
        }
        else
        {
            var color = _localSlots[index];
            swatch.IsActive = true;
            swatch.IsLocked = false;
            swatch.IsUsed = color is not null;
            swatch.Color = color ?? Colors.Transparent;
        }

        UpdateSwatchVisual(swatch);
    }

    private void UpdateSwatchVisual(SwatchItem swatch)
    {
        swatch.IsTransparentSlot = swatch.IsUsed && IsIndexedMode && swatch.Color.A == 0;
        swatch.VisualOpacity = swatch.IsLocked ? 0.6 : swatch.IsActive ? 1.0 : 0.2;
        swatch.VisualBackground = !swatch.IsUsed 
            ? null 
            : swatch.IsTransparentSlot
            ? ThumbnailBackground.Brush
            : swatch.GetColorBrush(swatch.Color);
    }

    private void StoreColor(int index, Color color)
    {
        if (index is < 0 or >= SwatchCount || _editing is null) return;
        
        if (IsIndexedMode && ImagePalette is { } palette && _pendingNewSlot)
        {
            if (index != palette.Colors.Count - 1 || index >= _indexedCapacity) return;
            
            palette.Colors[index] = color;
            palette.Cube = null;
        }
        else
            _localSlots[index] = color == Colors.Transparent ? null : color;

        ApplySlotState(index);
        UpdateSelection();
    }

    private Color? SlotColor(int i)
    {
        if ((uint)i >= SwatchCount) return null;

        if (!IsIndexedMode)
            return _localSlots[i];

        if (ImagePalette is not { } palette)
            return null;

        var limit = Math.Min(Math.Min(palette.Colors.Count, _indexedCapacity), SwatchCount);
        return i < limit ? palette.Colors[i] : null;
    }

    private void UpdateSelection()
    {
        var found = -1;

        if (SlotColor(_selectedIndex) is { } current && current == PickedColor)
            found = _selectedIndex;
        else
        {
            for (var i = 0; i < SwatchCount; i++)
            {
                if (SlotColor(i) == PickedColor)
                {
                    found = i;
                    break;
                }
            }
        }

        if (found >= 0)
            _selectedIndex = found;

        for (var i = 0; i < SwatchCount; i++)
        {
            var swatch = Swatches[i];
            var selected = i == found;
            if (swatch.IsSelected == selected) continue;
            swatch.IsSelected = selected;
        }
    }

    private void OpenPicker(Border border, SwatchItem swatch, Color colorAtOpen)
    {
        if (_flyout.IsOpen && ReferenceEquals(_editing, swatch) && _pendingBorder is null && _pendingSwatch is null)
            return;

        _editing = swatch;
        _colorAtOpen = colorAtOpen;

        _suppressPickerStore = true;
        _picker.Color = colorAtOpen;
        _suppressPickerStore = false;

        _pendingBorder = border;
        _pendingSwatch = swatch;
        _picker.ShowSaveButton = _editing != null && !_pendingNewSlot;

        if (_flyout.IsOpen)
        {
            _flyout.Hide();
            return;
        }

        ShowPendingOpen();
    }

    private void ShowPendingOpen()
    {
        var border = _pendingBorder;
        var swatch = _pendingSwatch;
        _pendingBorder = null;
        _pendingSwatch = null;

        if (border is null || swatch is null) return;
        if (_editing == swatch && !_flyout.IsOpen && border.IsAttachedToVisualTree())
            _flyout.ShowAt(border);
    }

    private void OnSwatchPressed(object? sender, PointerPressedEventArgs e)
    {
        if (IsPaletteBusy) return;
        if (sender is not Border { DataContext: SwatchItem swatch } border) return;

        RefreshPaletteState();

        if (!swatch.IsActive) return;

        var properties = e.GetCurrentPoint(border).Properties;
        if (properties.IsRightButtonPressed)
        {
            if (!TryPreparePickerOpen(swatch, out var colorAtOpen)) return;

            e.Handled = true;
            OpenPicker(border, swatch, colorAtOpen);
            return;
        }

        if (!properties.IsLeftButtonPressed || !swatch.IsUsed) return;

        SelectSwatch(swatch);
        border.Focus();
        e.Handled = true;
    }

    private void SelectSwatch(SwatchItem swatch)
    {
        _selectedIndex = swatch.Index;
        PickedColor = swatch.Color;
        UpdateSelection();
    }

    private bool TryPreparePickerOpen(SwatchItem swatch, out Color colorAtOpen)
    {
        colorAtOpen = default;
        _pendingNewSlot = false;

        if (swatch.IsUsed)
        {
            SelectSwatch(swatch);
            colorAtOpen = swatch.Color;
            return true;
        }

        if (IsIndexedMode)
        {
            if (ImagePalette is not { } palette || palette.Colors.Count >= _indexedCapacity) return false;
            var index = swatch.Index;
            if (index >= _indexedCapacity || index != palette.Colors.Count) return false;

            colorAtOpen = PickedColor;
            _colorAtOpen = colorAtOpen;
            palette.AddColor(colorAtOpen);
            _pendingNewSlot = true;

            _selectedIndex = index;
            Load();
            PickedColor = colorAtOpen;
            return true;
        }

        if (PickedColor == Colors.Transparent) return false;

        colorAtOpen = PickedColor;
        _selectedIndex = swatch.Index;
        StoreColor(swatch.Index, colorAtOpen);
        return true;
    }

    private void OnSaveRequested()
    {
        if (IsPaletteBusy || _editing is null || !IsIndexedMode || ImagePalette is not { } palette) return;

        var index = _editing.Index;
        var newColor = NormalizePickedColor(_picker.Color);

        if (index < 0 || index >= palette.Colors.Count || _pendingNewSlot) return;

        palette.SetColor(index, newColor);
        ApplySlotState(index);
        RefreshPaletteState();

        PickedColor = newColor;
        _flyout.Hide();
    }

    private async void OnImportClick(object? sender, RoutedEventArgs e)
    {
        if (IsPaletteBusy) return;
        SetPaletteBusy(true);

        try
        {
            var indexedMode = IsIndexedMode;
            if (indexedMode && ImagePalette is null)
            {
                await ActionService.ShowError(
                    LocalizationService.Get("InvalidPalette"),
                    LocalizationService.Get("MessageTitle"));
                return;
            }

            var host = GetFileDialogHost();
            if (host is null) return;

            var maxColors = Math.Min(PaletteService.GetPaletteMaxColorCount(CurrentBitDepth), SwatchCount);
            var options = new FilePickerOpenOptions
            {
                Title = LocalizationService.Get("Import"),
                AllowMultiple = false,
                FileTypeFilter = PaletteFileFormats.CreateImportFileTypes()
            };

            var files = await host.StorageProvider.OpenFilePickerAsync(options);
            if (files.Count == 0 || files[0] is not { } file) return;

            await ImportAndApplyAsync(file, maxColors, indexedMode);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            await ActionService.ShowError(
                LocalizationService.Get("PaletteImportError"),
                LocalizationService.Get("MessageTitle"));
        }
        finally
        {
            SetPaletteBusy(false);
        }
    }

    private async Task ImportAndApplyAsync(IStorageFile file, int maxColors, bool indexedMode)
    {
        var imported = await PaletteFileService.ImportAsync(file, maxColors);

        if (indexedMode)
        {
            if (Services.Navigation.GetViewModel() is not EditorVM editorVM) return;
            using var op = editorVM.ApplyPaletteReplace(imported);
        }
        else
            ApplyLocalPaletteImport(imported);
    }

    private async void OnExportClick(object? sender, RoutedEventArgs e)
    {
        if (IsPaletteBusy) return;

        try
        {
            var indexedMode = IsIndexedMode;
            List<Color> snapshot;

            if (indexedMode)
            {
                if (ImagePalette is not { } palette) return;
                if (palette.Colors.Count == 0)
                {
                    await ActionService.ShowError(
                        LocalizationService.Get("InvalidPalette"),
                        LocalizationService.Get("MessageTitle"));
                    return;
                }

                snapshot = [.. palette.Colors];
            }
            else
            {
                snapshot = GetLocalPaletteColors();
                if (snapshot.Count == 0) return;
            }

            var host = GetFileDialogHost();
            if (host is null) return;

            var options = new FilePickerSaveOptions
            {
                Title = LocalizationService.Get("Export"),
                SuggestedFileName = "palette",
                DefaultExtension = "gpl",
                FileTypeChoices = PaletteFileFormats.CreateExportFileTypes()
            };

            var file = await host.StorageProvider.SaveFilePickerAsync(options);
            if (file is null) return;

            var extension = Path.GetExtension(file.Name);
            await PaletteFileService.ExportAsync(file, extension, snapshot);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            await ActionService.ShowError(
                LocalizationService.Get("PaletteExportError"),
                LocalizationService.Get("MessageTitle"));
        }
    }

    private void ApplyLocalPaletteImport(List<Color> imported)
    {
        for (var index = 0; index < SwatchCount; index++)
        {
            var slotColor = index < imported.Count ? imported[index] : (Color?)null;
            _localSlots[index] = slotColor is { } color && color != Colors.Transparent ? color : null;
        }

        Load();
    }

    private List<Color> GetLocalPaletteColors()
    {
        var colors = new List<Color>();
        for (var index = 0; index < SwatchCount; index++)
        {
            if (_localSlots[index] is { } color)
                colors.Add(color);
        }

        return colors;
    }

    private TopLevel? GetFileDialogHost()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        return topLevel is not null
            ? topLevel
            : Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.Windows.FirstOrDefault(w => w.IsActive)
            : null;
    }

    // The picker has alpha disabled, so editing a transparent slot keeps A=0; promote it so saving replaces the colour.
    private static Color NormalizePickedColor(Color color)
        => color.A == 0
            ? Color.FromArgb(255, color.R, color.G, color.B)
            : color;
}
