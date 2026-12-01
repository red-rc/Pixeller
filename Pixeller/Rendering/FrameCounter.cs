using System;
using System.Threading;

namespace Pixeller.Rendering;

// Smoothed interval between render callbacks; not compositor-present FPS.
internal sealed class FrameCounter
{
    public static readonly FrameCounter Canvas = new();

    private readonly Lock _gate = new();
    private long _last;
    private double _fps = 60;

    public double Tick()
    {
        var now = Environment.TickCount64;
        lock (_gate)
        {
            var delta = now - _last;
            _last = now;

            // A pause between gestures is not a slow frame.
            if (delta is > 0 and < 250)
                _fps = _fps * 0.9 + 1000.0 / delta * 0.1;

            return _fps;
        }
    }
}
