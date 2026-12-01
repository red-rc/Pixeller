using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System;

namespace Pixeller.UI;

/// <summary>
/// so a row costs one image draw. A BoxShadow on each row would create an offscreen
/// blur surface per row on every frame, which is what made the layer panel lag.
/// </summary>

public class ThumbnailShadow : Decorator
{
    public static readonly StyledProperty<BoxShadows> ShadowProperty =
        AvaloniaProperty.Register<ThumbnailShadow, BoxShadows>(nameof(Shadow));

    public BoxShadows Shadow
    {
        get => GetValue(ShadowProperty);
        set => SetValue(ShadowProperty, value);
    }

    private static CacheKey? _currentKey;
    private static RenderTargetBitmap? _current;

    static ThumbnailShadow() => AffectsRender<ThumbnailShadow>(ShadowProperty, PaddingProperty);

    public override void Render(DrawingContext context)
    {
        var shape = new Rect(Bounds.Size).Deflate(Padding);
        if (shape.Width <= 0 || shape.Height <= 0) return;

        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var bitmap = GetShadowBitmap(Bounds.Size, scale);

        if (bitmap is not null)
            context.DrawImage(bitmap, new Rect(Bounds.Size));
    }

    private RenderTargetBitmap? GetShadowBitmap(Size bounds, double scale)
    {
        if (Shadow.Count == 0) return null;

        var key = new CacheKey(bounds, Padding, scale, Shadow);
        if (_current is not null && _currentKey == key) return _current;

        var pixelW = Math.Max(1, (int)Math.Ceiling(bounds.Width * scale));
        var pixelH = Math.Max(1, (int)Math.Ceiling(bounds.Height * scale));
        var dpi = new Vector(96 * scale, 96 * scale);

        var bitmap = new RenderTargetBitmap(new PixelSize(pixelW, pixelH), dpi);

        using (var shadowContext = bitmap.CreateDrawingContext())
            shadowContext.DrawRectangle(null, null, new Rect(bounds).Deflate(Padding), 0, 0, Shadow);

        _currentKey = key;
        _current = bitmap;

        return bitmap;
    }

    private readonly record struct CacheKey(Size Bounds, Thickness Padding, double Scale, BoxShadows Shadow);
}
