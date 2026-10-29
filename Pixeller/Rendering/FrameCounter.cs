using System;

namespace Pixeller.Rendering;

/// <summary>Smoothed frames-per-second value for the developer overlay.</summary>
internal static class FrameCounter
{
    private static readonly object Gate = new();
    private static long _windowStart;
    private static int _frames;
    private static double _fps = 60;

    public static double Tick()
    {
        var now = Environment.TickCount64;
        lock (Gate)
        {
            if (_windowStart == 0)
                _windowStart = now;

            _frames++;
            var elapsed = now - _windowStart;
            if (elapsed >= 750)
            {
                _fps = _frames * 1000.0 / elapsed;
                _frames = 0;
                _windowStart = now;
            }

            return _fps;
        }
    }
}
