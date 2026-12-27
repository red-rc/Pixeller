using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Pixeller;

/// <summary>
/// Applies the app-wide text rendering experiment to every TopLevel (windows, popups, tooltips).
/// Avalonia 12 exposes text rendering options via the TextOptions attached accessors
/// (see TextOptions.SetTextOptions) rather than a styled property on Visual;
/// this attached property bridges the application style to each TopLevel's text options.
/// </summary>
public class GlobalTextOptions
{
    public static readonly AttachedProperty<bool> ApplyProperty =
        AvaloniaProperty.RegisterAttached<GlobalTextOptions, TopLevel, bool>("Apply");

    static GlobalTextOptions()
    {
        ApplyProperty.Changed.AddClassHandler<TopLevel>((topLevel, e) =>
        {
            if (e.NewValue is not true) return;

            TextOptions.SetTextOptions(topLevel, new TextOptions
            {
                // Antialias = grayscale antialiasing (removes colored subpixel fringes).
                // Switch to TextRenderingMode.Alias for no antialiasing at all.
                TextRenderingMode = TextRenderingMode.Unspecified,
                TextHintingMode = TextHintingMode.Strong,
                BaselinePixelAlignment = BaselinePixelAlignment.Aligned,
            });
        });
    }

    public static bool GetApply(TopLevel topLevel) => topLevel.GetValue(ApplyProperty);
    public static void SetApply(TopLevel topLevel, bool value) => topLevel.SetValue(ApplyProperty, value);
}
