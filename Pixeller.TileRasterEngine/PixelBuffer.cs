namespace Pixeller.TileRasterEngine;

public static class PixelBuffer
{
    /// <summary>Crops or zero-pads an RGBA buffer to the destination size (top-left anchored). Does not scale. The caller owns the returned buffer.</summary>
    public static byte[] Resize(byte[] src, int srcW, int srcH, int dstW, int dstH)
    {
        if (dstW <= 0 || dstH <= 0 || (long)dstW * dstH * 4 > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(dstW), "Destination pixel buffer exceeds the supported size.");

        var copyWidth = Math.Min(srcW, dstW);
        var copyHeight = Math.Min(srcH, dstH);
        var dst = new byte[(long)dstW * dstH * 4];
        for (var y = 0; y < copyHeight; y++)
        {
            Buffer.BlockCopy(src, y * srcW * 4, dst, y * dstW * 4, copyWidth * 4);
        }
        return dst;
    }
}
