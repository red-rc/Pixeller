namespace Pixeller.TileRasterEngine;

public static class PixelBuffer
{
    // Crops or zero-pads an RGBA buffer to the destination size (top-left anchored). Does not scale.
    public static byte[] Resize(byte[] src, int srcW, int srcH, int dstW, int dstH)
    {
        if (dstW <= 0 || dstH <= 0 || (long)dstW * dstH * 4 > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(dstW), "Destination pixel buffer exceeds the supported size.");

        var copyW = Math.Min(srcW, dstW);
        var copyH = Math.Min(srcH, dstH);
        var dst = new byte[(long)dstW * dstH * 4];

        for (var y = 0; y < copyH; y++)
            Buffer.BlockCopy(src, y * srcW * 4, dst, y * dstW * 4, copyW * 4);

        return dst;
    }
}
