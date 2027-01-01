using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Pixeller.AppServices;
using Pixeller.TileRasterEngine;
using Pixeller.TileRasterEngine.Tiles;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Pixeller.Helpers;

internal interface IMipPrewarmHost
{
    void SetPrewarmState(TilePrewarmState? state);
}

internal static class MipPrewarmHelper
{
    private const int FrameDelayMs = 16;
    private const int TimeoutMs = 5000;

    private static readonly Lock HostGate = new();
    private static WeakReference<IMipPrewarmHost>? _host;
    private static Task? _inFlightPrewarm;

    public static void Register(IMipPrewarmHost host)
    {
        lock (HostGate)
            _host = new WeakReference<IMipPrewarmHost>(host);
    }

    public static void Unregister(IMipPrewarmHost host)
    {
        lock (HostGate)
        {
            if (_host is not null && _host.TryGetTarget(out var current) && ReferenceEquals(current, host))
                _host = null;
        }
    }

    private static IMipPrewarmHost? GetHost()
    {
        lock (HostGate)
            return _host is not null && _host.TryGetTarget(out var host) ? host : null;
    }

    internal static Task PrewarmAsync(LayerPixels pixels)
    {
        lock (HostGate)
        {
            if (_inFlightPrewarm is { IsCompleted: false } inFlight)
                return inFlight;

            var task = PrewarmCoreAsync(pixels);
            if (!task.IsCompleted)
                _inFlightPrewarm = task;

            return task;
        }
    }

    private static async Task PrewarmCoreAsync(LayerPixels pixels)
    {
        try
        {
            var settings = Services.Settings;
            if (settings is null ||
                settings.InterpolationMode is not (BitmapInterpolationMode.MediumQuality or BitmapInterpolationMode.HighQuality))
                return;

            var host = GetHost();
            if (host is not Visual visual || !visual.IsAttachedToVisualTree())
                return;

            var state = new TilePrewarmState(pixels);
            if (state.TileCount == 0) return;

            host.SetPrewarmState(state);
            try
            {
                var completion = state.Completion;
                var overall = completion.WaitAsync(TimeSpan.FromMilliseconds(TimeoutMs));
                while (!overall.IsCompleted)
                {
                    if (!ReferenceEquals(GetHost(), host) || !visual.IsAttachedToVisualTree())
                        return;

                    visual.InvalidateVisual();
                    try { await completion.WaitAsync(TimeSpan.FromMilliseconds(FrameDelayMs)); }
                    catch (TimeoutException) { }
                }

                try { await overall; }
                catch (TimeoutException) { }
            }
            finally
            {
                host.SetPrewarmState(null);
            }
        }
        catch { }
        finally
        {
            lock (HostGate)
                _inFlightPrewarm = null;
        }
    }
}
