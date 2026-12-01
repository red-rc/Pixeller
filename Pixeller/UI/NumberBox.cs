using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System;

namespace Pixeller.UI;

public class NumberBox : NumericUpDown
{
    protected override Type StyleKeyOverride => typeof(NumericUpDown);
    private bool _suppressLastValidUpdate = false;
    private decimal _lastValidValue = 0m;

    public NumberBox()
    {
        ShowButtonSpinner = false;

        if (Value.HasValue) _lastValidValue = Value.Value;

        this.GetObservable(ValueProperty).Subscribe(val =>
        {
            if (_suppressLastValidUpdate) return;
            if (val.HasValue) _lastValidValue = val.Value;
        });
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);

        var textBox = e.NameScope.Find<TextBox>("PART_TextBox");
        if (textBox is null) return;

        textBox.TextChanged += (s, ev) =>
        {
            if (string.IsNullOrWhiteSpace(textBox.Text))
            {
                _suppressLastValidUpdate = true;
                Value = Minimum;
                _suppressLastValidUpdate = false;

                Dispatcher.UIThread.Post(() =>
                {
                    try { textBox.SelectAll(); } catch { }
                }, DispatcherPriority.Background);
            }
        };
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        if (!Value.HasValue || Value < Minimum) Value = _lastValidValue;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        var topLevel = TopLevel.GetTopLevel(this);
        topLevel?.AddHandler(PointerPressedEvent, OnTopLevelPointerPressed, RoutingStrategies.Tunnel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);

        var topLevel = TopLevel.GetTopLevel(this);
        topLevel?.RemoveHandler(PointerPressedEvent, OnTopLevelPointerPressed);
    }

    private void OnTopLevelPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual visual && this.IsVisualAncestorOf(visual)) return;
        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
    }
}