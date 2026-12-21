using Pixeller.AppServices;
using Pixeller.AppServices.Canvas;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Pixeller.Helpers;

public static class LayerNameHelper
{
    private static readonly string Copy = LocalizationService.Get("Copy");
    private static readonly string Prefix = $"{LocalizationService.Get("Layer")} ";
    private static readonly string CopySuffix = $" - {Copy} (";

    public static string GetNewLayerName(LayerManager layerManager)
    {
        var used = new HashSet<int>();

        foreach (var layer in layerManager.Layers)
        {
            if (layer.Name is not { } name || !name.StartsWith(Prefix, StringComparison.Ordinal)) continue;
            if (!int.TryParse(name.AsSpan(Prefix.Length), out var number) || number < 1) continue;
            if (name == $"{Prefix}{number}")
                used.Add(number);
        }

        var index = 1;
        while (used.Contains(index))
            index++;

        return $"{Prefix}{index}";
    }

    public static string GetLayerName(LayerManager layerManager, string baseName)
    {
        string name;

        var trimmedName = baseName.Trim();
        if (!NameExists(layerManager, trimmedName)) return trimmedName;

        if (!trimmedName.Contains(CopySuffix))
        {
            name = trimmedName.EndsWith($" - {Copy}") ? $"{trimmedName} (2)" : $"{trimmedName} - {Copy}";

            var copyCount = 1;
            while (NameExists(layerManager, name))
            {
                if (name.EndsWith($" - {Copy}"))
                {
                    copyCount++;
                    name = $"{name} ({copyCount})";
                }
                else
                    IncreaseIndex(layerManager, ref name);
            }
        }

        else
        {
            name = trimmedName;
            IncreaseIndex(layerManager, ref name);
        }

        return name;
    }

    private static void IncreaseIndex(LayerManager layerManager, ref string name)
    {
        if (name.EndsWith(')') && int.TryParse(name.AsSpan(name.LastIndexOf(CopySuffix) + CopySuffix.Length,
                name.Length - name.LastIndexOf(CopySuffix) - CopySuffix.Length - 1), out var copyNumber))
        {
            while (NameExists(layerManager, name))
            {
                copyNumber++;
                name = $"{name[..(name.LastIndexOf(CopySuffix) + CopySuffix.Length)]}{copyNumber})";
            }
        }
    }

    private static bool NameExists(LayerManager layerManager, string name)
        => layerManager.Layers.Any(l => l.Name == name);
}
