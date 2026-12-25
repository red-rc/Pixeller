using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using System;

namespace Pixeller.UI;

public class PalettePickerColorView : PaletteColorView
{
    protected override Type StyleKeyOverride => typeof(PalettePickerColorView);

    private Button? _resetBtn;
    private Button? _removeBtn;

    public event EventHandler? ResetRequested;
    public event EventHandler? RemoveRequested;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);

        _resetBtn?.Click -= OnResetClick;
        _removeBtn?.Click -= OnRemoveClick;

        _resetBtn = e.NameScope.Find<Button>("PART_ResetBtn");
        _removeBtn = e.NameScope.Find<Button>("PART_RemoveBtn");

        _resetBtn?.Click += OnResetClick;
        _removeBtn?.Click += OnRemoveClick;
    }

    private void OnResetClick(object? sender, RoutedEventArgs e)
        => ResetRequested?.Invoke(this, EventArgs.Empty);

    private void OnRemoveClick(object? sender, RoutedEventArgs e)
        => RemoveRequested?.Invoke(this, EventArgs.Empty);
}
