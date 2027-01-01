using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Pixeller.TileRasterEngine.Tiles;
using System.Diagnostics;
using SkiaSharp;

namespace Pixeller.TileRasterEngine;

// Snapshots the textured tiles of a layer so the GPU mip chains can be built in small leases before the editor draws.
public sealed class TilePrewarmState
{
    private readonly List<TileTexture> _textures = [];
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TilePrewarmState(LayerPixels pixels)
    {
        foreach (var (_, _, tile) in pixels.Grid.Entries())
        {
            if (tile.TileKind != TileData.Kind.Textured)
                continue;

            if (tile.Texture is { } texture)
                _textures.Add(texture);
        }
    }

    public Task Completion => _completion.Task;
    public int TileCount => _textures.Count;

    private int _processed;

    internal void AdvanceSlice(GRContext context, int maxTiles)
    {
        if (_completion.Task.IsCompleted)
            return;

        var end = Math.Min(_textures.Count, _processed + maxTiles);
        var sliceStart = _processed;
        var elapsed = Stopwatch.StartNew();
        while (_processed < end)
        {
            using var _ = _textures[_processed].AcquireMipmapped(context);
            _processed++;

            if (_processed > sliceStart && elapsed.ElapsedMilliseconds > 6)
                break;
        }

        if (_processed >= _textures.Count)
            _completion.TrySetResult();
    }

    public void Abandon() => _completion.TrySetResult();
}

// One per frame: acquires the Skia lease and uploads a bounded slice, never throwing into the compositor.
public sealed class TilePrewarmOperation(TilePrewarmState state) : ICustomDrawOperation
{
    public Rect Bounds => new(0, 0, 1, 1);

    public bool HitTest(Point p) => false;
    public bool Equals(ICustomDrawOperation? other) => false;
    public void Dispose() { }

    public void Render(ImmediateDrawingContext context)
    {
        var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
        if (feature is null)
        {
            state.Abandon();
            return;
        }

        using var lease = feature.Lease();
        var grContext = lease.GrContext;
        if (grContext is null)
        {
            state.Abandon();
            return;
        }

        try
        {
            state.AdvanceSlice(grContext, 16);
        }
        catch
        {
            state.Abandon();
        }
    }
}
