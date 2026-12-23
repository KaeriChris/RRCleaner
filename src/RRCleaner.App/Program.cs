using Avalonia;
using Avalonia.Win32;
using RRCleaner.Core.Windows;

namespace RRCleaner.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        StandardVariables.Restore();
        AppBuilder.Configure<App>()
            .UseWin32()
            .UseSkia()
            .UseHarfBuzz()
            .StartWithClassicDesktopLifetime(args);
    }
}
