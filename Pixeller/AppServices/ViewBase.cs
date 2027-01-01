using Pixeller.AppServices.Shell;
using Pixeller.Helpers;
using Pixeller.Models.Canvas;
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

    public async Task<PixelModel?> RunLoadAsync(Task<PixelModel?> load, bool showError = false)
    {
        try
        {
            var model = await WaitCursorHelper.RunWithWaitCursorAsync(load, v => IsImporting = v, 300);

            if (model is null)
            {
                if (showError) await ActionService.ShowError(LocalizationService.Get("ImageLoadingError"));
                return null;
            }

            return model;
        }
        catch (Exception)
        {
            if (showError) await ActionService.ShowError(LocalizationService.Get("ImageLoadingError"));
            return null;
        }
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
        IsImporting = fileCount >= 3;
        IsWaitCursor = fileCount is >= 1 and <= 2;

        if (IsImporting)
            _ = CrawlImportProgressAsync();
    }

    public void EndImport()
    {
        ProgressValue = 100;
        IsImporting = false;
        IsWaitCursor = false;
    }

    private async Task CrawlImportProgressAsync()
    {
        while (IsImporting && ProgressValue < 90)
        {
            await Task.Delay(100);

            if (!IsImporting) return;
            ProgressValue = Math.Min(90, ProgressValue + 2);
        }
    }
}
