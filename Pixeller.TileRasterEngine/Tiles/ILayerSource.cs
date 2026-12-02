namespace Pixeller.TileRasterEngine.Tiles;

public interface ILayerSource
{
    /// <summary>
    /// Render-only view of the layer pixels. 
    /// The layer owns the buffer; 
    /// callers must not mutate or dispose it.
    /// </summary>
    LayerPixels Pixels { get; }
    int Width { get; }
    int Height { get; }
    float Opacity { get; }
    bool IsVisible { get; }
}
