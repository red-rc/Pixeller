using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Pixeller;

public class KeyboardLockBehavior
{
    public static readonly AttachedProperty<bool> IsKeyboardLockedProperty =
        AvaloniaProperty.RegisterAttached<KeyboardLockBehavior, InputElement, bool>("IsKeyboardLocked");

    static KeyboardLockBehavior() => IsKeyboardLockedProperty.Changed.AddClassHandler<InputElement>(OnIsKeyboardLockedChanged);

    public static bool GetIsKeyboardLocked(InputElement element) => element.GetValue(IsKeyboardLockedProperty);
    public static void SetIsKeyboardLocked(InputElement element, bool value) => element.SetValue(IsKeyboardLockedProperty, value);

    private static void OnIsKeyboardLockedChanged(InputElement element, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            element.AddHandler(InputElement.KeyDownEvent, BlockEvent, RoutingStrategies.Tunnel);
            element.AddHandler(InputElement.TextInputEvent, BlockEvent, RoutingStrategies.Tunnel);
        }
        else
        {
            element.RemoveHandler(InputElement.KeyDownEvent, BlockEvent);
            element.RemoveHandler(InputElement.TextInputEvent, BlockEvent);
        }
    }

    private static void BlockEvent(object? sender, RoutedEventArgs e)
    {
        if (e is KeyEventArgs { Key: Key.Tab }) return;
        e.Handled = true;
    }
}
