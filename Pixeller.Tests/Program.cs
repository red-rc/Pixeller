using Avalonia;
using Avalonia.Media.Imaging;
using Pixeller.AppServices.Bitmap;
using Pixeller.AppServices.Canvas;
using Pixeller.Models.Canvas;
using Pixeller.TileRasterEngine;
using Pixeller.TileRasterEngine.Tiles;
using ReactiveUI.Builder;
using SkiaSharp;
using System.Diagnostics;
using System.Numerics;

// Headless checks of the layer pipeline: no window, no Avalonia UI.
// Run with: dotnet run --project Pixeller.Tests -c Release

// ReactiveUI 26 installs its registrations explicitly. The VMs under test use
// WhenAnyValue/ToProperty, which resolves ICreatesObservableForProperty from
// the Splat locator; without this the first EditorVM constructor throws.
// Core services are enough here because nothing subscribes through Avalonia.
RxAppBuilder.CreateReactiveUIBuilder()
    .WithCoreServices()
    .BuildApp();

var failures = 0;

void Run(string name, Action test)
{
    var started = Stopwatch.GetTimestamp();
    try
    {
        test();
        Console.WriteLine($"OK    {name} ({Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms)");
    }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"FAIL  {name}: {ex.Message}");
    }
}

static void PaintRect(TileGrid grid, PixelRect rect, SKColor color)
    => TilePainter.PaintPixels(grid, Points(rect), color);

static void EraseRect(TileGrid grid, PixelRect rect)
    => TilePainter.ErasePixels(grid, Points(rect));

static List<PixelPoint> Points(PixelRect rect)
{
    var points = new List<PixelPoint>(Math.Max(0, rect.Width * rect.Height));
    for (var y = rect.Y; y < rect.Bottom; y++)
    {
        for (var x = rect.X; x < rect.Right; x++)
            points.Add(new PixelPoint(x, y));
    }

    return points;
}

Run("tile 512 constants and border", () =>
{
    if (TileGrid.TileSize != 256 || TileGrid.Border != 4 || TileGrid.TextureSize != 264)
        throw new InvalidOperationException("tile geometry constants drifted");
});

Run("tile import classifies empty, solid and textured", () =>
{
    const int width = 600;
    const int height = 300;
    var data = new byte[width * height * 4];

    // Tile (0,0): empty. Tile (1,0): solid red. Tile (2,0): textured gradient.
    for (var y = 0; y < 256; y++)
    {
        for (var x = 0; x < 256; x++)
        {
            var i = (y * width + 256 + x) * 4;
            data[i] = 0;
            data[i + 1] = 0;
            data[i + 2] = 255;
            data[i + 3] = 255;
        }

        for (var x = 0; x < 44; x++)
        {
            var i = (y * width + 512 + x) * 4;
            data[i] = (byte)x;
            data[i + 1] = (byte)y;
            data[i + 2] = 64;
            data[i + 3] = 255;
        }
    }

    var grid = TileGrid.Import(data, width, height);
    using (grid)
    {
        if (grid.Columns != 3 || grid.Rows != 2)
            throw new InvalidOperationException($"tile grid is {grid.Columns}x{grid.Rows}");

        if (grid.Get(0, 0) is not null)
            throw new InvalidOperationException("the empty tile was stored");

        var solid = grid.Get(1, 0);
        if (solid is null || solid.TileKind != TileData.Kind.Solid || solid.SolidColor.Red != 255)
            throw new InvalidOperationException(
                $"the solid tile was not detected: {solid?.TileKind} {solid?.SolidColor}");

        var textured = grid.Get(2, 0);
        if (textured is null || textured.TileKind != TileData.Kind.Textured || textured.Texture is null)
            throw new InvalidOperationException("the textured tile was not built");

        if (textured.Texture.Image.Width != TileGrid.TextureSize)
            throw new InvalidOperationException("the texture has no border");
    }
});

Run("tile border clamps at the canvas edge", () =>
{
    const int width = 256;
    const int height = 256;
    var data = new byte[width * height * 4];
    for (var y = 0; y < height; y++)
    {
        for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            data[i] = (byte)x;
            data[i + 1] = (byte)y;
            data[i + 2] = 0;
            data[i + 3] = 255;
        }
    }

    var grid = TileGrid.Import(data, width, height);
    using (grid)
    {
        var tile = grid.Get(0, 0);
        if (tile?.Texture is null)
            throw new InvalidOperationException("the tile was not built");

        using var bitmap = SKBitmap.FromImage(tile.Texture.Image);
        var corner = bitmap.GetPixel(0, 0);
        if (corner.Red != 0 || corner.Green != 0)
            throw new InvalidOperationException($"the border is not clamped: {corner}");
    }
});

Run("tile copy on write shares until an edit", () =>
{
    const int size = 256;
    var data = new byte[size * size * 4];
    for (var i = 0; i < size * size; i++)
    {
        data[i * 4] = (byte)i;
        data[i * 4 + 1] = 32;
        data[i * 4 + 2] = 64;
        data[i * 4 + 3] = 255;
    }

    var grid = TileGrid.Import(data, size, size);
    var original = grid.Get(0, 0)!;
    var copy = grid.Clone();

    if (!ReferenceEquals(copy.Get(0, 0), original))
        throw new InvalidOperationException("the copy does not share its tile");

    copy.Set(0, 0, null);
    if (grid.Get(0, 0) is null)
        throw new InvalidOperationException("the original lost its tile after the copy released it");

    grid.Dispose();
    copy.Dispose();
});

Run("tile sampling follows the interpolation mode", () =>
{
    var nearest = TileSampling.For(BitmapInterpolationMode.None);
    if (nearest.Filter != SKFilterMode.Nearest || nearest.Mipmap != SKMipmapMode.None)
        throw new InvalidOperationException("nearest does not map to nearest/no mips");

    var linear = TileSampling.For(BitmapInterpolationMode.MediumQuality);
    if (linear.Filter != SKFilterMode.Linear || linear.Mipmap != SKMipmapMode.Linear)
        throw new InvalidOperationException("linear+mipmaps does not map to linear/linear");

    var cubic = TileSampling.For(BitmapInterpolationMode.HighQuality);
    if (!cubic.UseCubic)
        throw new InvalidOperationException("cubic mode does not use a cubic resampler");

    if (cubic.Cubic != TileSampling.SoftCatmull)
        throw new InvalidOperationException(
            $"high quality uses B={cubic.Cubic.B} C={cubic.Cubic.C} instead of the soft CatmullRom base");

    if (TileSampling.LevelForZoom(1f, 4) != 0 ||
        TileSampling.LevelForZoom(0.7f, 4) != 0 ||
        TileSampling.LevelForZoom(0.5f, 4) != 1 ||
        TileSampling.LevelForZoom(0.4f, 4) != 1 ||
        TileSampling.LevelForZoom(0.25f, 4) != 2 ||
        TileSampling.LevelForZoom(0.1f, 4) != 3 ||
        TileSampling.LevelForZoom(0.01f, 4) != 4)
    {
        throw new InvalidOperationException("level selection is wrong");
    }

});

Run("high quality cubic stays bounded across zoom octaves", () =>
{
    var exact = TileSampling.CubicForZoom(1f, 0);
    if (exact != TileSampling.SoftCatmull)
        throw new InvalidOperationException("1:1 cubic is not the soft CatmullRom base");

    // The start of an octave is again 1:1 for the selected level, so it uses
    // the same interpolating base instead of jumping to Mitchell.
    var octaveStart = TileSampling.CubicForZoom(0.5f, 1);
    if (octaveStart != exact)
        throw new InvalidOperationException("the octave start is not the soft CatmullRom base");

    // At the end of an octave the level is downscaled by almost 2x, where
    // CatmullRom rings: the kernel has moved to Mitchell.
    var octaveEnd = TileSampling.CubicForZoom(0.251f, 1);
    if (Math.Abs(octaveEnd.B - 1f / 3f) > 0.01f ||
        Math.Abs(octaveEnd.C - 1f / 3f) > 0.01f)
    {
        throw new InvalidOperationException(
            $"the octave end is not Mitchell: B={octaveEnd.B} C={octaveEnd.C}");
    }

    // The same relative position inside a different octave uses the same
    // kernel; no per-octave code path.
    var mid = TileSampling.CubicForZoom(0.6f, 0);
    var midNextOctave = TileSampling.CubicForZoom(0.3f, 1);
    if (Math.Abs(mid.B - midNextOctave.B) > 1e-4f ||
        Math.Abs(mid.C - midNextOctave.C) > 1e-4f)
    {
        throw new InvalidOperationException("the cubic changes between octaves");
    }

    if (mid.B <= 0f || mid.B >= 1f / 3f ||
        mid.C <= TileSampling.SoftCatmull.C || mid.C >= 1f / 3f)
    {
        throw new InvalidOperationException(
            $"the mid-octave cubic left its bounds: B={mid.B} C={mid.C}");
    }

    // Softening raises both coefficients: B leaves zero and C grows from 1/4
    // towards Mitchell's 1/3.
    if (octaveEnd.B <= octaveStart.B || octaveEnd.C <= octaveStart.C)
        throw new InvalidOperationException("the cubic does not soften towards the octave end");

    // No kernel switch at 100%: the magnification kernel is the same base as
    // 1:1, and just below it only the tiny downscale fraction differs.
    var below = TileSampling.CubicForZoom(0.99f, 0);
    var above = TileSampling.CubicForZoom(1.01f, 0);
    if (above != exact)
        throw new InvalidOperationException("magnification left the soft CatmullRom base");
    if (below.B - exact.B > 0.01f || Math.Abs(below.C - exact.C) > 0.002f)
    {
        throw new InvalidOperationException(
            $"the cubic jumps at 1:1: B={below.B}..{exact.B} C={below.C}..{exact.C}");
    }

    // Level selection still never upscales a coarse level: the fraction is
    // zero at both ends of the floor-selected level.
    if (TileSampling.FractionForZoom(0.25f, 2) != 0f ||
        TileSampling.FractionForZoom(0.5f, 1) != 0f ||
        Math.Abs(TileSampling.FractionForZoom(0.6f, 0) - 0.73697f) > 1e-3f)
    {
        throw new InvalidOperationException("the cubic fraction does not follow the level");
    }

    // The shallowest and deepest zooms clamp instead of extrapolating.
    var deepest = TileSampling.CubicForZoom(0.01f, 4);
    if (Math.Abs(deepest.B - 1f / 3f) > 1e-4f ||
        Math.Abs(deepest.C - 1f / 3f) > 1e-4f)
    {
        throw new InvalidOperationException("the capped level does not use the softest cubic");
    }
});

Run("high quality upscale is sharp without CatmullRom ringing", () =>
{
    var soft = TileSampling.SoftCatmull;
    var upscale = TileSampling.CubicForZoom(2f, 0);
    if (upscale != soft)
        throw new InvalidOperationException(
            $"2x upscale uses B={upscale.B} C={upscale.C} instead of the soft CatmullRom base");

    var sampling = TileSampling.For(BitmapInterpolationMode.HighQuality, 2f, 0);
    if (!sampling.UseCubic || sampling.Cubic != soft)
        throw new InvalidOperationException("the high-quality sampler at 2x is not the soft base");

    // One light texel on a mid-gray field, upscaled 4x with the actual raster
    // sampler. The soft kernel must keep more of the centre than Mitchell
    // (which blurs) while its smaller negative lobes leave a shallower dark
    // halo than CatmullRom.
    const int size = 3;
    const int scale = 4;
    const byte background = 64;
    using var source = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
    source.Erase(new SKColor(background, background, background));
    source.SetPixel(1, 1, new SKColor(240, 240, 240));
    using var image = SKImage.FromBitmap(source);

    (int Peak, int Min) Profile(SKSamplingOptions options)
    {
        using var dst = new SKBitmap(size * scale, size * scale, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(dst))
        {
            canvas.Clear(SKColors.Black);
            canvas.DrawImage(
                image,
                SKRect.Create(size * scale, size * scale),
                options,
                null);
        }

        var peak = 0;
        var min = 255;
        for (var y = 0; y < dst.Height; y++)
        {
            for (var x = 0; x < dst.Width; x++)
            {
                var value = dst.GetPixel(x, y).Red;
                peak = Math.Max(peak, value);
                min = Math.Min(min, value);
            }
        }

        return (peak, min);
    }

    var catmull = Profile(new SKSamplingOptions(SKCubicResampler.CatmullRom));
    var mitchell = Profile(new SKSamplingOptions(TileSampling.Mitchell));
    var selected = Profile(sampling);
    Console.WriteLine(
        $"      4x texel peak/min: CatmullRom {catmull.Peak}/{catmull.Min}, " +
        $"Mitchell {mitchell.Peak}/{mitchell.Min}, sampler {selected.Peak}/{selected.Min}");

    if (selected.Peak <= mitchell.Peak)
        throw new InvalidOperationException(
            $"the soft base is as blurry as Mitchell: peak {selected.Peak} vs {mitchell.Peak}");

    if (selected.Peak > catmull.Peak)
        throw new InvalidOperationException(
            $"the soft base is sharper than CatmullRom: peak {selected.Peak} vs {catmull.Peak}");

    if (selected.Min < catmull.Min)
        throw new InvalidOperationException(
            $"the soft base rings more than CatmullRom: min {selected.Min} vs {catmull.Min}");
});

Run("tile outer rect stays exact for reduced levels", () =>
{
    var bounds = new PixelRect(0, 0, TileGrid.TileSize, TileGrid.TileSize);
    var dst = new SKRect(10f, 20f, 74f, 84f); // 256 px cell at 1/4 device scale.
    var expected = new SKRect(9f, 19f, 75f, 85f); // 264 texels at 1/4, border included.

    // A reduced chain is ceil-halved: 264, 132, 66, 33, 17. Every level must
    // cover the same device rect as the base, not 17 * 16 texels wide.
    foreach (var size in new[] { 264, 132, 66, 33, 17 })
    {
        using var image = SKImage.FromPixelCopy(
            new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul),
            new byte[size * size * 4]);
        var outer = TileScene.TileOuter(dst, bounds, new TileImage(image, size, size));
        if (Math.Abs(outer.Left - expected.Left) > 0.001f ||
            Math.Abs(outer.Top - expected.Top) > 0.001f ||
            Math.Abs(outer.Right - expected.Right) > 0.001f ||
            Math.Abs(outer.Bottom - expected.Bottom) > 0.001f)
        {
            throw new InvalidOperationException(
                $"level image {size} maps to {outer} instead of {expected}");
        }
    }

    // The two axes scale independently.
    var uneven = new SKRect(10f, 20f, 138f, 84f); // 256x256 cell at 1/2 x 1/4.
    using var unevenImage = SKImage.FromPixelCopy(
        new SKImageInfo(33, 33, SKColorType.Bgra8888, SKAlphaType.Premul),
        new byte[33 * 33 * 4]);
    var unevenOuter = TileScene.TileOuter(uneven, bounds, new TileImage(unevenImage, 33, 33));
    var expectedUneven = new SKRect(8f, 19f, 140f, 85f);
    if (Math.Abs(unevenOuter.Left - expectedUneven.Left) > 0.001f ||
        Math.Abs(unevenOuter.Top - expectedUneven.Top) > 0.001f ||
        Math.Abs(unevenOuter.Right - expectedUneven.Right) > 0.001f ||
        Math.Abs(unevenOuter.Bottom - expectedUneven.Bottom) > 0.001f)
    {
        throw new InvalidOperationException(
            $"an uneven scale maps to {unevenOuter} instead of {expectedUneven}");
    }
});

Run("tile level cache outlives a release while leased", () =>
{
    var context = new object();
    var first = SKImage.FromPixelCopy(
        new SKImageInfo(8, 8, SKColorType.Bgra8888, SKAlphaType.Premul),
        new byte[8 * 8 * 4]);
    var second = SKImage.FromPixelCopy(
        new SKImageInfo(4, 4, SKColorType.Bgra8888, SKAlphaType.Premul),
        new byte[4 * 4 * 4]);

    var set = new TileLevelSet(context, [new TileImage(first, 8, 8), new TileImage(second, 4, 4)]);
    if (!set.Retain())
        throw new InvalidOperationException("the level snapshot was not retained");

    set.Release();
    if (first.Handle == IntPtr.Zero || second.Handle == IntPtr.Zero)
        throw new InvalidOperationException("the cache released an image that was still leased");

    set.Release();
    if (first.Handle != IntPtr.Zero || second.Handle != IntPtr.Zero)
        throw new InvalidOperationException("the released level snapshot kept its images alive");
});

Run("tile level cache remembers a partial build", () =>
{
    var context = new object();
    var attempts = 0;
    var reduced = new List<SKImage>();

    using var baseImage = SKImage.FromPixelCopy(
        new SKImageInfo(64, 64, SKColorType.Bgra8888, SKAlphaType.Premul),
        new byte[64 * 64 * 4]);
    var texture = new TileTexture(baseImage);

    // The fake pipeline only ever produces one level, as if the second
    // reduction surface could not be created.
    TileImage[]? Build(TileImage src, int count)
    {
        attempts++;
        var size = Math.Max(1, src.Width / 2);
        var image = SKImage.FromPixelCopy(
            new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul),
            new byte[size * size * 4]);
        reduced.Add(image);
        return [new TileImage(image, size, size)];
    }

    using (var deep = texture.AcquireLevels(context, 2, Build))
    {
        if (deep.HasImage || attempts != 1)
            throw new InvalidOperationException("a partial chain was served as a full request");
    }

    // Later frames at the same zoom must not rebuild the chain.
    for (var i = 0; i < 3; i++)
        texture.AcquireLevels(context, 2, Build).Dispose();

    if (attempts != 1)
        throw new InvalidOperationException($"a partial level chain was rebuilt {attempts} times");

    // The one level that did build is still served.
    using (var shallow = texture.AcquireLevels(context, 1, Build))
    {
        if (!shallow.HasImage || attempts != 1)
            throw new InvalidOperationException("the built level was not served from the partial chain");
    }

    // Asking for a deeper chain than the attempt covered gets one new try.
    using (var deeper = texture.AcquireLevels(context, 4, Build))
    {
        if (deeper.HasImage || attempts != 2)
            throw new InvalidOperationException("a deeper request did not retry the chain exactly once");
    }

    using (var deniedAgain = texture.AcquireLevels(context, 4, Build))
    {
        if (deniedAgain.HasImage || attempts != 2)
            throw new InvalidOperationException("a cached deep failure was rebuilt");
    }

    // A new context discards the old chain and starts over once.
    using (var otherContext = texture.AcquireLevels(new object(), 4, Build))
    {
        if (otherContext.HasImage || attempts != 3)
            throw new InvalidOperationException("a new context reused the previous failure");
    }

    texture.Dispose();
    foreach (var image in reduced)
    {
        if (image.Handle != IntPtr.Zero)
            throw new InvalidOperationException("a reduced level outlived the texture");
    }
});

Run("tile snapshot keeps only visible layers", () =>
{
    var bottom = new TileGrid(512, 256);
    var top = new TileGrid(512, 256);
    using (bottom)
    using (top)
    {
        bottom.Set(0, 0, TileData.Solid(new SKColor(0, 0, 255, 255)));
        bottom.Set(1, 0, TileData.Solid(new SKColor(0, 0, 255, 255)));
        top.Set(0, 0, TileData.Solid(new SKColor(255, 0, 0, 255)));
        top.Set(1, 0, TileData.Solid(new SKColor(255, 0, 0, 255)));

        using var opaque = TileScenePlan.Rent();
        opaque.Build(
            [new TileLayer(bottom, 1f, true), new TileLayer(top, 1f, true)],
            512,
            256,
            SKRect.Create(512, 256),
            0,
            0,
            1f);

        if (opaque.Count != 2 ||
            opaque.Items.Any(item => item.Tile.SolidColor.Red != 255))
        {
            throw new InvalidOperationException("an opaque stack kept hidden layers");
        }

        using var translucent = TileScenePlan.Rent();
        translucent.Build(
            [new TileLayer(bottom, 1f, true), new TileLayer(top, 0.5f, true)],
            512,
            256,
            SKRect.Create(512, 256),
            0,
            0,
            1f);

        if (translucent.Count != 4)
            throw new InvalidOperationException("a translucent top hid the layer below");
    }
});

Run("tile plan culls twenty copies with empty canvas margins", () =>
{
    // Four tiles wide, but every layer has content only in tile (1, 0).
    // The old all-or-nothing break never fired because the margins are empty.
    var layers = new List<TileLayer>();
    var grids = new List<TileGrid>();
    try
    {
        for (var i = 0; i < 20; i++)
        {
            var grid = new TileGrid(1024, 256);
            grid.Set(1, 0, TileData.Solid(new SKColor((byte)(i * 10), 0, 255, 255)));
            grids.Add(grid);
            layers.Add(new TileLayer(grid, 1f, true));
        }

        using var plan = TileScenePlan.Rent();
        plan.Build(layers, 1024, 256, SKRect.Create(1024, 256), 0, 0, 1f);

        if (plan.Count != 1)
            throw new InvalidOperationException($"the plan kept {plan.Count} items instead of the top tile");

        // Draw it and make sure the top copy is the one that survives.
        using var bitmap = new SKBitmap(1024, 256);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        TileScene.Draw(canvas, plan, 0, 0, 1f, BitmapInterpolationMode.None, 1f, null);

        var color = bitmap.GetPixel(300, 100);
        if (color.Alpha != 255 || color.Blue != 255 || color.Red != 190)
            throw new InvalidOperationException($"the top opaque copy was not drawn: {color}");
    }
    finally
    {
        foreach (var grid in grids)
            grid.Dispose();
    }
});

Run("tile scene culls and occludes", () =>
{
    var bottomGrid = new TileGrid(512, 256);
    var topGrid = new TileGrid(512, 256);
    using (bottomGrid)
    using (topGrid)
    {
        bottomGrid.Set(0, 0, TileData.Solid(new SKColor(0, 0, 255, 255)));
        bottomGrid.Set(1, 0, TileData.Solid(new SKColor(0, 255, 0, 255)));
        topGrid.Set(0, 0, TileData.Solid(new SKColor(255, 0, 0, 255)));

        using var bitmap = new SKBitmap(512, 256);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);

        var layers = new List<TileLayer>
        {
            new(bottomGrid, 1f, true),
            new(topGrid, 1f, true),
        };

        using var plan = TileScenePlan.Rent();
        plan.Build(layers, bottomGrid.Width, bottomGrid.Height, SKRect.Create(512, 256), 0, 0, 1f);
        TileScene.Draw(canvas, plan, 0, 0, 1f, BitmapInterpolationMode.None, 1f, null);

        var covered = bitmap.GetPixel(100, 100);
        if (covered.Red != 255 || covered.Green != 0)
            throw new InvalidOperationException($"the opaque top tile does not cover: {covered}");

        var visible = bitmap.GetPixel(400, 100);
        if (visible.Green != 255 || visible.Red != 0)
            throw new InvalidOperationException($"the visible tile is wrong: {visible}");

        // Half opacity: the top no longer hides the bottom, and the blend shows.
        layers[1] = new TileLayer(topGrid, 0.5f, true);
        plan.Build(layers, bottomGrid.Width, bottomGrid.Height, SKRect.Create(512, 256), 0, 0, 1f);
        using var blended = new SKBitmap(512, 256);
        using (var blendCanvas = new SKCanvas(blended))
        {
            blendCanvas.Clear(SKColors.Transparent);
            TileScene.Draw(blendCanvas, plan, 0, 0, 1f, BitmapInterpolationMode.None, 1f, null);
        }

        var blend = blended.GetPixel(100, 100);
        if (blend.Red is < 120 or > 140 || blend.Blue is < 120 or > 140)
            throw new InvalidOperationException($"the half-opacity blend is wrong: {blend}");

        // Frustum: a viewport over the third tile never samples the first.
        var wideGrid = new TileGrid(768, 256);
        using (wideGrid)
        {
            wideGrid.Set(0, 0, TileData.Solid(new SKColor(255, 0, 0, 255)));
            wideGrid.Set(2, 0, TileData.Solid(new SKColor(0, 255, 0, 255)));

            using var frustum = new SKBitmap(768, 256);
            using (var frustumCanvas = new SKCanvas(frustum))
            {
                frustumCanvas.Clear(SKColors.Transparent);
                plan.Build([new TileLayer(wideGrid, 1f, true)], wideGrid.Width, wideGrid.Height, SKRect.Create(512, 0, 256, 256), 0, 0, 1f);
                TileScene.Draw(frustumCanvas, plan, 0, 0, 1f, BitmapInterpolationMode.None, 1f, null);
            }

            if (frustum.GetPixel(520, 100).Green != 255)
                throw new InvalidOperationException("the viewport tile is missing");

            if (frustum.GetPixel(100, 100).Alpha != 0)
                throw new InvalidOperationException("a tile outside the viewport was drawn");
        }
    }
});

Run("tile texture draws without its border", () =>
{
    const int textureSize = TileGrid.TextureSize;
    using var source = new SKBitmap(textureSize, textureSize);
    for (var y = 0; y < textureSize; y++)
    {
        for (var x = 0; x < textureSize; x++)
        {
            var inBorder = x < TileGrid.Border || y < TileGrid.Border ||
                x >= TileGrid.Border + TileGrid.TileSize || y >= TileGrid.Border + TileGrid.TileSize;
            source.SetPixel(x, y, inBorder ? SKColors.Red : SKColors.Lime);
        }
    }

    using var image = SKImage.FromBitmap(source);
    var grid = new TileGrid(256, 256);
    using (grid)
    {
        grid.Set(0, 0, TileData.Textured(new TileTexture(image), opaque: true));

        using var plan = TileScenePlan.Rent();
        plan.Build([new TileLayer(grid, 1f, true)], grid.Width, grid.Height, SKRect.Create(256, 256), 0, 0, 1f);

        using var bitmap = new SKBitmap(256, 256);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        TileScene.Draw(canvas, plan, 0, 0, 1f, BitmapInterpolationMode.None, 1f, null);

        var edge = bitmap.GetPixel(1, 128);
        if (edge.Green != 255 || edge.Red != 0)
            throw new InvalidOperationException($"the border is drawn: {edge}");
    }
});

Run("high quality downscale keeps sharper contrast than linear", () =>
{
    const int size = 128;
    var data = new byte[size * size * 4];
    for (var y = 0; y < size; y++)
    {
        for (var x = 0; x < size; x++)
        {
            var i = (y * size + x) * 4;
            var value = (byte)(((x / 2) + (y / 2)) % 2 == 0 ? 255 : 0);
            data[i] = value;
            data[i + 1] = value;
            data[i + 2] = value;
            data[i + 3] = 255;
        }
    }

    const float scale = 0.6f;
    using var pixels = LayerPixels.Import(data, size, size);
    using var plan = TileScenePlan.Rent();
    var viewport = SKRect.Create(size * scale, size * scale);
    plan.Build(
        [new TileLayer(pixels.Grid, 1f, true)],
        size,
        size,
        viewport,
        0,
        0,
        scale);

    static double Contrast(BitmapInterpolationMode mode, TileScenePlan plan, SKRect viewport, float scale)
    {
        using var bitmap = new SKBitmap((int)viewport.Width, (int)viewport.Height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            TileScene.Draw(canvas, plan, 0, 0, scale, mode, 1f, null);
        }

        var total = 0.0;
        for (var y = 4; y < bitmap.Height - 4; y++)
        {
            for (var x = 4; x < bitmap.Width - 5; x++)
                total += Math.Abs(bitmap.GetPixel(x, y).Red - bitmap.GetPixel(x + 1, y).Red);
        }

        return total;
    }

    var high = Contrast(BitmapInterpolationMode.HighQuality, plan, viewport, scale);
    var linear = Contrast(BitmapInterpolationMode.MediumQuality, plan, viewport, scale);
    Console.WriteLine($"      high contrast {high:0}, linear contrast {linear:0}");
    if (high <= linear)
        throw new InvalidOperationException(
            $"CatmullRom downscale is not sharper than linear: {high:0} vs {linear:0}");
});

Run("tile painting strokes into a new texture", () =>
{
    var grid = new TileGrid(512, 256);
    using (grid)
    {
        PaintRect(grid, new PixelRect(10, 10, 20, 20), new SKColor(255, 0, 0, 255));

        var tile = grid.Get(0, 0);
        if (tile is not { TileKind: TileData.Kind.Textured } || tile.Texture is null)
            throw new InvalidOperationException("the stroke did not create a textured tile");

        using var bitmap = SKBitmap.FromImage(tile.Texture.Image);
        var painted = bitmap.GetPixel(10 + TileGrid.Border + 2, 10 + TileGrid.Border + 2);
        if (painted.Red != 255 || painted.Alpha != 255)
            throw new InvalidOperationException($"the stroke pixel is wrong: {painted}");

        var outside = bitmap.GetPixel(100 + TileGrid.Border, 100 + TileGrid.Border);
        if (outside.Alpha != 0)
            throw new InvalidOperationException($"the tile has pixels outside the stroke: {outside}");
    }
});

Run("tile erasing turns the tile empty", () =>
{
    var grid = new TileGrid(256, 256);
    using (grid)
    {
        PaintRect(grid, new PixelRect(0, 0, 256, 256), new SKColor(0, 128, 255, 255));

        var solid = grid.Get(0, 0);
        if (solid is not { TileKind: TileData.Kind.Solid })
            throw new InvalidOperationException($"a full tile did not become solid: {solid?.TileKind}");

        EraseRect(grid, new PixelRect(0, 0, 256, 256));
        if (grid.Get(0, 0) is not null)
            throw new InvalidOperationException("the erased tile still holds pixels");
    }
});

Run("tile painting keeps the original through a copy", () =>
{
    const int size = 256;
    var data = new byte[size * size * 4];
    for (var i = 0; i < size * size; i++)
    {
        data[i * 4] = (byte)i;
        data[i * 4 + 1] = 40;
        data[i * 4 + 2] = 80;
        data[i * 4 + 3] = 255;
    }

    var grid = TileGrid.Import(data, size, size);
    var copy = grid.Clone();
    using (grid)
    using (copy)
    {
        PaintRect(copy, new PixelRect(10, 10, 20, 20), new SKColor(255, 0, 0, 255));

        using var originalBitmap = SKBitmap.FromImage(grid.Get(0, 0)!.Texture!.Image);
        var originalPixel = originalBitmap.GetPixel(20 + TileGrid.Border, 20 + TileGrid.Border);
        if (originalPixel.Red == 255)
            throw new InvalidOperationException("painting the copy changed the original texture");
    }
});

Run("tile painting seeds the neighbour border when the tile appears", () =>
{
    var grid = new TileGrid(512, 256);
    using (grid)
    {
        PaintRect(grid, new PixelRect(252, 10, 4, 20), new SKColor(255, 0, 0, 255));

        if (grid.Get(1, 0) is not null)
            throw new InvalidOperationException("a tile without visible pixels must stay empty");

        PaintRect(grid, new PixelRect(300, 10, 20, 20), new SKColor(0, 0, 255, 255));

        var neighbour = grid.Get(1, 0);
        if (neighbour?.Texture is null)
            throw new InvalidOperationException("the neighbour tile was not created");

        using var bitmap = SKBitmap.FromImage(neighbour.Texture.Image);
        var borderPixel = bitmap.GetPixel(2, 10 + TileGrid.Border + 2);
        if (borderPixel.Red != 255)
            throw new InvalidOperationException($"the neighbour border is not seeded: {borderPixel}");
    }
});

Run("layer pixels round-trip and painting", () =>
{
    const int width = 300;
    const int height = 200;
    var source = new byte[width * height * 4];
    for (var y = 0; y < height; y++)
    {
        for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            source[i] = (byte)(x % 251);
            source[i + 1] = (byte)(y % 241);
            source[i + 2] = 128;
            source[i + 3] = 255;
        }
    }

    using var pixels = LayerPixels.Import(source, width, height);
    var readback = pixels.ToPixels();
    for (var i = 0; i < Math.Min(source.Length, readback.Length); i += 997)
    {
        if (Math.Abs(source[i] - readback[i]) > 1)
            throw new InvalidOperationException($"the round-trip differs at {i}: {source[i]} vs {readback[i]}");
    }

    var point = new PixelPoint(10, 10);
    PaintRect(pixels.Grid, new Avalonia.PixelRect(5, 5, 20, 20), new SKColor(255, 0, 0, 255));
    var color = pixels.ColorAt(point);
    if (color.Red != 255 || color.Alpha != 255)
        throw new InvalidOperationException($"the painted pixel is wrong: {color}");

    EraseRect(pixels.Grid, new Avalonia.PixelRect(0, 0, 300, 200));
    if (pixels.ColorAt(point).Alpha != 0)
        throw new InvalidOperationException("the erased layer is not transparent");
});

Run("layer pixels keep straight alpha through a round-trip", () =>
{
    var source = new byte[4 * 4 * 4];
    for (var i = 0; i < 16; i++)
    {
        source[i * 4] = 0;
        source[i * 4 + 1] = 0;
        source[i * 4 + 2] = 255;
        source[i * 4 + 3] = 128;
    }

    using var pixels = LayerPixels.Import(source, 4, 4);
    var back = pixels.ToPixels();
    if (back[2] < 250 || back[3] != 128)
        throw new InvalidOperationException($"the straight alpha changed: A={back[3]} R={back[2]}");

    var color = pixels.ColorAt(new PixelPoint(1, 1));
    if (color.Alpha < 120 || color.Alpha > 136 || color.Red < 250)
        throw new InvalidOperationException($"the sampled colour is wrong: {color}");
});

Run("small document thumbnail preserves single-pixel detail", () =>
{
    const int size = 32;
    var data = new byte[size * size * 4];
    for (var y = 0; y < size; y++)
    {
        for (var x = 0; x < size; x++)
        {
            var i = (y * size + x) * 4;
            byte r, g, b;
            if (x == y)
            {
                r = 255;
                g = 255;
                b = 0;
            }
            else if (x == size - 1 - y)
            {
                r = 0;
                g = 255;
                b = 255;
            }
            else if (((x + y) & 1) == 0)
            {
                r = 255;
                g = 0;
                b = 0;
            }
            else
            {
                r = 0;
                g = 0;
                b = 255;
            }

            data[i] = b;
            data[i + 1] = g;
            data[i + 2] = r;
            data[i + 3] = 255;
        }
    }

    using var pixels = LayerPixels.Import(data, size, size);
    var thumb = pixels.CreateThumbnail(size, size);
    if (thumb.Length != data.Length)
        throw new InvalidOperationException("the 32x32 thumbnail has the wrong size");

    for (var i = 0; i < data.Length; i += 4)
    {
        if (Math.Abs(thumb[i] - data[i]) > 1 ||
            Math.Abs(thumb[i + 1] - data[i + 1]) > 1 ||
            Math.Abs(thumb[i + 2] - data[i + 2]) > 1 ||
            thumb[i + 3] != 255)
        {
            var pixel = i / 4;
            throw new InvalidOperationException(
                $"the 32x32 thumbnail lost detail at {pixel % size},{pixel / size}: " +
                $"{thumb[i]},{thumb[i + 1]},{thumb[i + 2]} vs {data[i]},{data[i + 1]},{data[i + 2]}");
        }
    }
});

Run("erasing pixels removes only the stroke points", () =>
{
    var grid = new TileGrid(32, 32);
    using (grid)
    {
        PaintRect(grid, new PixelRect(0, 0, 32, 32), new SKColor(0, 0, 255, 255));
        TilePainter.ErasePixels(grid, [new PixelPoint(10, 10), new PixelPoint(11, 11), new PixelPoint(12, 12)]);

        var tile = grid.Get(0, 0);
        if (tile is null)
            throw new InvalidOperationException("the erase removed the tile");

        using var bitmap = SKBitmap.FromImage(tile.Texture!.Image);
        if (bitmap.GetPixel(10 + TileGrid.Border, 10 + TileGrid.Border).Alpha != 0 ||
            bitmap.GetPixel(11 + TileGrid.Border, 11 + TileGrid.Border).Alpha != 0 ||
            bitmap.GetPixel(12 + TileGrid.Border, 12 + TileGrid.Border).Alpha != 0)
        {
            throw new InvalidOperationException("the stroke points were not erased");
        }

        if (bitmap.GetPixel(13 + TileGrid.Border, 13 + TileGrid.Border).Alpha != 255 ||
            bitmap.GetPixel(10 + TileGrid.Border, 11 + TileGrid.Border).Alpha != 255)
        {
            throw new InvalidOperationException("a neighbouring pixel was erased");
        }
    }
});

Run("merging layers keeps the blended pixels", () =>
{
    using var bottom = new LayerPixels(10, 10);
    using var top = new LayerPixels(10, 10);
    PaintRect(bottom.Grid, new PixelRect(0, 0, 10, 10), new SKColor(0, 0, 255, 255));
    PaintRect(top.Grid, new PixelRect(0, 0, 10, 10), new SKColor(255, 0, 0, 255));

    var bottomLayer = new LayerModel(10, 10, bottom, "bottom");
    var topLayer = new LayerModel(10, 10, top, "top") { Opacity = 0.5f };

    using var merged = LayerPixels.Composite([topLayer, bottomLayer], 10, 10);
    var color = merged.ColorAt(new PixelPoint(5, 5));
    if (Math.Abs(color.Red - 128) > 2 || Math.Abs(color.Blue - 128) > 2 || color.Alpha != 255)
        throw new InvalidOperationException($"the merge blend is wrong: {color}");
});

Run("painting replaces pixels instead of blending them", () =>
{
    using var pixels = new LayerPixels(10, 10);
    PaintRect(pixels.Grid, new PixelRect(0, 0, 10, 10), new SKColor(0, 0, 255, 255));
    PaintRect(pixels.Grid, new PixelRect(0, 0, 1, 1), new SKColor(255, 0, 0, 128));

    var color = pixels.ColorAt(new PixelPoint(0, 0));
    if (Math.Abs(color.Alpha - 128) > 2 || color.Red < 250 || color.Blue > 5)
        throw new InvalidOperationException($"the translucent paint blended: {color}");
});

Run("layer pixels paint a stroke across a tile edge", () =>
{
    using var pixels = new LayerPixels(512, 256);
    var points = new List<PixelPoint>
    {
        new(250, 10),
        new(255, 10),
        new(256, 10),
        new(260, 10),
    };

    pixels.PaintPixels(points, new SKColor(255, 0, 0, 255));

    foreach (var point in points)
    {
        var color = pixels.ColorAt(point);
        if (color.Red != 255 || color.Alpha != 255)
            throw new InvalidOperationException($"the stroke pixel {point} is wrong: {color}");
    }

    var neighbour = pixels.Grid.Get(1, 0);
    if (neighbour?.Texture is null)
        throw new InvalidOperationException("the neighbour tile was not created");

    using var bitmap = SKBitmap.FromImage(neighbour.Texture.Image);
    var border = bitmap.GetPixel(3, 10 + TileGrid.Border);
    if (border.Red != 255)
        throw new InvalidOperationException($"the neighbour border missed the stroke: {border}");
});

Run("live stroke stages pixels and reports exact dirty tiles", () =>
{
    using var pixels = new LayerPixels(512, 256);
    pixels.BeginStroke(new SKColor(255, 0, 0, 255));

    pixels.AddStrokePixels(
    [
        new PixelPoint(250, 10),
        new PixelPoint(255, 10),
        new PixelPoint(256, 10),
        new PixelPoint(260, 10),
    ]);

    var frameDirty = pixels.FlushStroke();
    if (frameDirty.Length == 0 || !frameDirty.Contains(new TileCoord(1, 0)))
        throw new InvalidOperationException("the live frame did not report the touched tile");

    if (pixels.ColorAt(new PixelPoint(256, 10)).Red != 255)
        throw new InvalidOperationException("the staged stroke is not visible before release");

    var finalDirty = pixels.EndStroke();
    if (pixels.IsStroking || finalDirty.Length == 0)
        throw new InvalidOperationException("the stroke did not finalize");

    if (pixels.ColorAt(new PixelPoint(250, 10)).Red != 255 ||
        pixels.ColorAt(new PixelPoint(260, 10)).Red != 255)
    {
        throw new InvalidOperationException("the finalized stroke lost pixels");
    }
});

Run("live stroke syncs the neighbour border", () =>
{
    using var pixels = new LayerPixels(512, 256);
    pixels.BeginStroke(new SKColor(255, 0, 0, 255));
    pixels.AddStrokePixels(
    [
        new PixelPoint(252, 10),
        new PixelPoint(255, 10),
        new PixelPoint(256, 10),
        new PixelPoint(260, 10),
    ]);
    pixels.FlushStroke();

    var neighbour = pixels.Grid.Get(1, 0);
    if (neighbour?.Texture is null)
        throw new InvalidOperationException("the neighbour tile was not staged");

    using var bitmap = SKBitmap.FromImage(neighbour.Texture.Image);
    var border = bitmap.GetPixel(3, 10 + TileGrid.Border);
    if (border.Red != 255)
        throw new InvalidOperationException($"the staged stroke missed the neighbour border: {border}");

    pixels.EndStroke();
});

Run("layer pixels composite respects opacity and visibility", () =>
{
    using var bottom = new LayerPixels(10, 10);
    using var top = new LayerPixels(10, 10);
    PaintRect(bottom.Grid, new PixelRect(0, 0, 10, 10), new SKColor(0, 0, 255, 255));
    PaintRect(top.Grid, new PixelRect(0, 0, 10, 10), new SKColor(255, 0, 0, 255));

    var bottomLayer = new LayerModel(10, 10, bottom, "bottom");
    var topLayer = new LayerModel(10, 10, top, "top") { Opacity = 0.5f };

    var blended = LayerPixels.CompositePixels([topLayer, bottomLayer], 10, 10);
    if (blended[3] != 255 || Math.Abs(blended[0] - 128) > 2 || Math.Abs(blended[2] - 128) > 2)
        throw new InvalidOperationException($"the blend is wrong: B={blended[0]} R={blended[2]} A={blended[3]}");

    topLayer.IsVisible = false;
    var hidden = LayerPixels.CompositePixels([topLayer, bottomLayer], 10, 10);
    if (hidden[0] != 255 || hidden[2] != 0 || hidden[3] != 255)
        throw new InvalidOperationException($"the hidden layer still composites: B={hidden[0]} R={hidden[2]}");
});

Run("layer pixels region readback matches the full image", () =>
{
    const int width = 300;
    const int height = 200;
    var source = new byte[width * height * 4];
    for (var y = 0; y < height; y++)
    {
        for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            source[i] = (byte)(x % 253);
            source[i + 1] = (byte)(y % 249);
            source[i + 2] = 77;
            source[i + 3] = 255;
        }
    }

    using var pixels = LayerPixels.Import(source, width, height);
    var full = pixels.ToPixels();
    var region = new PixelRect(10, 20, 40, 30);
    var crop = pixels.ReadRegion(region);

    for (var y = 0; y < region.Height; y++)
    {
        for (var x = 0; x < region.Width; x++)
        {
            var a = ((region.Y + y) * width + region.X + x) * 4;
            var b = (y * region.Width + x) * 4;
            if (Math.Abs(full[a] - crop[b]) > 1 || full[a + 3] != crop[b + 3])
                throw new InvalidOperationException($"the crop differs at {x},{y}");
        }
    }
});

Run("layer pixels fill floods the layer and resizes it", () =>
{
    using var pixels = new LayerPixels(300, 200);
    PaintRect(pixels.Grid, new PixelRect(0, 0, 300, 200), new SKColor(0, 0, 255, 255));

    var dirty = pixels.Fill(new PixelPoint(10, 10), new SKColor(255, 0, 0, 255));
    if (dirty is not PixelRect rect || rect.Width != 300 || rect.Height != 200)
        throw new InvalidOperationException($"the fill region is wrong: {dirty}");

    var color = pixels.ColorAt(new PixelPoint(250, 150));
    if (color.Red != 255 || color.Blue != 0)
        throw new InvalidOperationException($"the fill did not reach the layer: {color}");

    pixels.Resize(150, 100);
    if (pixels.Width != 150 || pixels.Height != 100)
        throw new InvalidOperationException("the resize did not change the pixel size");

    var resized = pixels.ColorAt(new PixelPoint(140, 90));
    if (resized.Red != 255)
        throw new InvalidOperationException($"the resize lost the pixels: {resized}");
});

Run("tile flood fill changes only the exact in-tile region", () =>
{
    const int width = 300;
    const int height = 200;
    using var pixels = new LayerPixels(width, height);

    var block = new PixelRect(20, 30, 10, 8);
    PaintRect(pixels.Grid, block, new SKColor(0, 0, 255, 255));

    // One near-match pixel next to the block: the fill must not include it.
    var near = new PixelPoint(block.Right, 34);
    pixels.PaintPixels([near], new SKColor(0, 0, 254, 255));

    var dst = new SKColor(255, 0, 0, 255);
    var dirty = pixels.Fill(new PixelPoint(25, 35), dst);
    if (dirty != block)
        throw new InvalidOperationException($"the in-tile fill region is {dirty}");

    var corner = pixels.ColorAt(new PixelPoint(block.X, block.Y));
    if (corner.Red != 255 || corner.Green != 0 || corner.Blue != 0 || corner.Alpha != 255)
        throw new InvalidOperationException($"the in-tile fill colour is {corner}");

    var outside = pixels.ColorAt(new PixelPoint(block.X - 1, block.Y));
    if (outside.Alpha != 0)
        throw new InvalidOperationException($"the in-tile fill escaped to {outside}");

    var untouched = pixels.ColorAt(near);
    if (untouched.Blue != 254 || untouched.Red != 0 || untouched.Alpha != 255)
        throw new InvalidOperationException($"the fill matched a near colour: {untouched}");
});

Run("tile flood fill fills a cross-tile band", () =>
{
    const int width = 600;
    const int height = 300;
    var data = new byte[width * height * 4];

    // A blue band crossing all three tile columns; everything else is empty.
    for (var y = 100; y < 150; y++)
    {
        for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            data[i] = 255;
            data[i + 3] = 255;
        }
    }

    using var pixels = LayerPixels.Import((byte[])data.Clone(), width, height);
    using var cow = pixels.Clone();

    var start = new PixelPoint(10, 120);
    var expected = (byte[])data.Clone();
    for (var y = 100; y < 150; y++)
    {
        for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            expected[i] = 40;
            expected[i + 1] = 200;
            expected[i + 2] = 20;
        }
    }

    var actualRect = pixels.Fill(start, new SKColor(20, 200, 40, 255));
    if (actualRect != new PixelRect(0, 100, width, 50))
        throw new InvalidOperationException($"the cross-tile fill region is {actualRect}");

    var actual = pixels.ToPixels();
    for (var i = 0; i < expected.Length; i += 4)
    {
        if (actual[i] != expected[i] ||
            actual[i + 1] != expected[i + 1] ||
            actual[i + 2] != expected[i + 2] ||
            actual[i + 3] != expected[i + 3])
        {
            var pixel = i / 4;
            throw new InvalidOperationException(
                $"the cross-tile fill differs at {pixel % width},{pixel / width}");
        }
    }

    if (pixels.Grid.Get(0, 0) is null ||
        pixels.Grid.Get(1, 0) is null ||
        pixels.Grid.Get(2, 0) is null)
    {
        throw new InvalidOperationException("a reached tile was dropped");
    }

    if (pixels.Grid.Get(0, 1) is not null)
        throw new InvalidOperationException("the fill touched a tile it never reached");

    if (ReferenceEquals(pixels.Grid.Get(0, 0), cow.Grid.Get(0, 0)))
        throw new InvalidOperationException("the fill mutated a shared copy-on-write tile");

    var original = cow.ColorAt(start);
    if (original.Blue != 255 || original.Alpha != 255)
        throw new InvalidOperationException($"the fill changed the snapshot copy: {original}");

    // The layer kept its own shape: the untouched tile row is still shared.
    if (!ReferenceEquals(pixels.Grid.Get(0, 1), cow.Grid.Get(0, 1)) &&
        pixels.Grid.Get(0, 1) is not null)
    {
        throw new InvalidOperationException("an unedited tile was forked");
    }
});

Run("tile flood fill treats transparent pixels as one region", () =>
{
    const int width = 300;
    const int height = 200;
    var data = new byte[width * height * 4];

    // An opaque red island in a transparent background.
    for (var y = 50; y < 150; y++)
    {
        for (var x = 50; x < 250; x++)
        {
            var i = (y * width + x) * 4;
            data[i + 2] = 255;
            data[i + 3] = 255;
        }
    }

    using var pixels = LayerPixels.Import((byte[])data.Clone(), width, height);

    var start = new PixelPoint(10, 10);
    var expected = new byte[data.Length];
    for (var y = 0; y < height; y++)
    {
        for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            var island = x >= 50 && x < 250 && y >= 50 && y < 150;
            expected[i + 1] = island ? (byte)0 : (byte)255;
            expected[i + 2] = island ? (byte)255 : (byte)0;
            expected[i + 3] = 255;
        }
    }

    var actualRect = pixels.Fill(start, new SKColor(0, 255, 0, 255));
    if (actualRect != new PixelRect(0, 0, width, height))
        throw new InvalidOperationException($"the transparent fill region is {actualRect}");

    var actual = pixels.ToPixels();
    for (var i = 0; i < expected.Length; i += 4)
    {
        if (actual[i] != expected[i] ||
            actual[i + 1] != expected[i + 1] ||
            actual[i + 2] != expected[i + 2] ||
            actual[i + 3] != expected[i + 3])
        {
            var pixel = i / 4;
            throw new InvalidOperationException(
                $"the transparent fill differs at {pixel % width},{pixel / width}");
        }
    }

    if (pixels.ColorAt(new PixelPoint(100, 100)).Red != 255)
        throw new InvalidOperationException("the transparent fill crossed the opaque island");
});

Run("tile flood fill stays sparse on a 10000 px canvas", () =>
{
    const int size = 10000;
    using var pixels = new LayerPixels(size, size);

    // A closed one-pixel rectangle is a 4-connected barrier inside tile (0,0).
    var ring = new List<PixelPoint>();
    for (var x = 108; x <= 148; x++)
    {
        ring.Add(new PixelPoint(x, 108));
        ring.Add(new PixelPoint(x, 148));
    }

    for (var y = 109; y < 148; y++)
    {
        ring.Add(new PixelPoint(108, y));
        ring.Add(new PixelPoint(148, y));
    }

    pixels.PaintPixels(ring, new SKColor(0, 0, 255, 255));
    using var cow = pixels.Clone();

    var before = GC.GetAllocatedBytesForCurrentThread();
    var started = Stopwatch.GetTimestamp();
    var dirty = pixels.Fill(new PixelPoint(128, 128), new SKColor(255, 0, 0, 255));
    var fillMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

    Console.WriteLine(
        $"      10000x10000 enclosed fill {fillMs:0} ms, {allocated / 1024.0:0} KiB managed, {pixels.Grid.Count} tile(s)");

    if (dirty is not PixelRect rect ||
        rect.X != 109 || rect.Y != 109 ||
        rect.Width != 39 || rect.Height != 39)
    {
        throw new InvalidOperationException($"the enclosed fill region is wrong: {dirty}");
    }

    var inside = pixels.ColorAt(new PixelPoint(128, 128));
    if (inside.Red != 255 || inside.Alpha != 255)
        throw new InvalidOperationException($"the enclosed fill missed: {inside}");

    if (pixels.ColorAt(new PixelPoint(109, 128)).Red != 255 ||
        pixels.ColorAt(new PixelPoint(147, 128)).Red != 255)
    {
        throw new InvalidOperationException("the enclosed fill stopped short of the barrier");
    }

    if (pixels.ColorAt(new PixelPoint(200, 128)).Alpha != 0)
        throw new InvalidOperationException("the fill escaped the closed barrier");

    if (pixels.ColorAt(new PixelPoint(108, 128)).Blue != 255)
        throw new InvalidOperationException("the fill overwrote the barrier");

    if (pixels.Grid.Count != 1)
        throw new InvalidOperationException($"the sparse fill allocated {pixels.Grid.Count} tiles");

    var original = cow.ColorAt(new PixelPoint(128, 128));
    if (original.Alpha != 0)
        throw new InvalidOperationException("the sparse fill mutated the copy-on-write snapshot");

    if (allocated > 8 * 1024 * 1024)
        throw new InvalidOperationException(
            $"the enclosed fill allocated {allocated / 1024} KiB instead of staying tile-local");

    if (fillMs > 1000)
        throw new InvalidOperationException($"the enclosed fill took {fillMs:0} ms");
});

Run("layer model owns tiles through import, resize and clone", () =>
{
    const int width = 300;
    const int height = 200;
    var source = new byte[width * height * 4];
    for (var y = 0; y < height; y++)
    {
        for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            source[i] = (byte)(x % 251);
            source[i + 1] = (byte)(y % 241);
            source[i + 2] = 120;
            source[i + 3] = 255;
        }
    }

    var layer = new LayerModel(width, height, source, "layer");
    var clone = new LayerModel(width, height, layer.Pixels.Clone(), "clone");

    PaintRect(clone.Pixels.Grid, new PixelRect(10, 10, 20, 20), new SKColor(255, 0, 0, 255));
    var original = layer.Pixels.ColorAt(new PixelPoint(15, 15));
    if (original.Red == 255)
        throw new InvalidOperationException("painting the clone changed the source layer");

    layer.Resize(150, 100);
    if (layer.Width != 150 || layer.Height != 100 || layer.Pixels.Width != 150)
        throw new InvalidOperationException("the layer did not resize");

    layer.Dispose();
    clone.Dispose();
});

Run("layer resize crops instead of scaling", () =>
{
    const int width = 300;
    const int height = 200;
    var source = new byte[width * height * 4];
    for (var y = 0; y < height; y++)
    {
        for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            source[i] = (byte)(x % 251);
            source[i + 1] = (byte)(y % 241);
            source[i + 2] = 50;
            source[i + 3] = 255;
        }
    }

    using var pixels = LayerPixels.Import(source, width, height);
    pixels.Resize(150, 100);

    var kept = pixels.ColorAt(new PixelPoint(149, 99));
    if (pixels.Width != 150 || pixels.Height != 100 || kept.Blue != 149 || kept.Green != 99 || kept.Red != 50)
        throw new InvalidOperationException($"the resize scaled or shifted the content: {kept}");
});

Run("layer resize pads new region with transparent pixels", () =>
{
    const int width = 100;
    const int height = 50;
    var source = new byte[width * height * 4];
    for (var y = 0; y < height; y++)
    {
        for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            source[i] = (byte)(x % 251);
            source[i + 1] = (byte)(y % 241);
            source[i + 2] = 50;
            source[i + 3] = 255;
        }
    }

    using var pixels = LayerPixels.Import(source, width, height);
    pixels.Resize(200, 100);

    var kept = pixels.ColorAt(new PixelPoint(99, 49));
    if (pixels.Width != 200 || pixels.Height != 100 ||
        kept.Alpha != 255 || kept.Blue != 99 || kept.Green != 49 || kept.Red != 50)
    {
        throw new InvalidOperationException($"the resize dropped or changed the source pixels: {kept}");
    }

    foreach (var point in new[]
    {
        new PixelPoint(100, 49),
        new PixelPoint(150, 25),
        new PixelPoint(99, 50),
        new PixelPoint(199, 99),
    })
    {
        var padded = pixels.ColorAt(point);
        if (padded.Alpha != 0)
            throw new InvalidOperationException($"the padded pixel {point.X},{point.Y} is not transparent: {padded}");
    }
});

Run("layer model notifies pixel replacement on resize", () =>
{
    const int width = 300;
    const int height = 200;
    var source = new byte[width * height * 4];
    for (var i = 0; i < source.Length; i += 4)
        source[i + 3] = 255;

    var layer = new LayerModel(width, height, source, "layer");
    var changed = new List<string?>();
    layer.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
    layer.Resize(150, 100);

    if (!changed.Contains(nameof(LayerModel.Width)) ||
        !changed.Contains(nameof(LayerModel.Height)) ||
        !changed.Contains(nameof(LayerModel.Pixels)))
    {
        throw new InvalidOperationException("the resize did not notify size and pixels");
    }

    layer.Dispose();
});

Run("layer composite fast paths keep the layer", () =>
{
    using var pixels = new LayerPixels(10, 10);
    PaintRect(pixels.Grid, new PixelRect(0, 0, 10, 10), new SKColor(255, 0, 0, 255));

    var source = new LayerModel(10, 10, pixels, "source");
    using var merged = LayerPixels.Composite([source], 10, 10);
    if (merged.ColorAt(new PixelPoint(5, 5)).Red != 255)
        throw new InvalidOperationException("the single-layer composite lost the pixels");

    var empty = new LayerModel(10, 10, "empty");
    using var composite = LayerPixels.Composite([empty], 10, 10);
    if (!composite.IsEmpty)
        throw new InvalidOperationException("the empty composite holds tiles");

    empty.Dispose();
});

Run("layer clipboard snapshots share tiles and replace previous", () =>
{
    var source = new byte[300 * 200 * 4];
    for (var i = 0; i < source.Length; i += 4)
    {
        source[i] = 30;
        source[i + 1] = 70;
        source[i + 2] = 120;
        source[i + 3] = 255;
    }

    var layer = new LayerModel(300, 200, source, "layer");
    var snapshotLayer = new LayerModel(300, 200, layer.Pixels.Clone(), "copy");
    var token = Pixeller.AppServices.EditorUI.LayerPanel.LayerClipboard.Replace([snapshotLayer]);

    var taken = Pixeller.AppServices.EditorUI.LayerPanel.LayerClipboard.Take(token);
    if (taken is not { Count: 1 })
        throw new InvalidOperationException("the clipboard snapshot is missing");

    var pasted = new LayerModel(300, 200, taken[0].Pixels.Clone(), "paste");
    if (!ReferenceEquals(layer.Pixels.Grid.Get(0, 0), pasted.Pixels.Grid.Get(0, 0)))
        throw new InvalidOperationException("the clipboard copied pixels instead of sharing tiles");

    pasted.Pixels.PaintPixels([new PixelPoint(10, 10)], new SKColor(255, 0, 0, 255));
    var original = layer.Pixels.ColorAt(new PixelPoint(10, 10));
    if (original.Red == 255)
        throw new InvalidOperationException("editing a pasted layer changed the original");

    Pixeller.AppServices.EditorUI.LayerPanel.LayerClipboard.Replace([]);
    if (snapshotLayer.Pixels.Grid.Count != 0)
        throw new InvalidOperationException("the previous clipboard snapshot was not released");

    layer.Dispose();
    pasted.Dispose();
});

Run("tile opacity requires every pixel to be opaque", () =>
{
    const int size = 256;
    var data = new byte[size * size * 4];
    for (var i = 0; i < size * size; i++)
    {
        data[i * 4] = 10;
        data[i * 4 + 1] = 20;
        data[i * 4 + 2] = 30;
        data[i * 4 + 3] = 255;
    }

    var opaque = TileGrid.Import(data, size, size);
    using (opaque)
    {
        if (opaque.Get(0, 0) is not { IsOpaque: true })
            throw new InvalidOperationException("a fully opaque tile was not marked opaque");
    }

    var hole = (50 * size + 50) * 4;
    data[hole + 3] = 0;
    var withHole = TileGrid.Import(data, size, size);
    using (withHole)
    {
        if (withHole.Get(0, 0) is not { IsOpaque: false })
            throw new InvalidOperationException("a tile with a transparent hole was marked opaque");
    }

    for (var i = 0; i < size * size; i++)
        data[i * 4 + 3] = 128;

    var translucent = TileGrid.Import(data, size, size);
    using (translucent)
    {
        if (translucent.Get(0, 0) is not { IsOpaque: false })
            throw new InvalidOperationException("a translucent tile was marked opaque");
    }
});

Run("tile painting clamps the document edge into its border", () =>
{
    var grid = new TileGrid(256, 256);
    using (grid)
    {
        PaintRect(grid, new PixelRect(0, 0, 4, 256), new SKColor(255, 0, 0, 255));
        PaintRect(grid, new PixelRect(0, 0, 256, 4), new SKColor(0, 0, 255, 255));

        var tile = grid.Get(0, 0);
        if (tile?.Texture is null)
            throw new InvalidOperationException("the edge stroke did not create a texture");

        using var bitmap = SKBitmap.FromImage(tile.Texture.Image);
        var left = bitmap.GetPixel(1, 100);
        if (left.Red != 255)
            throw new InvalidOperationException($"the left document edge is not clamped: {left}");

        var top = bitmap.GetPixel(100, 1);
        if (top.Blue != 255)
            throw new InvalidOperationException($"the top document edge is not clamped: {top}");
    }
});

Run("tile painting seeds a border from a right neighbour", () =>
{
    var grid = new TileGrid(512, 256);
    using (grid)
    {
        PaintRect(grid, new PixelRect(256, 10, 4, 8), new SKColor(255, 0, 0, 255));
        PaintRect(grid, new PixelRect(100, 10, 4, 8), new SKColor(0, 0, 255, 255));

        var left = grid.Get(0, 0);
        if (left?.Texture is null)
            throw new InvalidOperationException("the left tile is missing");

        using var bitmap = SKBitmap.FromImage(left.Texture.Image);
        var border = bitmap.GetPixel(TileGrid.Border + TileGrid.TileSize + 1, 11 + TileGrid.Border);
        if (border.Red != 255)
            throw new InvalidOperationException($"the right neighbour border was not seeded: {border}");
    }
});

Run("partial tile clamps its far document edge", () =>
{
    var grid = new TileGrid(300, 100);
    using (grid)
    {
        PaintRect(grid, new PixelRect(299, 0, 1, 100), new SKColor(255, 0, 0, 255));

        var tile = grid.Get(1, 0);
        if (tile?.Texture is null)
            throw new InvalidOperationException("the partial tile is missing");

        using var bitmap = SKBitmap.FromImage(tile.Texture.Image);
        var right = bitmap.GetPixel(100, 50);
        if (right.Red != 255)
            throw new InvalidOperationException($"the partial right edge is not clamped: {right}");

        var bottom = bitmap.GetPixel(100, 150);
        if (bottom.Red != 255)
            throw new InvalidOperationException($"the partial bottom edge is not clamped: {bottom}");
    }
});

Run("tile painting syncs the border of a left neighbour", () =>
{
    var grid = new TileGrid(512, 256);
    using (grid)
    {
        PaintRect(grid, new PixelRect(100, 100, 10, 10), new SKColor(0, 0, 255, 255));
        PaintRect(grid, new PixelRect(256, 10, 4, 20), new SKColor(255, 0, 0, 255));

        var left = grid.Get(0, 0);
        if (left?.Texture is null)
            throw new InvalidOperationException("the left tile is missing");

        using var bitmap = SKBitmap.FromImage(left.Texture.Image);
        var border = bitmap.GetPixel(TileGrid.Border + TileGrid.TileSize + 1, 10 + TileGrid.Border);
        if (border.Red != 255)
            throw new InvalidOperationException($"the left neighbour border missed the stroke: {border}");
    }
});

Run("translucent layer does not occlude the layer below", () =>
{
    var bottom = new TileGrid(256, 256);
    var top = new TileGrid(256, 256);
    using (bottom)
    using (top)
    {
        bottom.Set(0, 0, TileData.Solid(new SKColor(0, 0, 255, 255)));
        top.Set(0, 0, TileData.Solid(new SKColor(255, 0, 0, 128)));

        using var plan = TileScenePlan.Rent();
        plan.Build(
            [new TileLayer(bottom, 1f, true), new TileLayer(top, 1f, true)],
            bottom.Width,
            bottom.Height,
            SKRect.Create(256, 256),
            0,
            0,
            1f);

        using var bitmap = new SKBitmap(256, 256);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        TileScene.Draw(canvas, plan, 0, 0, 1f, BitmapInterpolationMode.None, 1f, null);

        var blended = bitmap.GetPixel(100, 100);
        if (blended.Blue < 40 || blended.Red > 200)
            throw new InvalidOperationException($"the translucent tile hid the bottom: {blended}");
    }
});

Run("large layer copy helpers stay cheap", () =>
{
    const int width = 4000;
    const int height = 3000;
    const int thumbW = 36;
    const int thumbH = 27;

    var empty = new LayerModel(width, height, "empty");
    var started = Stopwatch.GetTimestamp();
    var duplicate = new LayerModel(width, height, empty.Pixels.Clone(), "copy");
    var cloneMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    var solidData = new byte[width * height * 4];
    for (var i = 0; i < solidData.Length; i += 4)
    {
        solidData[i] = 20;
        solidData[i + 1] = 60;
        solidData[i + 2] = 120;
        solidData[i + 3] = 255;
    }

    using var solid = LayerPixels.Import(solidData, width, height);
    started = Stopwatch.GetTimestamp();
    var thumb = solid.CreateThumbnail(thumbW, thumbH);
    var thumbMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    started = Stopwatch.GetTimestamp();
    var pixels = solid.ToPixels();
    var copyMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    Console.WriteLine($"      4k empty duplicate {cloneMs:0} ms, solid thumb {thumbMs:0} ms, solid readback {copyMs:0} ms");

    if (cloneMs > 50 || thumbMs > 100 || copyMs > 150)
        throw new InvalidOperationException($"layer copy helpers are slow: {cloneMs:0}/{thumbMs:0}/{copyMs:0} ms");

    if (thumb[0] != 20 || thumb[1] != 60 || thumb[2] != 120)
        throw new InvalidOperationException("the thumbnail colour is wrong");

    empty.Dispose();
    duplicate.Dispose();
});

Run("merging two large layers stays practical", () =>
{
    const int width = 2000;
    const int height = 1500;
    var lower = new byte[width * height * 4];
    var upper = new byte[width * height * 4];
    for (var i = 0; i < width * height; i++)
    {
        lower[i * 4] = 255;
        lower[i * 4 + 3] = 255;
        upper[i * 4] = (byte)(i % 251);
        upper[i * 4 + 1] = 120;
        upper[i * 4 + 2] = 255;
        upper[i * 4 + 3] = 255;
    }

    using var lowerPixels = LayerPixels.Import(lower, width, height);
    using var upperPixels = LayerPixels.Import(upper, width, height);
    var lowerLayer = new LayerModel(width, height, lowerPixels, "lower");
    var upperLayer = new LayerModel(width, height, upperPixels, "upper") { Opacity = 0.5f };

    var started = Stopwatch.GetTimestamp();
    using var merged = LayerPixels.Composite([upperLayer, lowerLayer], width, height);
    var mergeMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    Console.WriteLine($"      2000x1500 merge of two layers {mergeMs:0} ms, {merged.Grid.Count} tiles");

    var color = merged.ColorAt(new PixelPoint(1000, 750));
    if (color.Alpha != 255 || color.Red < 90)
        throw new InvalidOperationException($"the merged pixel is wrong: {color}");

    if (mergeMs > 1500)
        throw new InvalidOperationException($"the merge took {mergeMs:0} ms");
});

Run("4000x3000 layer imports and accepts a stroke", () =>
{
    const int width = 4000;
    const int height = 3000;
    var data = new byte[width * height * 4];
    for (var i = 0; i < width * height; i++)
    {
        data[i * 4] = (byte)(i % 251);
        data[i * 4 + 1] = (byte)(i / width % 241);
        data[i * 4 + 2] = 100;
        data[i * 4 + 3] = 255;
    }

    var started = Stopwatch.GetTimestamp();
    using var pixels = LayerPixels.Import(data, width, height);
    var importMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    var points = new List<PixelPoint>();
    for (var x = 100; x < 140; x++)
        points.Add(new PixelPoint(x, 100));

    started = Stopwatch.GetTimestamp();
    pixels.PaintPixels(points, new SKColor(255, 0, 0, 255));
    var strokeMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    started = Stopwatch.GetTimestamp();
    var thumb = pixels.CreateThumbnail(36, 27);
    var thumbMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    Console.WriteLine($"      4000x3000 import {importMs:0} ms, {pixels.Grid.Count} tiles, stroke {strokeMs:0} ms, thumb {thumbMs:0} ms");

    if (thumbMs > 250)
        throw new InvalidOperationException($"the photo thumbnail took {thumbMs:0} ms");

    if (thumb.Length < 4 || thumb[2] < 90)
        throw new InvalidOperationException("the textured thumbnail lost its pixels");

    if (pixels.Grid.Count == 0 || pixels.ColorAt(new PixelPoint(120, 100)).Red != 255)
        throw new InvalidOperationException("the stroke did not land");
    if (importMs > 3000 || strokeMs > 100)
        throw new InvalidOperationException($"the layer is too slow: import {importMs:0} ms, stroke {strokeMs:0} ms");
});

Run("model resize applies both dimensions once", () =>
{
    var model = new PixelModel { Width = 100, Height = 50 };
    var changes = 0;
    model.SizeChanged += () => changes++;

    model.Resize(200, 100);
    if (model.Width != 200 || model.Height != 100 || changes != 1)
        throw new InvalidOperationException(
            $"the resize produced {model.Width}x{model.Height} with {changes} notifications");

    model.Resize(200, 100);
    if (changes != 1)
        throw new InvalidOperationException("an unchanged resize notified again");
});

Run("model resize transaction carries the canvas and fit scale together", () =>
{
    var model = new PixelModel { Width = 4000, Height = 3000 };
    var editor = new Pixeller.ViewModels.EditorVM(model);
    editor.AdjustCanvas(800, 600, resetView: true);

    var notifications = 0;
    var dimensions = new List<(int Width, int Height)>();
    var scaleUpdatedInTransaction = false;

    model.SizeChanged += () =>
    {
        notifications++;
        dimensions.Add((model.Width, model.Height));

        // The view's fit scale now runs inside the same SizeChanged turn as
        // the layer resize, not in a later dispatcher post.
        editor.AdjustCanvas(800, 600);
        scaleUpdatedInTransaction = Math.Abs(editor.BaseScale - 0.32) < 1e-9;
    };

    model.Resize(2000, 1000);

    if (notifications != 1 || dimensions[0] != (2000, 1000))
        throw new InvalidOperationException("the resize did not deliver one final pair");
    if (!scaleUpdatedInTransaction || Math.Abs(editor.MinScale - 0.2) > 1e-9)
        throw new InvalidOperationException(
            $"the fit scale did not use the resized model: base {editor.BaseScale}, min {editor.MinScale}");
});

Run("small zoom has no minimum pixel width", () =>
{
    var layout = new PixelCanvasLayout(
        new Avalonia.Size(400, 300),
        1000,
        800,
        0.05,
        new Vector2(0, 0),
        1);

    var oneSourcePixel = layout.SrcToDipX(1) - layout.SrcToDipX(0);
    if (Math.Abs(oneSourcePixel - 0.05) > 1e-9)
        throw new InvalidOperationException(
            $"a source pixel at 5% is {oneSourcePixel} DIP wide instead of its scale");
});

Run("live stroke finish keeps the flushed image alive", () =>
{
    // Tile (1,1) is interior: ClampDocumentEdges does not run, so Finish hits
    // the unchanged-surface snapshot path that used to alias the grid image.
    using var pixels = new LayerPixels(768, 768);
    pixels.BeginStroke(new SKColor(255, 0, 0, 255));
    pixels.AddStrokePixels(Points(new PixelRect(256, 256, 256, 256)));

    if (pixels.FlushStroke().Length == 0)
        throw new InvalidOperationException("the live frame did not commit the tile");

    var flushed = pixels.Grid.Get(1, 1);
    if (flushed?.Texture is null || flushed.Texture.Image.Handle == IntPtr.Zero)
        throw new InvalidOperationException("the flushed tile has no live image");

    var handle = flushed.Texture.Image.Handle;
    pixels.EndStroke();

    var finished = pixels.Grid.Get(1, 1);
    if (!ReferenceEquals(flushed, finished))
        throw new InvalidOperationException("Finish rebuilt an unchanged flushed tile");
    if (finished!.Texture!.Image.Handle != handle || handle == IntPtr.Zero)
        throw new InvalidOperationException("Finish disposed the flushed tile image");
    if (!finished.IsOpaque)
        throw new InvalidOperationException("Finish did not upgrade the opaque stroke tile");

    if (pixels.ColorAt(new PixelPoint(300, 300)).Red != 255)
        throw new InvalidOperationException("the finished stroke lost its pixels");
});

Run("plan lease keeps a replaced stroke texture readable", () =>
{
    using var pixels = new LayerPixels(512, 256);
    pixels.BeginStroke(new SKColor(255, 0, 0, 255));
    pixels.AddStrokePixels([new PixelPoint(10, 10), new PixelPoint(11, 10)]);
    pixels.FlushStroke();

    var firstFrame = pixels.Grid.Get(0, 0);
    if (firstFrame?.Texture is null)
        throw new InvalidOperationException("the first stroke frame has no texture");

    var plan = TileScenePlan.Rent();
    plan.Build(
        [new TileLayer(pixels.Grid, 1f, true)],
        512,
        256,
        SKRect.Create(512, 256),
        0,
        0,
        1f);

    if (plan.Count != 1 || !ReferenceEquals(plan.Items[0].Tile, firstFrame))
        throw new InvalidOperationException("the plan did not retain the first stroke frame");

    pixels.AddStrokePixels([new PixelPoint(30, 10), new PixelPoint(31, 10)]);
    pixels.FlushStroke();

    if (ReferenceEquals(pixels.Grid.Get(0, 0), firstFrame))
        throw new InvalidOperationException("the second flush did not replace the tile");

    if (firstFrame.Texture.Image.Handle == IntPtr.Zero)
        throw new InvalidOperationException("the plan lease lost its texture on replacement");

    using (var bitmap = SKBitmap.FromImage(firstFrame.Texture.Image))
    {
        if (bitmap.GetPixel(10 + TileGrid.Border, 10 + TileGrid.Border).Red != 255)
            throw new InvalidOperationException("the leased first frame lost its pixels");
    }

    pixels.EndStroke();

    var final = pixels.Grid.Get(0, 0);
    if (final?.Texture is null || final.Texture.Image.Handle == IntPtr.Zero)
        throw new InvalidOperationException("Finish replaced the current flushed tile");
    if (pixels.ColorAt(new PixelPoint(30, 10)).Red != 255)
        throw new InvalidOperationException("the live stroke pixels are missing after finish");

    plan.Dispose();
    if (firstFrame.Texture.Image.Handle != IntPtr.Zero)
        throw new InvalidOperationException("the replaced frame outlived its last lease");
});

Run("photo strokes and hover sampling stress the tile read path", () =>
{
    const int width = 1600;
    const int height = 1200;
    var data = new byte[width * height * 4];
    for (var y = 0; y < height; y++)
    {
        for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            data[i] = (byte)(x % 251);
            data[i + 1] = (byte)(y % 241);
            data[i + 2] = (byte)((x + y) % 239);
            data[i + 3] = 255;
        }
    }

    using var pixels = LayerPixels.Import(data, width, height);
    var layer = new LayerModel(width, height, pixels, "photo");
    var lastPoints = new List<PixelPoint>();

    pixels.BeginStroke(new SKColor(255, 0, 0, 255));
    for (var frame = 0; frame < 8; frame++)
    {
        var points = new List<PixelPoint>();
        for (var step = 0; step < 40; step++)
            points.Add(new PixelPoint(100 + frame * 16 + step * 4, 100 + frame * 12 + step * 3));

        pixels.AddStrokePixels(points);
        if (pixels.FlushStroke().Length == 0)
            throw new InvalidOperationException($"frame {frame} did not flush a tile");

        foreach (var point in points)
        {
            var color = BitmapService.GetCompositePixelColor([layer], point);
            if (color.A != 255)
                throw new InvalidOperationException($"the hover read at {point} lost its layer: {color}");
        }

        if (pixels.CreateThumbnail(36, 27).Length != 36 * 27 * 4)
            throw new InvalidOperationException($"frame {frame} thumbnail is malformed");

        lastPoints = points;
    }

    pixels.EndStroke();
    foreach (var point in lastPoints)
    {
        var color = pixels.ColorAt(point);
        if (color.Red != 255 || color.Alpha != 255)
            throw new InvalidOperationException($"the stroke pixel {point} is wrong: {color}");
    }
});

Run("twenty COW copies cull to the top opaque tile set", () =>
{
    const int width = 4000;
    const int height = 3000;
    var data = new byte[width * height * 4];
    for (var i = 0; i < width * height; i++)
    {
        data[i * 4] = 40;
        data[i * 4 + 1] = 80;
        data[i * 4 + 2] = 120;
        data[i * 4 + 3] = 255;
    }

    var basePixels = LayerPixels.Import(data, width, height);
    var copies = new List<LayerPixels>();
    var layers = new List<TileLayer>();
    try
    {
        for (var i = 0; i < 20; i++)
        {
            var copy = basePixels.Clone();
            copies.Add(copy);
            layers.Add(new TileLayer(copy.Grid, 1f, true));
        }

        // The top copy owns one distinct red tile so the retained item is
        // identifiable; all other tiles stay shared copy-on-write.
        var top = copies[^1];
        top.Grid.Set(0, 0, TileData.Solid(new SKColor(255, 0, 0, 255)));

        if (ReferenceEquals(copies[0].Grid, copies[1].Grid) ||
            !ReferenceEquals(copies[0].Grid.Get(1, 1), copies[1].Grid.Get(1, 1)))
        {
            throw new InvalidOperationException("the copies are not distinct grids sharing tiles");
        }

        var columns = (width + TileGrid.TileSize - 1) / TileGrid.TileSize;
        var rows = (height + TileGrid.TileSize - 1) / TileGrid.TileSize;
        var visible = columns * rows;

        using var plan = TileScenePlan.Rent();
        plan.Build(layers, width, height, SKRect.Create(width, height), 0, 0, 1f);

        if (plan.Count != visible)
            throw new InvalidOperationException($"the plan kept {plan.Count} of {visible} visible slots");
        if (!plan.Items.Any(item => item.Tile.SolidColor.Red == 255))
            throw new InvalidOperationException("the top tile is not in the plan");

        var singleLayer = new List<TileLayer> { layers[^1] };
        using var singlePlan = TileScenePlan.Rent();
        singlePlan.Build(singleLayer, width, height, SKRect.Create(width, height), 0, 0, 1f);
        if (singlePlan.Count != visible)
            throw new InvalidOperationException($"the one-layer plan has {singlePlan.Count} of {visible} items");

        double BuildAverage(IReadOnlyList<TileLayer> source)
        {
            const int reps = 8;
            var started = Stopwatch.GetTimestamp();
            for (var i = 0; i < reps; i++)
            {
                using var rented = TileScenePlan.Rent();
                rented.Build(source, width, height, SKRect.Create(width, height), 0, 0, 1f);
            }

            return Stopwatch.GetElapsedTime(started).TotalMilliseconds / reps;
        }

        var build1 = BuildAverage(singleLayer);
        var build20 = BuildAverage(layers);

        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);

        double DrawOnce(TileScenePlan source)
        {
            var started = Stopwatch.GetTimestamp();
            TileScene.Draw(
                canvas,
                source,
                0,
                0,
                1f,
                BitmapInterpolationMode.None,
                1f,
                null);
            return Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }

        var draw1 = DrawOnce(singlePlan);
        var draw20 = DrawOnce(plan);

        Console.WriteLine(
            $"      4k 20 COW: items {plan.Count}; " +
            $"build 1={build1:0.00} 20={build20:0.00} ms; " +
            $"draw 1={draw1:0.00} 20={draw20:0.00} ms");

        // The whole stack must cost like one visible layer, not 20x. The
        // additive margin keeps this a ratio check, not a machine-speed test.
        if (build20 > build1 * 3 + 30)
            throw new InvalidOperationException(
                $"20 COW copies build in {build20:0.0} ms vs {build1:0.0} ms for one");
        if (draw20 > draw1 * 3 + 50)
            throw new InvalidOperationException(
                $"20 COW copies draw in {draw20:0.0} ms vs {draw1:0.0} ms for one");
    }
    finally
    {
        foreach (var copy in copies)
            copy.Dispose();
        basePixels.Dispose();
    }
});

Run("high quality cubic is continuous across 1:1", () =>
{
    const int srcW = 17;
    const int srcH = 3;
    const int line = 8;
    const byte background = 64;
    const byte ink = 240;

    using var source = new SKBitmap(srcW, srcH, SKColorType.Bgra8888, SKAlphaType.Premul);
    source.Erase(new SKColor(background, background, background));
    for (var y = 0; y < srcH; y++)
        source.SetPixel(line, y, new SKColor(ink, ink, ink));
    using var image = SKImage.FromBitmap(source);

    (int Peak, int Halo) Sample(float zoom, SKCubicResampler kernel)
    {
        var width = (int)MathF.Ceiling(srcW * zoom + 4f);
        using var dst = new SKBitmap(width, 1, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(dst))
        {
            canvas.Clear(SKColors.Black);
            canvas.Save();
            canvas.Translate(1.5f, 0f);
            canvas.Scale(zoom, 1f);
            canvas.DrawImage(image, 0f, 0f, new SKSamplingOptions(kernel));
            canvas.Restore();
        }

        var peak = 0;
        var halo = 0;
        for (var x = 4; x < width - 4; x++)
        {
            var value = dst.GetPixel(x, 0).Red;
            peak = Math.Max(peak, value);
            halo = Math.Max(halo, background - value);
        }

        return (peak, halo);
    }

    var catmull = SKCubicResampler.CatmullRom;
    var below = Sample(0.99f, TileSampling.CubicForZoom(0.99f, 0));
    var exact = Sample(1f, TileSampling.CubicForZoom(1f, 0));
    var above = Sample(1.01f, TileSampling.CubicForZoom(1.01f, 0));
    var catBelow = Sample(0.99f, catmull);
    var catExact = Sample(1f, catmull);
    var catAbove = Sample(1.01f, catmull);
    var mitchellAbove = Sample(1.01f, TileSampling.Mitchell);
    Console.WriteLine(
        $"      1px line peak/halo: 99% {below.Peak}/{below.Halo} (CatmullRom {catBelow.Peak}/{catBelow.Halo}), " +
        $"100% {exact.Peak}/{exact.Halo} (CatmullRom {catExact.Peak}/{catExact.Halo}), " +
        $"101% {above.Peak}/{above.Halo} (CatmullRom {catAbove.Peak}/{catAbove.Halo}, " +
        $"Mitchell {mitchellAbove.Peak}/{mitchellAbove.Halo})");

    // 100% and just above must belong to the same kernel family. The old
    // Mitchell switch dropped the peak by over 60 levels here.
    if (Math.Abs(exact.Peak - above.Peak) > 2 || Math.Abs(exact.Halo - above.Halo) > 1)
    {
        throw new InvalidOperationException(
            $"the cubic jumps across 1:1: 100% {exact.Peak}/{exact.Halo}, 101% {above.Peak}/{above.Halo}");
    }

    if (exact.Peak < catExact.Peak - 2 || above.Peak < catAbove.Peak - 2)
    {
        throw new InvalidOperationException(
            $"the cubic is blurred at 100-101%: {exact.Peak}/{above.Peak} vs CatmullRom {catExact.Peak}/{catAbove.Peak}");
    }

    if (above.Peak < mitchellAbove.Peak + 4)
    {
        throw new InvalidOperationException(
            $"101% is blurred like Mitchell: peak {above.Peak} vs {mitchellAbove.Peak}");
    }

    // Just below 100% the base kernel has started its small downscale blend,
    // so it is slightly softer than CatmullRom but still far sharper than
    // linear (no hidden fallback).
    if (below.Peak > catBelow.Peak - 2 || below.Halo > catBelow.Halo - 2)
    {
        throw new InvalidOperationException(
            $"the 1:1 edge is not softer than CatmullRom: {below.Peak}/{below.Halo} " +
            $"vs {catBelow.Peak}/{catBelow.Halo}");
    }

    if (below.Peak < catBelow.Peak - 8)
    {
        throw new InvalidOperationException(
            $"the 1:1 edge fell back to a linear-like kernel: peak {below.Peak} vs CatmullRom {catBelow.Peak}");
    }
});

Console.WriteLine(failures == 0 ? "All checks passed." : $"{failures} check(s) failed.");

return failures == 0 ? 0 : 1;
