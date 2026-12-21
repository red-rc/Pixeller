using Avalonia.Controls;
using Pixeller.Models.Canvas;
using Pixeller.ViewModels;

namespace Pixeller.Windows;

public partial class IndexedDialogWindow : Window
{
    public IndexedDialogWindow() => InitializeComponent();
    public IndexedDialogWindow(PixelModel model) : this() => DataContext = new IndexedPropertiesVM(this, model);
}