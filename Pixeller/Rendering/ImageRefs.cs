using SkiaSharp;
using System.Collections.Generic;

namespace Pixeller.Rendering;

/// <summary>
/// Reference counts for Skia images so tile caches can share level images (a
/// duplicated layer) without either side freeing what the other still draws.
/// </summary>
internal static class ImageRefs
{
    private static readonly Dictionary<SKImage, int> Counts = new(ReferenceEqualityComparer.Instance);
    private static readonly object Gate = new();

    public static void Add(SKImage image)
    {
        lock (Gate)
        {
            Counts.TryGetValue(image, out var count);
            Counts[image] = count + 1;
        }
    }

    public static void Release(SKImage image)
    {
        lock (Gate)
        {
            if (Counts.TryGetValue(image, out var count))
            {
                if (count > 1)
                {
                    Counts[image] = count - 1;
                    return;
                }

                Counts.Remove(image);
            }
        }

        DeferredImageDisposal.Enqueue(image);
    }
}
