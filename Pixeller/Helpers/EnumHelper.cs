using Pixeller.AppServices;
using System;

namespace Pixeller.Helpers;

public static class EnumHelper
{
    public static T StringToEnum<T>(string value) where T : struct, Enum
    {
        return Enum.TryParse<T>(value, ignoreCase: false, out var result)
            ? result
            : throw new ArgumentException($"{LocalizationService.Get("UnknownValue")} '{value}' " +
            $"{LocalizationService.Get("ForEnum")} {typeof(T).Name}");
    }
}