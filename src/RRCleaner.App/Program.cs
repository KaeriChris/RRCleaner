using Avalonia;
using Avalonia.Win32;

namespace RRCleaner.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args) => AppBuilder.Configure<App>()
        .UseWin32()
        .UseSkia()
        .UseHarfBuzz()
        .StartWithClassicDesktopLifetime(args);
}
