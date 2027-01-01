using Avalonia.Controls;
using Pixeller.Models.Canvas;
using Pixeller.ViewModels;

namespace Pixeller.Windows;

public partial class ExportDialogWindow : Window
{
    public ExportDialogWindow()
    {
        InitializeComponent();
        Closing += OnWindowClosing;
    }

    public ExportDialogWindow(PixelModel model, EditorVM editorVM) : this()
        => DataContext = new ImagePropertiesVM(this, model, editorVM, true);

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (DataContext is ImagePropertiesVM { IsBusy: true })
            e.Cancel = true;
    }
}
