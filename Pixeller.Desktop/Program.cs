using Avalonia;
using Avalonia.Rendering.Composition;
using ReactiveUI.Avalonia;
using System;

namespace Pixeller.Desktop;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions
            {
                RenderingMode = [
                    Win32RenderingMode.AngleEgl,
                    Win32RenderingMode.Wgl,
                    Win32RenderingMode.Software]
            })
            .With(new SkiaOptions
            {
                MaxGpuResourceSizeBytes = 4L * 1024 * 1024 * 1024
            })
            .UseReactiveUI(_ => { })
            .With(new CompositionOptions { UseSaveLayerRootClip = false })
            .LogToTrace();
}
