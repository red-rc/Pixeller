using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Pixeller.Models.Canvas;
using System;
using System.Windows.Input;

namespace Pixeller.UI;

public class PaletteColorView : ColorView
{
    protected override Type StyleKeyOverride => typeof(ColorView);

    protected override Color OnCoerceColor(Color value) => value;
    protected override HsvColor OnCoerceHsvColor(HsvColor value) => value;

    private TabControl? _tabControl;
    private TabItem? _paletteTabItem;
    private Control? _paletteOverlay;
    private bool _overlayRealized;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        _tabControl?.SelectionChanged -= OnPaletteSelectionChanged;

        base.OnApplyTemplate(e);

        _tabControl = e.NameScope.Find<TabControl>("PART_TabControl");
        _paletteTabItem = e.NameScope.Find<TabItem>("PART_PaletteTabItem");
        _paletteOverlay = e.NameScope.Find<Control>("PART_PaletteOverlay");
        _overlayRealized = false;

        _tabControl?.SelectionChanged += OnPaletteSelectionChanged;

        DispatcherTimer.RunOnce(RealizeOverlayAtIdle, TimeSpan.FromMilliseconds(750), DispatcherPriority.ApplicationIdle);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsColorPaletteVisibleProperty)
            ApplyPaletteOverlayState();
    }

    private void OnPaletteSelectionChanged(object? sender, SelectionChangedEventArgs e)
        => ApplyPaletteOverlayState();

    private bool IsPaletteTabSelected()
    {
        return IsColorPaletteVisible && (_paletteTabItem is not null && _tabControl is not null
            ? ReferenceEquals(_tabControl.SelectedItem, _paletteTabItem)
            : _tabControl?.SelectedIndex == 1);
    }

    private void RealizeOverlayAtIdle()
    {
        if (!this.IsAttachedToVisualTree() || !IsColorPaletteVisible) return;
        RealizeOverlay();
    }

    private void RealizeOverlay()
    {
        if (_overlayRealized || _paletteOverlay is null) return;
        _overlayRealized = true;
        _paletteOverlay.IsVisible = true;
        ApplyPaletteOverlayState();
    }

    private void ApplyPaletteOverlayState()
    {
        if (_paletteOverlay is null) return;

        var show = IsPaletteTabSelected();
        if (show) RealizeOverlay();
        _paletteOverlay.Opacity = show ? 1 : 0;
        _paletteOverlay.IsEnabled = show;
        _paletteOverlay.IsHitTestVisible = show;
    }

    public static readonly StyledProperty<Palette?> ImagePaletteProperty =
        AvaloniaProperty.Register<PaletteColorView, Palette?>(nameof(ImagePalette));

    public static readonly StyledProperty<ColorMode> CurrentColorModeProperty =
        AvaloniaProperty.Register<PaletteColorView, ColorMode>(nameof(CurrentColorMode));

    public static readonly StyledProperty<Color> PickedColorProperty =
        AvaloniaProperty.Register<PaletteColorView, Color>(nameof(PickedColor));

    public static readonly StyledProperty<BitDepth> CurrentBitDepthProperty =
        AvaloniaProperty.Register<PaletteColorView, BitDepth>(nameof(CurrentBitDepth));

    public static readonly StyledProperty<ICommand?> ClearUnusedColorsCommandProperty =
        AvaloniaProperty.Register<PaletteColorView, ICommand?>(nameof(ClearUnusedColorsCommand));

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
}