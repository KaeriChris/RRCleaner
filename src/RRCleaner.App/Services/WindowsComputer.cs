using RRCleaner.Core.Analysis;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Cookies;
using RRCleaner.Core.Exclusions;
using RRCleaner.Core.Helper;
using RRCleaner.Core.Windows;

namespace RRCleaner.App.Services;

internal sealed class WindowsComputer : IComputer
{
    private readonly BrowserProfileFinder _finder;
    private readonly CookieReader _cookies;
    private readonly ExclusionStore _exclusions;

    public WindowsComputer()
    {
        var folders = UserFolders.OfCurrentUser();
        _finder = new BrowserProfileFinder(folders);
        _cookies = new CookieReader(folders);
        _exclusions = new ExclusionStore(folders);
    }

    public IReadOnlyList<BrowserProfile> FindProfiles(Browser browser) => _finder.Find(browser);

    public bool IsRunning(Browser browser) => BrowserProcesses.IsRunning(browser);

    public IReadOnlyList<ProfileCookies> ReadCookies(Browser browser) => _cookies.Read(browser);

    public IReadOnlyList<IAnalyzer> GetAnalyzers() => Analyzers.ForCurrentUser();

    public IReadOnlyList<ICleaner> GetCleaners() => Cleaners.ForCurrentUser();

    public Task<ISystemHelper?> StartHelperAsync(CancellationToken cancellationToken) =>
        SystemHelper.StartAsync(cancellationToken);

    public CookieCleaningResult DeleteCookies(
        ProfileCookies preview, IReadOnlyCollection<string> sites, IReadOnlyCollection<Exclusion> exclusions) =>
        CookieCleaner.ForCurrentUser().Clean(preview, sites, exclusions);

    public IReadOnlyList<Exclusion> LoadExclusions() => _exclusions.Load();

    public void SaveExclusions(IEnumerable<Exclusion> exclusions) => _exclusions.Save(exclusions);
}
