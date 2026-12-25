using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Pixeller.AppServices.Bitmap;
using Pixeller.Models.Canvas;
using Pixeller.UI;
using ReactiveUI.SourceGenerators;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;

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
    private bool _suppressPickerStore;
    private bool _visualAttached;
    private int _selectedIndex = -1;
    private Border? _pendingBorder;
    private SwatchItem? _pendingSwatch;
    private Palette? _lastPaletteRef;
    private int _lastPaletteCount = -1;
    private int _lastIndexedCapacity = -1;

    public PalettePanel()
    {
        InitializeComponent();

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

        ImagePaletteProperty.Changed.AddClassHandler<PalettePanel>((p, _) =>
        {
            if (p._visualAttached && p.IsIndexedMode) p.Load();
        });
        CurrentColorModeProperty.Changed.AddClassHandler<PalettePanel>((p, _) =>
        {
            if (p._visualAttached) p.OnColorModeChanged();
        });
        CurrentBitDepthProperty.Changed.AddClassHandler<PalettePanel>((p, _) =>
        {
            if (p._visualAttached && p.IsIndexedMode) p.Load();
        });
        PickedColorProperty.Changed.AddClassHandler<PalettePanel>((p, _) =>
        {
            if (p._visualAttached) p.OnPickedColorChanged();
        });

        _picker.GetObservable(ColorView.ColorProperty).Subscribe(c =>
        {
            if (_suppressPickerStore || _editing is null) return;
            var editingIndex = _editing.Index;
            _selectedIndex = editingIndex;
            StoreColor(editingIndex, c);
            PickedColor = c;
        });

        _picker.ResetRequested += (_, _) => OnResetRequested();
        _picker.RemoveRequested += (_, _) => OnRemoveRequested();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _visualAttached = true;
        SwatchesControl.ItemsSource ??= Swatches;
        Load();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _visualAttached = false;
        base.OnDetachedFromVisualTree(e);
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
    }

    private void OnResetRequested()
    {
        if (_editing is null) return;
        _picker.Color = _colorAtOpen;
    }

    private void OnPickedColorChanged()
    {
        RefreshIfEffectiveChanged();
        UpdateSelection();
    }

    private void RefreshIfEffectiveChanged()
    {
        if (!IsIndexedMode) return;

        var palette = ImagePalette;
        var count = palette?.Colors.Count ?? -1;
        var capacity = IndexedCapacity;
        if (!ReferenceEquals(palette, _lastPaletteRef)
            || count != _lastPaletteCount
            || capacity != _lastIndexedCapacity)
        {
            Load();
        }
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
                palette.Colors.RemoveAt(index);
                palette.Cube = null;
            }
        }
        else
        {
            if (index is >= 0 and < SwatchCount)
                _localSlots[index] = null;
        }

        Load();

        _flyout.Hide();
        _editing = null;
        _colorAtOpen = default;
    }

    private void Load()
    {
        var capacity = IndexedCapacity;
        _indexedCapacity = capacity;

        for (var i = 0; i < SwatchCount; i++)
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

    private static void UpdateSwatchVisual(SwatchItem swatch)
    {
        swatch.IsTransparentSlot = swatch.IsUsed && swatch.Color == Colors.Transparent;
        swatch.VisualOpacity = swatch.IsLocked ? 0.6 : swatch.IsActive ? 1.0 : 0.2;
        swatch.VisualBackground = !swatch.IsUsed 
            ? null 
            : swatch.IsTransparentSlot
            ? ThumbnailBackground.Brush
            : swatch.GetColorBrush(swatch.Color);
    }

    private void StoreColor(int index, Color color)
    {
        if (index is < 0 or >= SwatchCount) return;

        if (IsIndexedMode)
        {
            if (ImagePalette is not { } palette || index >= palette.Colors.Count) return;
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
        if (sender is not Border { DataContext: SwatchItem swatch } border) return;

        RefreshIfEffectiveChanged();
        UpdateSelection();

        if (!swatch.IsActive) return;

        var properties = e.GetCurrentPoint(border).Properties;
        if (properties.IsRightButtonPressed)
        {
            if (swatch.IsUsed)
            {
                _selectedIndex = swatch.Index;
                PickedColor = swatch.Color;
                UpdateSelection();
                e.Handled = true;
                OpenPicker(border, swatch, swatch.Color);
                return;
            }

            if (IsIndexedMode)
            {
                if (ImagePalette is not { } palette) return;
                var index = swatch.Index;
                if (index >= _indexedCapacity) return;
                if (index != palette.Colors.Count) return;
                if (palette.Colors.Count >= _indexedCapacity) return;

                var targetColor = PickedColor;
                palette.Colors.Add(targetColor);
                palette.Cube = null;

                _selectedIndex = index;
                Load();

                PickedColor = targetColor;
                UpdateSelection();

                e.Handled = true;
                OpenPicker(border, swatch, targetColor);
                return;
            }

            if (PickedColor == Colors.Transparent) return;

            var color = PickedColor;
            _selectedIndex = swatch.Index;
            StoreColor(swatch.Index, color);
            e.Handled = true;
            OpenPicker(border, swatch, color);
            return;
        }

        if (!properties.IsLeftButtonPressed || !swatch.IsUsed) return;

        _selectedIndex = swatch.Index;
        PickedColor = swatch.Color;
        UpdateSelection();
        border.Focus();
        e.Handled = true;
    }
}
