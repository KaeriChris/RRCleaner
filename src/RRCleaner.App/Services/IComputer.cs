using RRCleaner.Core.Analysis;
using RRCleaner.Core.Backups;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Cookies;
using RRCleaner.Core.Drivers;
using RRCleaner.Core.Exclusions;
using RRCleaner.Core.Helper;

namespace RRCleaner.App.Services;

/// <summary>Everything the interface needs from the computer. Tests replace it.</summary>
internal interface IComputer
{
    IReadOnlyList<BrowserProfile> FindProfiles(Browser browser);

    bool IsRunning(Browser browser);

    /// <summary>Blocks the calling thread.</summary>
    IReadOnlyList<ProfileCookies> ReadCookies(Browser browser);

    IReadOnlyList<IAnalyzer> GetAnalyzers();

    IReadOnlyList<ICleaner> GetCleaners();

    /// <summary>See <see cref="SystemHelper.StartAsync"/>.</summary>
    Task<ISystemHelper?> StartHelperAsync(CancellationToken cancellationToken);

    /// <summary>See <see cref="CookieCleaner.Clean"/>. Blocks the calling thread.</summary>
    CookieCleaningResult DeleteCookies(
        ProfileCookies preview, IReadOnlyCollection<string> sites, IReadOnlyCollection<Exclusion> exclusions);

    /// <summary>See <see cref="BrowserBackups.FindRemains"/>.</summary>
    BackupRemains FindBackupRemains(Browser browser);

    /// <summary>See <see cref="BrowserBackups.Create"/>. Blocks the calling thread.</summary>
    BackupResult CreateBackup(
        Browser browser, string folder, IProgress<double> progress, CancellationToken cancellationToken);

    /// <summary>See <see cref="BrowserBackups.ReadInfo"/>. Blocks the calling thread.</summary>
    BackupInfo? ReadBackup(string path, out BackupProblem? problem);

    /// <summary>See <see cref="BrowserBackups.Restore"/>. Blocks the calling thread.</summary>
    BackupProblem? RestoreBackup(
        string path, BackupInfo expected, IProgress<double> progress, CancellationToken cancellationToken);

    /// <summary>See <see cref="BrowserBackups.Undo"/>. Blocks the calling thread.</summary>
    BackupProblem? UndoRestore(Browser browser);

    /// <summary>See <see cref="BrowserBackups.RemoveRemains"/>. Blocks the calling thread.</summary>
    BackupProblem? RemoveBackupRemains(Browser browser, IReadOnlyCollection<Exclusion> exclusions);

    /// <summary>See <see cref="DriverReport.Create"/>. Blocks the calling thread.</summary>
    DriverReport CheckDrivers();

    /// <exception cref="IOException">The exclusions exist but cannot be read.</exception>
    IReadOnlyList<Exclusion> LoadExclusions();

    /// <exception cref="IOException">The exclusions cannot be saved.</exception>
    void SaveExclusions(IEnumerable<Exclusion> exclusions);
}
