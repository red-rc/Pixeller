using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Pixeller.AppServices;

namespace Pixeller.Windows;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Services.WindowState.AttachWindow(this);

        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.F11) return;

        e.Handled = true;
        Services.WindowState.Current = Services.WindowState.Current == WindowState.FullScreen
            ? WindowState.Normal
            : WindowState.FullScreen;
    }
}