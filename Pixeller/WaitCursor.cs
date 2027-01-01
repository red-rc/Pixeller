using Avalonia;
using Avalonia.Input;

namespace Pixeller;

public class WaitCursor
{
    private static readonly Cursor WaitCursorInstance = new(StandardCursorType.Wait);

    public static readonly AttachedProperty<bool> IsActiveProperty =
        AvaloniaProperty.RegisterAttached<WaitCursor, InputElement, bool>("IsActive");

    static WaitCursor() => IsActiveProperty.Changed.AddClassHandler<InputElement>(OnIsActiveChanged);

    public static bool GetIsActive(InputElement element) => element.GetValue(IsActiveProperty);
    public static void SetIsActive(InputElement element, bool value) => element.SetValue(IsActiveProperty, value);

    private static void OnIsActiveChanged(InputElement element, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            element.DetachedFromVisualTree -= OnElementDetached;
            element.DetachedFromVisualTree += OnElementDetached;
            element.Cursor = WaitCursorInstance;
        }
        else
            Clear(element);
    }

    public static void Clear(InputElement element)
    {
        element.DetachedFromVisualTree -= OnElementDetached;
        element.ClearValue(InputElement.CursorProperty);
    }

    private static void OnElementDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is InputElement element)
            Clear(element);
    }
}
