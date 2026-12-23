using System.Diagnostics;

namespace CleanerChan.Core.Browsers;

public static class BrowserProcesses
{
    /// <summary>
    /// True if any process of the browser exists, even in the background or for another user.
    /// Another version of the same browser counts too, because it uses the same program name.
    /// </summary>
    public static bool IsRunning(Browser browser)
    {
        var processes = Process.GetProcessesByName(browser switch
        {
            Browser.Chrome => "chrome",
            Browser.Edge => "msedge",
            Browser.Brave => "brave",
            Browser.Firefox => "firefox",
            Browser.Vivaldi => "vivaldi",
            Browser.Opera or Browser.OperaGx => "opera",
            _ => throw new ArgumentOutOfRangeException(nameof(browser)),
        });
        foreach (var process in processes)
        {
            process.Dispose();
        }

        return processes.Length > 0;
    }
}
