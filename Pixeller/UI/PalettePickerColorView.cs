using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Pixeller.Models.Canvas;
using System;
using System.Reactive.Linq;

namespace Pixeller.UI;

public class PalettePickerColorView : PaletteColorView
{
    protected override Type StyleKeyOverride => typeof(PalettePickerColorView);

    public static readonly StyledProperty<bool> ShowSaveButtonProperty =
        AvaloniaProperty.Register<PalettePickerColorView, bool>(nameof(ShowSaveButton));

    public bool ShowSaveButton
    {
        get => GetValue(ShowSaveButtonProperty);
        set => SetValue(ShowSaveButtonProperty, value);
    }

    private Button? _resetBtn;
    private Button? _removeBtn;
    private Button? _saveBtn;
    private Grid? _buttonRow;
    private IDisposable? _colorModeSubscription;
    private IDisposable? _showSaveButtonSubscription;

    public event EventHandler? ResetRequested;
    public event EventHandler? RemoveRequested;
    public event EventHandler? SaveRequested;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);

        _resetBtn?.Click -= OnResetClick;
        _removeBtn?.Click -= OnRemoveClick;
        _saveBtn?.Click -= OnSaveClick;
        _colorModeSubscription?.Dispose();
        _showSaveButtonSubscription?.Dispose();

        _resetBtn = e.NameScope.Find<Button>("PART_ResetBtn");
        _removeBtn = e.NameScope.Find<Button>("PART_RemoveBtn");
        _saveBtn = e.NameScope.Find<Button>("PART_SaveBtn");
        _buttonRow = e.NameScope.Find<Grid>("PART_ButtonRow");

        RecomputeSaveButton();

        _resetBtn?.Click += OnResetClick;
        _removeBtn?.Click += OnRemoveClick;
        _saveBtn?.Click += OnSaveClick;
        _colorModeSubscription = this.GetObservable(CurrentColorModeProperty).Subscribe(_ => RecomputeSaveButton());
        _showSaveButtonSubscription = this.GetObservable(ShowSaveButtonProperty).Subscribe(_ => RecomputeSaveButton());
    }

    private void RecomputeSaveButton()
    {
        var show = CurrentColorMode == ColorMode.Indexed && ShowSaveButton;
        _saveBtn?.IsVisible = show;
        _buttonRow?.ColumnDefinitions = [with(show ? "*,*,*" : "*,*,0")];
    }

    private void OnResetClick(object? sender, RoutedEventArgs e)
        => ResetRequested?.Invoke(this, EventArgs.Empty);

    private void OnRemoveClick(object? sender, RoutedEventArgs e)
        => RemoveRequested?.Invoke(this, EventArgs.Empty);

    private void OnSaveClick(object? sender, RoutedEventArgs e)
        => SaveRequested?.Invoke(this, EventArgs.Empty);
}
