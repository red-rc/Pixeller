using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Pixeller.ViewModels;

namespace Pixeller.Windows;

public partial class MessageDialogWindow : Window
{
    public MessageDialogWindow() => InitializeComponent();

    public MessageDialogWindow(string message, string name) : this()
        => DataContext = new MessageDialogVM(this, message, name);

    private async void CopyClick(object? sender, RoutedEventArgs e)
    {
        if (GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(MsgText.Text);
    }
}
