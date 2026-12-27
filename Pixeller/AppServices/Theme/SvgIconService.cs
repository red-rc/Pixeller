using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace Pixeller.AppServices.Theme;

public static class SvgIconService
{
    public static DrawingImage Load(string avaresRelativePath)
    {
        var uri = new Uri(avaresRelativePath, UriKind.Absolute);
        using var src = AssetLoader.Open(uri);
        var doc = XDocument.Load(src, LoadOptions.None);
        var root = doc.Root
            ?? throw new InvalidOperationException($"Empty SVG: {avaresRelativePath}");
        if (root.Name.LocalName != "svg")
            throw new InvalidOperationException($"Unsupported SVG root <{root.Name.LocalName}> in {avaresRelativePath}");

        ValidateAttributes(root, ["width", "height", "viewBox"], avaresRelativePath);
        var viewBoxText = root.Attribute("viewBox")?.Value
            ?? throw new InvalidOperationException($"Missing viewBox in {avaresRelativePath}");
        var viewBox = ParseViewBox(viewBoxText, avaresRelativePath);
        if (viewBox.Width <= 0 || viewBox.Height <= 0)
            throw new InvalidOperationException($"Invalid viewBox '{viewBoxText}' in {avaresRelativePath}");

        var brushes = new Dictionary<string, ImmutableSolidColorBrush>(StringComparer.Ordinal);
        var drawings = new List<Drawing>();
        foreach (var child in root.Elements())
            ConvertSvgElement(child, Matrix.Identity, drawings, brushes, avaresRelativePath);

        Drawing drawing;
        if (drawings.Count == 1)
        {
            drawing = drawings[0];
        }
        else
        {
            var group = new DrawingGroup();
            foreach (var d in drawings)
                group.Children.Add(d);
            drawing = group;
        }

        return new DrawingImage { Drawing = drawing, Viewbox = viewBox };
    }

    private static void ConvertSvgElement(
        XElement element,
        Matrix parentTransform,
        List<Drawing> dst,
        Dictionary<string, ImmutableSolidColorBrush> brushes,
        string srcName)
    {
        switch (element.Name.LocalName)
        {
            case "g":
                ValidateAttributes(element, ["transform"], srcName);
                var groupTransform = ParseTransform(element.Attribute("transform")?.Value, srcName);
                var combined = groupTransform * parentTransform;
                foreach (var child in element.Elements())
                    ConvertSvgElement(child, combined, dst, brushes, srcName);
                break;

            case "path":
            case "rect":
            case "circle":
                var geometry = element.Name.LocalName switch
                {
                    "path" => CreateSvgPathGeometry(element, srcName),
                    "rect" => CreateSvgRectGeometry(element, srcName),
                    _ => CreateSvgCircleGeometry(element, srcName)
                };

                var fill = CreateSvgFillBrush(element, brushes, srcName);
                var pen = CreateSvgPen(element, brushes, srcName);
                if (fill is null && pen is null)
                    throw new InvalidOperationException($"Element <{element.Name.LocalName}> has no fill or stroke in {srcName}");

                var drawing = new GeometryDrawing { Geometry = geometry, Brush = fill, Pen = pen };
                var localTransform = ParseTransform(element.Attribute("transform")?.Value, srcName);
                var transform = localTransform * parentTransform;
                if (transform.IsIdentity)
                {
                    dst.Add(drawing);
                }
                else
                {
                    var wrapper = new DrawingGroup { Transform = new MatrixTransform(transform) };
                    wrapper.Children.Add(drawing);
                    dst.Add(wrapper);
                }
                break;

            default:
                throw new InvalidOperationException($"Unsupported SVG element <{element.Name.LocalName}> in {srcName}");
        }
    }

    private static Geometry CreateSvgPathGeometry(XElement element, string srcName)
    {
        ValidateAttributes(element,
            ["d", "fill", "fill-rule", "stroke", "stroke-width", "stroke-linecap", "stroke-linejoin", "transform"], srcName);
        var data = element.Attribute("d")?.Value
            ?? throw new InvalidOperationException($"Missing path d in {srcName}");
        var fillRule = element.Attribute("fill-rule")?.Value;
        if (fillRule is not null and not "evenodd")
            throw new InvalidOperationException($"Unsupported fill-rule '{fillRule}' in {srcName}");

        // Avalonia StreamGeometry.Parse uses EvenOdd by default, matching the authored icon paths.
        try
        {
            return Geometry.Parse(data);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Invalid path data in {srcName}", ex);
        }
    }

    private static RectangleGeometry CreateSvgRectGeometry(XElement element, string srcName)
    {
        ValidateAttributes(element,
            ["x", "y", "width", "height", "rx", "fill", "stroke", "stroke-width", "transform"], srcName);
        var rect = new Rect(
            ParseSvgDouble(element.Attribute("x")?.Value, 0, srcName),
            ParseSvgDouble(element.Attribute("y")?.Value, 0, srcName),
            ParseSvgDouble(element.Attribute("width")?.Value, 0, srcName),
            ParseSvgDouble(element.Attribute("height")?.Value, 0, srcName));
        if (rect.Width <= 0 || rect.Height <= 0)
            throw new InvalidOperationException($"Invalid rect size {rect} in {srcName}");
        var rx = ParseSvgDouble(element.Attribute("rx")?.Value, 0, srcName);
        return rx > 0 ? new RectangleGeometry(rect, rx, rx) : new RectangleGeometry(rect);
    }

    private static EllipseGeometry CreateSvgCircleGeometry(XElement element, string srcName)
    {
        ValidateAttributes(element, ["cx", "cy", "r", "fill", "stroke", "stroke-width", "transform"], srcName);
        var cx = ParseSvgDouble(element.Attribute("cx")?.Value, 0, srcName);
        var cy = ParseSvgDouble(element.Attribute("cy")?.Value, 0, srcName);
        var r = ParseSvgDouble(element.Attribute("r")?.Value, 0, srcName);
        return r <= 0
            ? throw new InvalidOperationException($"Invalid circle radius {r} in {srcName}")
            : new EllipseGeometry(new Rect(cx - r, cy - r, 2 * r, 2 * r));
    }

    private static ImmutableSolidColorBrush? CreateSvgFillBrush(
        XElement element, Dictionary<string, ImmutableSolidColorBrush> brushes, string srcName)
    {
        var fill = element.Attribute("fill")?.Value
            ?? throw new InvalidOperationException($"Missing fill attribute in {srcName}");
        return fill == "none" ? null : GetSvgBrush(fill, brushes, srcName);
    }

    private static ImmutablePen? CreateSvgPen(
        XElement element, Dictionary<string, ImmutableSolidColorBrush> brushes, string srcName)
    {
        var stroke = element.Attribute("stroke")?.Value;
        if (stroke is null or "none")
            return null;

        var brush = GetSvgBrush(stroke, brushes, srcName);
        var thickness = ParseSvgDouble(element.Attribute("stroke-width")?.Value, 1, srcName);
        if (thickness <= 0)
            throw new InvalidOperationException($"Invalid stroke-width {thickness} in {srcName}");

        var lineCap = (element.Attribute("stroke-linecap")?.Value) switch
        {
            null or "butt" => PenLineCap.Flat,
            "round" => PenLineCap.Round,
            "square" => PenLineCap.Square,
            var other => throw new InvalidOperationException($"Unsupported stroke-linecap '{other}' in {srcName}")
        };

        var lineJoin = (element.Attribute("stroke-linejoin")?.Value) switch
        {
            null or "miter" => PenLineJoin.Miter,
            "round" => PenLineJoin.Round,
            "bevel" => PenLineJoin.Bevel,
            var other => throw new InvalidOperationException($"Unsupported stroke-linejoin '{other}' in {srcName}")
        };

        return new ImmutablePen(brush, thickness, null, lineCap, lineJoin, 4);
    }

    private static ImmutableSolidColorBrush GetSvgBrush(
        string colorText, Dictionary<string, ImmutableSolidColorBrush> brushes, string srcName)
    {
        if (brushes.TryGetValue(colorText, out var existing))
            return existing;

        Color color;
        try
        {
            color = Color.Parse(colorText);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Invalid colour '{colorText}' in {srcName}", ex);
        }

        var brush = new ImmutableSolidColorBrush(color);
        brushes[colorText] = brush;
        return brush;
    }

    private static Matrix ParseTransform(string? transform, string srcName)
    {
        if (string.IsNullOrWhiteSpace(transform))
            return Matrix.Identity;

        var matrix = Matrix.Identity;
        var pos = 0;
        while (pos < transform.Length)
        {
            while (pos < transform.Length && char.IsWhiteSpace(transform[pos]))
                pos++;
            if (pos >= transform.Length)
                break;

            var nameStart = pos;
            while (pos < transform.Length && char.IsLetter(transform[pos]))
                pos++;
            var name = transform[nameStart..pos];

            while (pos < transform.Length && char.IsWhiteSpace(transform[pos]))
                pos++;
            if (pos >= transform.Length || transform[pos] != '(')
                throw new InvalidOperationException($"Malformed transform '{transform}' in {srcName}");
            pos++;

            var argsStart = pos;
            while (pos < transform.Length && transform[pos] != ')')
                pos++;
            if (pos >= transform.Length)
                throw new InvalidOperationException($"Malformed transform '{transform}' in {srcName}");
            var args = ParseSvgNumbers(transform[argsStart..pos], srcName);
            pos++;

            var current = name switch
            {
                "translate" when args.Length == 1 => Matrix.CreateTranslation(args[0], 0),
                "translate" when args.Length == 2 => Matrix.CreateTranslation(args[0], args[1]),
                "scale" when args.Length == 1 => Matrix.CreateScale(args[0], args[0]),
                "scale" when args.Length == 2 => Matrix.CreateScale(args[0], args[1]),
                "rotate" when args.Length == 1 => Matrix.CreateRotation(args[0] * Math.PI / 180.0),
                "rotate" when args.Length == 3 => Matrix.CreateRotation(args[0] * Math.PI / 180.0, new Point(args[1], args[2])),
                _ => throw new InvalidOperationException($"Unsupported transform '{name}' in {srcName}")
            };
            matrix = current * matrix;
        }

        return matrix;
    }

    private static double[] ParseSvgNumbers(string text, string srcName)
    {
        var parts = text.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var result = new double[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out result[i]))
                throw new InvalidOperationException($"Invalid number '{parts[i]}' in {srcName}");
        }
        return result;
    }

    private static double ParseSvgDouble(string? text, double fallback, string srcName)
    {
        return text is null
            ? fallback
            : !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? throw new InvalidOperationException($"Invalid number '{text}' in {srcName}")
            : value;
    }

    private static Rect ParseViewBox(string text, string srcName)
    {
        var nums = ParseSvgNumbers(text, srcName);
        return nums.Length != 4
            ? throw new InvalidOperationException($"Invalid viewBox '{text}' in {srcName}")
            : new Rect(nums[0], nums[1], nums[2], nums[3]);
    }

    private static void ValidateAttributes(XElement element, string[] allowed, string srcName)
    {
        foreach (var attr in element.Attributes())
        {
            if (attr.IsNamespaceDeclaration)
                continue;
            if (!allowed.Contains(attr.Name.LocalName))
                throw new InvalidOperationException($"Unsupported attribute '{attr.Name.LocalName}' on <{element.Name.LocalName}> in {srcName}");
        }
    }
}
