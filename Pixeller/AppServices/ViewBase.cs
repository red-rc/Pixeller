using Pixeller.AppServices.Shell;
using Pixeller.Models.Canvas;
using ReactiveUI.SourceGenerators;
using System;
using System.Threading.Tasks;

namespace Pixeller.AppServices;

public abstract partial class ViewBase : ReactiveObject
{
    [Reactive] public partial bool IsLoading { get; set; } = false;
    [Reactive] public partial bool IsImporting { get; set; } = false;
    [Reactive] public partial double ProgressValue { get; set; } = 0;

    public async Task<PixelModel?> RunLoadAsync(Task<PixelModel?> load, bool showError = false)
    {
        IsLoading = true;

        try
        {
            PixelModel? model = null;
            try { model = await load; }
            catch (Exception) { model = null; }

            if (model is null)
            {
                if (showError) await ActionService.ShowError(LocalizationService.Get("ImageLoadingError"));
                return null;
            }

            return model;
        }
        finally { IsLoading = false; }
    }

    public async Task RunExportAsync(Task load)
    {
        IsLoading = true;

        try { await load; }
        finally { IsLoading = false; }
    }

    public void BeginImport(int fileCount)
    {
        ProgressValue = 0;
        IsLoading = true;
        IsImporting = fileCount > 2;

        if (IsImporting)
            _ = CrawlImportProgressAsync();
    }

    public void EndImport()
    {
        ProgressValue = 100;
        IsImporting = false;
        IsLoading = false;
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
