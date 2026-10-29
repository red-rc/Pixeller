using Avalonia;
using Avalonia.Media;
using Pixeller.AppServices.Bitmap;

namespace Pixeller.UI;

/// <summary>
/// The checkerboard behind layer thumbnails. One shared tiled brush keeps it as
/// cheap as a normal background and uses the exact colours of the canvas checker.
/// </summary>
public static class ThumbnailBackground
{
    private const double CellSize = 6;
    private static IBrush? _brush;
    public static IBrush Brush => _brush ??= Create();

    private static ImageBrush Create()
    {
        var pixels = BitmapService.CreateCheckerBoardPixelData(2, 2);
        var bitmap = BitmapService.CreateBitmap(pixels, 2, 2);

        return new ImageBrush(bitmap)
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.Fill,
            DestinationRect = new RelativeRect(0, 0, CellSize, CellSize, RelativeUnit.Absolute),
        };
    }
}
