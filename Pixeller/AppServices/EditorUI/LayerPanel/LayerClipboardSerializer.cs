using Avalonia.Input;
using Pixeller.Models.Canvas;
using System;
using System.Collections.Generic;
using System.IO;

namespace Pixeller.AppServices.EditorUI.LayerPanel;

public static class LayerClipboardSerializer
{
    public static readonly DataFormat<byte[]> FormatId = DataFormat.CreateBytesApplicationFormat("x-pixeller-layers");
    public static readonly DataFormat<byte[]> TokenFormat = DataFormat.CreateBytesApplicationFormat("x-pixeller-layers-token");

    public static List<LayerModel>? Deserialize(byte[] data)
    {
        try
        {
            using var ms = new MemoryStream(data);
            using var r = new BinaryReader(ms);

            var count = r.ReadInt32();
            var result = new List<LayerModel>(count);

            for (var i = 0; i < count; i++)
            {
                var width = r.ReadInt32();
                var height = r.ReadInt32();
                var name = r.ReadString();
                var opacity = r.ReadSingle();
                var isVisible = r.ReadBoolean();
                var isLocked = r.ReadBoolean();
                var dataLen = r.ReadInt32();
                var layer = dataLen == 0
                    ? new LayerModel(width, height, name)
                    : new LayerModel(width, height, ReadPixels(r, dataLen), name);

                layer.Opacity = opacity;
                layer.IsVisible = isVisible;
                layer.IsLocked = isLocked;
                result.Add(layer);
            }

            return result;
        }
        catch { return null; }
    }

    private static byte[] ReadPixels(BinaryReader reader, int length)
    {
        var pixels = new byte[length];
        reader.Read(pixels.AsSpan());
        return pixels;
    }
}
