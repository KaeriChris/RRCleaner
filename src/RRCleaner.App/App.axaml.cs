using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using RRCleaner.App.Services;
using RRCleaner.App.ViewModels;
using RRCleaner.App.Views;

namespace RRCleaner.App;

internal sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Rule C3: with administrator rights the interface offers nothing at all.
            desktop.MainWindow = new MainWindow
            {
                DataContext = Environment.IsPrivilegedProcess
                    ? new ElevatedViewModel()
                    : new MainViewModel(new WindowsComputer()),
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
