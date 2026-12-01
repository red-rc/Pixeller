using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Pixeller.UI;

public class ThumbnailImage : Avalonia.Controls.Image
{
    public static readonly StyledProperty<BitmapInterpolationMode> InterpolationModeProperty =
        AvaloniaProperty.Register<ThumbnailImage, BitmapInterpolationMode>(nameof(InterpolationMode));

    public BitmapInterpolationMode InterpolationMode
    {
        get => GetValue(InterpolationModeProperty);
        set => SetValue(InterpolationModeProperty, value);
    }

    static ThumbnailImage() => InterpolationModeProperty.Changed.AddClassHandler<ThumbnailImage>((image, _) => image.Apply());
    public ThumbnailImage() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);

    private void Apply() => RenderOptions.SetBitmapInterpolationMode(this, InterpolationMode);
}
