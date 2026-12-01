using Avalonia;
using Pixeller.AppServices.Shell;
using Pixeller.Models.Canvas;
using ReactiveUI.SourceGenerators;
using System;
using System.Threading.Tasks;

namespace Pixeller.AppServices;

public abstract partial class ViewBase : ReactiveObject
{
    private const int ProgressDelayMs = 500;
    private int _progressToken;

    public bool IsLoading
    {
        get;
        set
        {
            if (field == value)
                return;

            field = value;
            this.RaisePropertyChanged();

            if (value)
                _ = ShowProgressAsync();
            else
            {
                _progressToken++;
                IsProgressVisible = false;
            }
        }
    }

    [Reactive] public partial bool IsProgressVisible { get; set; } = false;

    [Reactive] public partial bool IsImporting { get; set; } = false;
    [Reactive] public partial double ImportProgress { get; set; } = 0;

    private async Task ShowProgressAsync()
    {
        var token = ++_progressToken;
        await Task.Delay(ProgressDelayMs);

        if (token == _progressToken && IsLoading)
            IsProgressVisible = true;
    }

    public async Task<PixelModel?> RunLoadAsync(Task<PixelModel?> load)
    {
        IsLoading = true;

        try
        {
            var minVisible = Task.Delay(300);
            var model = await load;
            await minVisible;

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

        try
        {
            var minVisible = Task.Delay(300);
            await load;
            await minVisible;
        }
        finally { IsLoading = false; }
    }

    public void BeginImport(int fileCount)
    {
        ImportProgress = 0;
        IsImporting = fileCount > 2;

        if (IsImporting)
            _ = CrawlImportProgressAsync();
    }

    public void EndImport()
    {
        ImportProgress = 100;
        IsImporting = false;
    }

    private async Task CrawlImportProgressAsync()
    {
        while (IsImporting && ImportProgress < 90)
        {
            await Task.Delay(100);

            if (!IsImporting)
                return;

            ImportProgress = Math.Min(90, ImportProgress + 2);
        }
    }
}
