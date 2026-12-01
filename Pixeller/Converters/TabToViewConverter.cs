using Avalonia.Data.Converters;
using Pixeller.Controls.Settings;
using System;
using System.Globalization;

namespace Pixeller.Converters;

public class TabToViewConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is int index
            ? index switch
            {
                0 => new GeneralView(),
                1 => new AppearanceView(),
                2 => new CanvasView(),
                _ => null,
            }
            : null;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}
