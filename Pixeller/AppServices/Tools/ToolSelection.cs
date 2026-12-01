using Pixeller.Models.Tools;

namespace Pixeller.AppServices.Tools;

public class ToolSelection : ReactiveObject
{
    public ToolType SelectedTool
    {
        get;
        set
        {
            this.RaiseAndSetIfChanged(ref field, value);
            this.RaisePropertyChanged(nameof(IsPenEnabled));
            this.RaisePropertyChanged(nameof(IsColorPickerEnabled));
            this.RaisePropertyChanged(nameof(IsPaintBucketEnabled));
            this.RaisePropertyChanged(nameof(IsEraserEnabled));
            this.RaisePropertyChanged(nameof(IsHandEnabled));
        }
    }

    public bool IsPenEnabled
    {
        get => SelectedTool == ToolType.Pen;
        set
        {
            if (value)
                SelectedTool = ToolType.Pen;
            else if (SelectedTool == ToolType.Pen)
                SelectedTool = ToolType.None;
        }
    }

    public bool IsColorPickerEnabled
    {
        get => SelectedTool == ToolType.ColorPicker;
        set
        {
            if (value)
                SelectedTool = ToolType.ColorPicker;
            else if (SelectedTool == ToolType.ColorPicker)
                SelectedTool = ToolType.None;
        }
    }

    public bool IsPaintBucketEnabled
    {
        get => SelectedTool == ToolType.PaintBucket;
        set
        {
            if (value)
                SelectedTool = ToolType.PaintBucket;
            else if (SelectedTool == ToolType.PaintBucket)
                SelectedTool = ToolType.None;
        }
    }

    public bool IsEraserEnabled
    {
        get => SelectedTool == ToolType.Eraser;
        set
        {
            if (value)
                SelectedTool = ToolType.Eraser;
            else if (SelectedTool == ToolType.Eraser)
                SelectedTool = ToolType.None;
        }
    }

    public bool IsHandEnabled
    {
        get => SelectedTool == ToolType.Hand;
        set
        {
            if (value)
                SelectedTool = ToolType.Hand;
            else if (SelectedTool == ToolType.Hand)
                SelectedTool = ToolType.None;
        }
    }
}
