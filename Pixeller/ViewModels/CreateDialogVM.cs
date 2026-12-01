using Avalonia.Controls;
using Avalonia.Media;
using Pixeller.Models;
using Pixeller.Models.Canvas;
using System;
using System.Runtime.InteropServices;

namespace Pixeller.ViewModels;

public class CreateDialogVM : ReactiveObject
{
    public Color BackgroundColor
    {
        get;
        set 
        {
            this.RaiseAndSetIfChanged(ref field, value);
            PushRenderData();
        }
    } = Colors.White;

    public PreviewData RenderData
    {
        get;
        private set => this.RaiseAndSetIfChanged(ref field, value);
    } = new(0, 0, null, null);

    private void PushRenderData()
    {
        RenderData.Width = ImageProperties.Width;
        RenderData.Height = ImageProperties.Height;
        RenderData.Color = BackgroundColor;
    }

    public ImagePropertiesUCVM ImageProperties { get; }

    public ReactiveCommand<RxVoid, RxVoid> CreateCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> CancelCommand { get; }

    public CreateDialogVM(Window dialog)
    {
        ImageProperties = new ImagePropertiesUCVM(new PixelModel
        {
            Width = 32,
            Height = 32,
            ColorMode = ColorMode.RGBA,
            BitDepth = BitDepth.Bit8,
            ColorSpace = ColorSpace.SRgb,
            SrcColorSpace = ColorSpace.SRgb,
            AlphaFormat = AlphaFormat.Straight,
            DpiX = 96,
            DpiY = 96
        });

        CreateCommand = ReactiveCommand.Create(() =>
        {
            var data = new byte[ImageProperties.Width * ImageProperties.Height * 4];
            if (BackgroundColor != Colors.Transparent)
            {
                var packed = (uint)(
                    BackgroundColor.B | 
                    BackgroundColor.G << 8 | 
                    BackgroundColor.R << 16 | 
                    BackgroundColor.A << 24);

                MemoryMarshal.Cast<byte, uint>(data.AsSpan()).Fill(packed);
            }

            dialog.Close(new PixelModel
            {
                Width = ImageProperties.Width,
                Height = ImageProperties.Height,
                ColorMode = ImageProperties.ColorMode,
                BitDepth = ImageProperties.BitDepth,
                ColorSpace = ImageProperties.ColorSpace,
                AlphaFormat = ImageProperties.AlphaFormat,
                DpiX = ImageProperties.DpiX,
                DpiY = ImageProperties.DpiY,
                Data = data
            });
        });

        CancelCommand = ReactiveCommand.Create(dialog.Close);

        ImageProperties.WhenAnyValue(x => x.Width, x => x.Height).Subscribe(_ => PushRenderData());
    }
}