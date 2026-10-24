using Avalonia;
using Pixeller.Models.Canvas;
using System;
using System.Numerics;

namespace Pixeller.Rendering;

/// <summary>
/// The single source of truth for canvas geometry. The image shader, the grid,
/// the hover rectangle and the hover hit-testing all use these float operations,
/// so they cannot disagree about where a source-pixel cell starts.
/// </summary>
internal readonly struct PixelCanvasLayout(Size viewport, int modelW, int modelH, double scale, Vector2 offset, double renderScaling)
{
    public Size Viewport { get; } = viewport;
    public int ModelW { get; } = modelW;
    public int ModelH { get; } = modelH;
    public double Scale { get; } = scale;
    public Vector2 Offset { get; } = offset;
    public double RenderScaling { get; } = renderScaling > 0 ? renderScaling : 1;

    public double ImageW => ModelW * Scale;
    public double ImageH => ModelH * Scale;
    public double OriginX => (Viewport.Width - ImageW) / 2 + Offset.X;
    public double OriginY => (Viewport.Height - ImageH) / 2 + Offset.Y;

    public float OriginDeviceX => (float)(OriginX * RenderScaling);
    public float OriginDeviceY => (float)(OriginY * RenderScaling);
    public float ScaleDevice => (float)(Scale * RenderScaling);

    public static float SnapDevice(float value) => MathF.Floor(value + 0.5f);

    public static float CellAt(float deviceCoord, float origin, float scale)
    {
        if (scale <= 0)
            return 0;

        var cell = MathF.Floor((deviceCoord - origin) / scale);
        var start = origin + cell * scale;

        if (deviceCoord < SnapDevice(start))
            cell -= 1;
        else if (deviceCoord >= SnapDevice(start + scale))
            cell += 1;

        return cell;
    }

    public float CellToDipX(int cell) =>
        SnapDevice(OriginDeviceX + cell * ScaleDevice) / (float)RenderScaling;

    public float CellToDipY(int cell) =>
        SnapDevice(OriginDeviceY + cell * ScaleDevice) / (float)RenderScaling;

    public double SrcToDipX(double srcX) => OriginX + srcX * Scale;

    public double SrcToDipY(double srcY) => OriginY + srcY * Scale;

    public int CellXAt(Point point)
    {
        var device = (float)(point.X * RenderScaling);
        return (int)CellAt(device, OriginDeviceX, ScaleDevice);
    }

    public int CellYAt(Point point)
    {
        var device = (float)(point.Y * RenderScaling);
        return (int)CellAt(device, OriginDeviceY, ScaleDevice);
    }

    public PixelPoint? PixelAt(Point point)
    {
        if (ModelW <= 0 || ModelH <= 0 || Scale <= 0)
            return null;

        if (Scale < 1)
        {
            // Below 1x cell edges are closer than one DIP and snapping them
            // would make several cells share a boundary. Hit-testing stays
            // continuous; the image is drawn with the same continuous layout.
            var imageLeft = OriginX;
            var imageTop = OriginY;
            var imageRight = OriginX + ImageW;
            var imageBottom = OriginY + ImageH;

            if (point.X < imageLeft || point.Y < imageTop ||
                point.X >= imageRight || point.Y >= imageBottom)
                return null;

            var srcX = (int)Math.Floor((point.X - imageLeft) / Scale);
            var srcY = (int)Math.Floor((point.Y - imageTop) / Scale);

            if ((uint)srcX >= (uint)ModelW || (uint)srcY >= (uint)ModelH)
                return null;

            return new PixelPoint(srcX, srcY);
        }

        var left = CellToDipX(0);
        var top = CellToDipY(0);
        var right = CellToDipX(ModelW);
        var bottom = CellToDipY(ModelH);

        if (point.X < left || point.Y < top || point.X >= right || point.Y >= bottom)
            return null;

        var x = CellXAt(point);
        var y = CellYAt(point);

        if ((uint)x >= (uint)ModelW || (uint)y >= (uint)ModelH)
            return null;

        return new PixelPoint(x, y);
    }

    public static PixelCanvasLayout Create(
        PixelModel model,
        ICanvasContext context,
        double renderScaling) =>
        new(
            context.Bounds.Size,
            model.Width,
            model.Height,
            context.Scale,
            context.Offset,
            renderScaling);
}
