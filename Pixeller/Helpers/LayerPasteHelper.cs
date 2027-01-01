using Pixeller.AppServices;
using Pixeller.AppServices.Bitmap;
using Pixeller.AppServices.Canvas;
using Pixeller.Models.Canvas;
using Pixeller.ViewModels;
using System.Linq;
using System.Threading.Tasks;

namespace Pixeller.Helpers;

public static class LayerPasteHelper
{
    public static async Task InsertPastedAsync(PixelModel model, LayerManager layerManager, LayerPanelVM vm, bool insertAtTop = false)
    {
        var canvasW = vm.OriginalWidth;
        var canvasH = vm.OriginalHeight;

        var data = await Task.Run(() =>
        {
            var (targetW, targetH) = BitmapService.FitToCanvas(model.Width, model.Height, canvasW, canvasH);

            var pixels = targetW != model.Width || targetH != model.Height
                ? BitmapService.ResizePixelDataScaled(model.Data, model.Width, model.Height, targetW, targetH)
                : model.Data;

            return BitmapService.CenterOnCanvas(pixels, targetW, targetH, canvasW, canvasH);
        });

        model.Data = data;

        var newLayer = await Task.Run(() => new LayerModel(
            canvasW,
            canvasH,
            data,
            model.Name ?? LayerNameHelper.GetNewLayerName(layerManager)));

        model.Data = [];
        var index = 0;
        if (!insertAtTop)
        {
            var activeLayerItem = vm.LayerItems.FirstOrDefault(x => x.Layer == layerManager.ActiveLayer);
            index = activeLayerItem is not null ? vm.LayerItems.IndexOf(activeLayerItem) : 0;
        }

        await MipPrewarmHelper.PrewarmAsync(newLayer.Pixels);

        layerManager.Layers.Insert(index, newLayer);
        vm.SelectLayerItem(vm.LayerItems.FirstOrDefault(x => x.Layer == newLayer));

        if (Services.Navigation.GetViewModel() is EditorVM editorvm)
            editorvm.NotifyLayersPasted([newLayer]);
    }
}
