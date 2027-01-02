using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Pixeller.AppServices;
using Pixeller.AppServices.ImageProcessing;
using Pixeller.AppServices.Settings;
using Pixeller.AppServices.Shell;
using Pixeller.ViewModels;
using Pixeller.Windows;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace Pixeller;

public class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        Services.Navigation = new NavigationService();
        Services.WindowState = new WindowStateManager();

        ResourceManager.Initialize();
        var settings = SettingsManager.GetInstance;
        settings.Load();

        Services.Settings = settings;
    }
    
    public override void OnFrameworkInitializationCompleted()
    {
        var desktop = ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        desktop?.MainWindow = new MainWindow
        {
            DataContext = new MainWindowVM()
        };

        base.OnFrameworkInitializationCompleted();

        if (desktop is not null)
            Dispatcher.UIThread.Post(() => OpenStartupArgument(desktop.Args));

        #if DEBUG
            this.AttachDeveloperTools();
        #endif
    }

    private static void OpenStartupArgument(string[]? args)
    {
        var path = ResolveStartupPath(args);
        if (path is null) return;

        if (!ImageFileFormats.IsImageFile(path))
        {
            // TODO: Open .pxd documents here once the Pixeller document format exists.
            // .pxd is currently only a placeholder association; fall back to the start view.
            Trace.WriteLine($"[Startup] Ignoring unsupported file argument: {path}");
            return;
        }

        if (Services.Navigation.GetViewModel() is ViewBase vb)
            _ = LoadStartupFileAsync(vb, path);
    }

    private static string? ResolveStartupPath(string[]? args)
    {
        if (args is null) return null;

        foreach (var arg in args)
        {
            if (string.IsNullOrWhiteSpace(arg)) continue;
            if (arg.StartsWith('-')) continue;
            if (Directory.Exists(arg)) continue;
            if (!File.Exists(arg)) continue;
            return arg;
        }

        return null;
    }

    private static async Task LoadStartupFileAsync(ViewBase vb, string path)
    {
        try
        {
            var editor = await vb.RunLoadAsync(() => ActionService.LoadEditorFromPathAsync(path, vb.ReportProgress));
            if (editor is not null) Services.Navigation.NavigateTo(editor);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[Startup] Failed to open '{path}': {ex.Message}");
        }
    }
}