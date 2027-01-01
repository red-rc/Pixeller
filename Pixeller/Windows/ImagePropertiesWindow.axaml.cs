using Avalonia.Controls;
using Pixeller.Models.Canvas;
using Pixeller.ViewModels;

namespace Pixeller.Windows;

public partial class ImagePropertiesWindow : Window
{
    public ImagePropertiesWindow()
    {
        InitializeComponent();
        Closing += OnWindowClosing;
    }

    public ImagePropertiesWindow(PixelModel model, EditorVM editorVM) : this()
        => DataContext = new ImagePropertiesVM(this, model, editorVM);

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (DataContext is ImagePropertiesVM { IsBusy: true })
            e.Cancel = true;
    }
}
