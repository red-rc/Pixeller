using Pixeller.Models.Canvas;
using Pixeller.ViewModels;

namespace Pixeller.AppServices.ImageProcessing;

public static class ImagePropertiesMapper
{
    public static void LoadFrom(this ImagePropertiesUCVM vm, PixelModel model)
    {
        vm.Width = model.Width;
        vm.Height = model.Height;
        vm.ColorModeName = model.ColorMode.ToString();
        vm.BitDepthName = model.BitDepth.ToString();
        vm.ColorSpaceName = model.SrcColorSpace.Id;
        vm.AlphaFormatName = model.AlphaFormat.ToString();
        vm.DpiX = model.DpiX;
        vm.DpiY = model.DpiY;
    }

    public static void SaveTo(this ImagePropertiesUCVM vm, EditorVM editorVM, PixelModel model)
    {
        editorVM.Model.ColorMode = vm.ColorMode;
        editorVM.Model.BitDepth = vm.BitDepth;
        if (editorVM.Model.ColorMode == ColorMode.Indexed) editorVM.Model.Palette = model.Palette;
        editorVM.Model.ColorSpace = vm.ColorSpace;
        editorVM.Model.SrcColorSpace = vm.ColorSpace;
        editorVM.Model.AlphaFormat = vm.AlphaFormat;
        editorVM.Model.DpiX = vm.DpiX;
        editorVM.Model.DpiY = vm.DpiY;
        editorVM.Model.Resize(vm.Width, vm.Height);
    }
}
