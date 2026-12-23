using CleanerChan.Core.Browsers;
using CleanerChan.Core.Windows;

namespace CleanerChan.Core.Cleaning;

/// <summary>A fixed kind of folders whose content may be cleaned (rule A1).</summary>
/// <param name="GetFolders">Returns the folders that exist at the moment. Some may be missing.</param>
/// <param name="MinimumAge">Younger items stay. Zero turns the check off.</param>
/// <param name="Browser">Set if the folders belong to a browser, which then must not run.</param>
internal sealed record FolderTarget(
    string Id, Func<IEnumerable<string>> GetFolders, TimeSpan MinimumAge = default, Browser? Browser = null)
{
    /// <summary>All targets that need no administrator rights.</summary>
    public static IReadOnlyList<FolderTarget> OfUser(UserFolders folders)
    {
        var finder = new BrowserProfileFinder(folders);
        return
        [
            new FolderTarget("user.temp", () => [Path.Join(folders.LocalAppData, "Temp")], TimeSpan.FromHours(24)),
            .. Enum.GetValues<Browser>().Select(browser => new FolderTarget(
                $"browser.{browser.ToString().ToLowerInvariant()}.cache",
                () => finder.Find(browser).SelectMany(profile => profile.CacheFolders),
                Browser: browser)),
        ];
    }
}
