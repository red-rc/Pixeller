namespace Pixeller.TileRasterEngine.Tiles;

public interface ILayerSource
{
    // Render-only view of the layer pixels.
    // callers must not mutate or dispose it.
    LayerPixels Pixels { get; }
    int Width { get; }
    int Height { get; }
    float Opacity { get; }
    bool IsVisible { get; }
}
