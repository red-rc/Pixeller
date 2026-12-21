using Pixeller.AppServices.Shell;
using Pixeller.Models.Canvas;
using ReactiveUI.SourceGenerators;
using System;
using System.Threading.Tasks;

namespace Pixeller.AppServices;

public abstract partial class ViewBase : ReactiveObject
{
    public bool IsLoading
    {
        get;
        set
        {
            if (field == value)
                return;

            field = value;
            this.RaisePropertyChanged();

            IsProgressBarVisible = value;
        }
    }

    [Reactive] public partial bool IsProgressBarVisible { get; set; } = false;
    [Reactive] public partial bool IsImporting { get; set; } = false;
    [Reactive] public partial double ImportProgress { get; set; } = 0;
    private bool _compositeBuildActive;

    public async Task<PixelModel?> RunLoadAsync(Task<PixelModel?> load)
    {
        IsLoading = true;

        try
        {
            var model = await load;

            if (model is null)
            {
                await ActionService.ShowError(LocalizationService.Get("ImageLoadingError"));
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
        IsLoading = true;
        IsImporting = fileCount > 2;

        if (IsImporting)
            _ = CrawlImportProgressAsync();
    }

    public void EndImport()
    {
        ImportProgress = 100;
        IsImporting = false;
        IsLoading = false;
    }

    public void BeginCompositeBuild()
    {
        _compositeBuildActive = true;
        ImportProgress = 0;
        IsImporting = true;
    }

    public void ReportCompositeBuild(double fraction)
    {
        if (!_compositeBuildActive)
            return;

        ImportProgress = Math.Max(ImportProgress, Math.Clamp(fraction, 0d, 1d) * 100d);
    }

    public void EndCompositeBuild() => _compositeBuildActive = false;

    private async Task CrawlImportProgressAsync()
    {
        while (IsImporting && _compositeBuildActive && ImportProgress < 90)
        {
            await Task.Delay(100);

            if (!IsImporting || !_compositeBuildActive)
                return;

            ImportProgress = Math.Min(90, ImportProgress + 2);
        }
    }
}
