using Avalonia;
using Avalonia.Media;
using Pixeller.AppServices.Bitmap;

namespace Pixeller.UI;

public static class ThumbnailBackground
{
    private const double CellSize = 6;
    public static IBrush Brush => field ??= Create();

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
