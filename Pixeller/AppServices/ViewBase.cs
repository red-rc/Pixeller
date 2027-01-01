using Avalonia.Threading;
using Pixeller.AppServices.Shell;
using Pixeller.Helpers;
using ReactiveUI.SourceGenerators;
using System;
using System.Threading.Tasks;

namespace Pixeller.AppServices;

public abstract partial class ViewBase : ReactiveObject
{
    [Reactive] public partial bool IsImporting { get; set; } = false;
    [Reactive] public partial bool IsExporting { get; set; } = false;
    [Reactive] public partial bool IsWaitCursor { get; set; } = false;
    [Reactive] public partial double ProgressValue { get; set; } = 0;

    private double _progressTarget;
    private bool _progressLoopRunning;

    public async Task<T?> RunLoadAsync<T>(Func<Task<T?>> load, bool showError = false) where T : class
    {
        ProgressValue = 0;
        _progressTarget = 0;

        try
        {
            var result = await WaitCursorHelper.RunWithWaitCursorAsync(async () =>
            {
                var loaded = await load();
                if (loaded is not null)
                {
                    ProgressValue = 100;
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
                }

                return loaded;
            }, v =>
            {
                IsImporting = v;
                if (v) StartProgressLoop();
            }, 300);

            if (result is null)
            {
                if (showError) await ActionService.ShowError(LocalizationService.Get("ImageLoadingError"));
                return null;
            }

            return result;
        }
        catch (Exception)
        {
            if (showError) await ActionService.ShowError(LocalizationService.Get("ImageLoadingError"));
            return null;
        }
    }

    public void ReportProgress(double value)
    {
        _progressTarget = Math.Max(_progressTarget, Math.Min(100, value));
        if (value >= 100) ProgressValue = 100;
        if (IsImporting) StartProgressLoop();
    }

    public async Task RunExportAsync(Task load)
    {
        IsExporting = true;
        IsWaitCursor = true;

        try { await load; }
        finally
        {
            IsExporting = false;
            IsWaitCursor = false;
        }
    }

    public void BeginImport(int fileCount)
    {
        ProgressValue = 0;
        _progressTarget = 0;
        IsImporting = fileCount >= 3;
        IsWaitCursor = fileCount is >= 1 and <= 2;

        if (IsImporting)
            StartProgressLoop();
    }

    public void EndImport()
    {
        ProgressValue = 100;
        IsImporting = false;
        IsWaitCursor = false;
    }

    private void StartProgressLoop()
    {
        if (_progressLoopRunning) return;

        _progressLoopRunning = true;
        _ = CrawlImportProgressAsync(10);
    }

    private async Task CrawlImportProgressAsync(int msDelay = 100)
    {
        try
        {
            while (IsImporting)
            {
                await Task.Delay(msDelay);

                if (!IsImporting) return;
                if (ProgressValue < _progressTarget)
                    ProgressValue = Math.Min(_progressTarget, ProgressValue + 2);
            }
        }
        finally
        {
            _progressLoopRunning = false;
        }
    }
}
