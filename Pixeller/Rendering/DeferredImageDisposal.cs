using SkiaSharp;
using System;
using System.Collections.Generic;

namespace Pixeller.Rendering;

/// <summary>
/// Frees Skia images some time after they are replaced. The UI thread can run a
/// frame or two ahead of the render thread, which may still be drawing (or
/// uploading) an image that was just retired; freeing it immediately crashes
/// inside Skia. A short delay covers that window.
/// </summary>
internal static class DeferredImageDisposal
{
    private const long DelayMs = 1500;

    private static readonly List<(SKImage Image, long At)> Queue = [];
    private static readonly HashSet<SKImage> Enqueued = new(ReferenceEqualityComparer.Instance);

    public static void Enqueue(SKImage image)
    {
        lock (Queue)
        {
            if (!Enqueued.Add(image))
                return;

            Queue.Add((image, Environment.TickCount64));
        }
    }

    public static void Flush()
    {
        lock (Queue)
        {
            if (Queue.Count == 0)
                return;

            var now = Environment.TickCount64;
            for (var i = Queue.Count - 1; i >= 0; i--)
            {
                var entry = Queue[i];
                if (now - entry.At < DelayMs)
                    continue;

                Enqueued.Remove(entry.Image);
                entry.Image.Dispose();
                Queue.RemoveAt(i);
            }
        }
    }
}
