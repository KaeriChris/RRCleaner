using RRCleaner.Core.Analysis;
using RRCleaner.Core.Backups;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Cookies;
using RRCleaner.Core.Drivers;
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

    public BackupRemains FindBackupRemains(Browser browser) => BrowserBackups.ForCurrentUser().FindRemains(browser);

    public BackupResult CreateBackup(
        Browser browser, string folder, IProgress<double> progress, CancellationToken cancellationToken) =>
        BrowserBackups.ForCurrentUser().Create(browser, folder, progress, cancellationToken);

    public BackupInfo? ReadBackup(string path, out BackupProblem? problem) => BrowserBackups.ReadInfo(path, out problem);

    public BackupProblem? RestoreBackup(
        string path, BackupInfo expected, IProgress<double> progress, CancellationToken cancellationToken) =>
        BrowserBackups.ForCurrentUser().Restore(path, expected, progress, cancellationToken);

    public BackupProblem? UndoRestore(Browser browser) => BrowserBackups.ForCurrentUser().Undo(browser);

    public BackupProblem? RemoveBackupRemains(Browser browser, IReadOnlyCollection<Exclusion> exclusions) =>
        BrowserBackups.ForCurrentUser().RemoveRemains(browser, exclusions);

    public DriverReport CheckDrivers() => DriverReport.Create();

    public IReadOnlyList<Exclusion> LoadExclusions() => _exclusions.Load();

    public void SaveExclusions(IEnumerable<Exclusion> exclusions) => _exclusions.Save(exclusions);
}
