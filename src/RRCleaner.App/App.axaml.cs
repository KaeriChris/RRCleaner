using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using RRCleaner.App.Services;
using RRCleaner.App.ViewModels;
using RRCleaner.App.Views;
using RRCleaner.Core.Windows;

namespace RRCleaner.App;

internal sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow { DataContext = CreateContent(desktop) };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static ViewModel CreateContent(IClassicDesktopStyleApplicationLifetime desktop)
    {
        // Rule C3: with administrator rights the interface offers nothing at all.
        if (Environment.IsPrivilegedProcess)
        {
            return new ElevatedViewModel();
        }

        if (SingleInstance.TryStart() is not { } instance)
        {
            return new AlreadyRunningViewModel();
        }

        desktop.Exit += (_, _) => instance.Dispose();
        return new MainViewModel(new WindowsComputer());
    }
}
