using Avalonia.Controls;
using CleanerChan.App.ViewModels;

namespace CleanerChan.App.Views;

internal sealed partial class MainWindow : Window
{
    private const double TitleBarHeight = 40;

    public MainWindow()
    {
        InitializeComponent();

        // On small or strongly scaled screens the bar at the bottom would end up behind the taskbar.
        if (Screens.Primary is { } screen)
        {
            Width = Math.Min(Width, screen.WorkingArea.Width / screen.Scaling);
            Height = Math.Min(Height, (screen.WorkingArea.Height / screen.Scaling) - TitleBarHeight);
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (DataContext is MainViewModel main && !main.TryClose(Close))
        {
            e.Cancel = true;
        }

        base.OnClosing(e);
    }
}
