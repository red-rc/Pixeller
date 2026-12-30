using Avalonia.Media;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Pixeller.Models.Canvas;

public enum PaletteQuantization { Octree, MedianCut, KMeans }

public sealed class PaletteColorChangedEventArgs(Color oldColor, Color newColor) : EventArgs
{
    public Color OldColor { get; } = oldColor;
    public Color NewColor { get; } = newColor;
}

public class Palette(List<Color> colors, PaletteQuantization? quantizationMethod = null, bool dither = false)
{
    public event EventHandler<PaletteColorChangedEventArgs>? ColorChanged;
    public event EventHandler? ColorsChanged;

    public List<Color> Colors
    {
        get => colors;
        set
        {
            colors = value;
            Cube = null;
        }
    }

    public void ReplaceColors(IReadOnlyList<Color> newColors)
    {
        Colors = [.. newColors];
        ColorsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void AddColor(Color color)
    {
        Colors.Add(color);
        Cube = null;
        ColorsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetColor(int index, Color newColor)
    {
        var oldColor = Colors[index];

        if (oldColor == newColor)
            return;

        Colors[index] = newColor;
        Cube = null;
        ColorChanged?.Invoke(this, new PaletteColorChangedEventArgs(oldColor, newColor));
    }

    public void RemoveColor(int index)
    {
        var oldColor = Colors[index];
        var newColor = index > 0 ? Colors[0] : Colors.FirstOrDefault(c => c != Colors[0]);

        Colors.RemoveAt(index);
        Cube = null;
        ColorChanged?.Invoke(this, new PaletteColorChangedEventArgs(oldColor, newColor));
    }

    public void RemoveColorsWhere(Func<Color, bool> predicate)
    {
        var removed = Colors.RemoveAll(color => predicate(color));
        if (removed > 0)
            Cube = null;

        // Removed entries are unused by layer pixels, so no ColorChanged/recoloring is needed.
    }

    public PaletteQuantization? QuantizationMethod { get; set; } = quantizationMethod;
    public bool Dither { get; set; } = dither;
    public Color[]? Cube { get; set; }
    public bool IsSetByUser { get; set; } = false;
}