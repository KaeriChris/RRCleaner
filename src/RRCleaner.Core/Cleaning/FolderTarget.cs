using RRCleaner.Core.Analysis;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Updates;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Cleaning;

/// <summary>A fixed kind of folders whose content may be cleaned, and of single files (rule A1).</summary>
/// <param name="GetFolders">Returns the folders that exist at the moment. Some may be missing.</param>
/// <param name="MinimumAge">Younger items stay. Zero turns the check off.</param>
/// <param name="Browser">Set if the folders belong to a browser, which then must not run.</param>
/// <param name="Files">Full paths of single files. Nothing else in their folders is touched. Some may be missing.</param>
/// <param name="FindObstacle">
/// Tells why the whole target has to stay, or null. May take long or fail. Asked before the analysis and before and
/// during the deletion.
/// </param>
/// <param name="Collections">
/// Set if each entry of the folders only goes as a whole (rule C8). Folders with these names always stay. In them, the
/// same applies to each of their entries.
/// </param>
/// <param name="KeepsUsedFolders">
/// True if a folder in the target folders stays as a whole as long as something in it is in use (rule B7).
/// </param>
internal sealed record FolderTarget(
    string Id,
    Func<IEnumerable<string>> GetFolders,
    TimeSpan MinimumAge = default,
    Browser? Browser = null,
    IReadOnlyList<string>? Files = null,
    Func<SkipReason?>? FindObstacle = null,
    IReadOnlyList<string>? Collections = null,
    bool KeepsUsedFolders = false)
{
    private static readonly TimeSpan Day = TimeSpan.FromHours(24);

    /// <summary>All targets that need no administrator rights.</summary>
    public static IReadOnlyList<FolderTarget> OfUser(UserFolders folders)
    {
        var finder = new BrowserProfileFinder(folders);
        var reports = Path.Join(folders.LocalAppData, @"Microsoft\Windows\WER");
        return
        [
            new FolderTarget("user.temp", () => [Path.Join(folders.LocalAppData, "Temp")], Day, KeepsUsedFolders: true),
            new FolderTarget(
                "user.crashreports",
                () =>
                [
                    Path.Join(folders.LocalAppData, "CrashDumps"),
                    Path.Join(reports, "ReportArchive"),
                    Path.Join(reports, "ReportQueue"),
                ],
                Day),
            .. Enum.GetValues<Browser>().Select(browser => new FolderTarget(
                $"browser.{browser.ToString().ToLowerInvariant()}.cache",
                () => finder.Find(browser).SelectMany(profile => profile.CacheFolders),
                Browser: browser)),
        ];
    }

    /// <summary>All targets that need administrator rights. None of them may be in the profile of a user (rule C3).</summary>
    public static IReadOnlyList<FolderTarget> OfSystem(SystemFolders folders)
    {
        var reports = Path.Join(folders.ProgramData, @"Microsoft\Windows\WER");
        return
        [
            new FolderTarget(
                SystemTargets.Temp, () => [Path.Join(folders.Windows, "Temp")], Day, KeepsUsedFolders: true),
            new FolderTarget(
                SystemTargets.CrashReports,
                () =>
                [
                    Path.Join(reports, "ReportArchive"),
                    Path.Join(reports, "ReportQueue"),
                    Path.Join(reports, "Temp"),
                    Path.Join(folders.Windows, "Minidump"),
                ],
                Day,
                Files: [Path.Join(folders.Windows, "MEMORY.DMP")]),
            new FolderTarget(
                SystemTargets.Updates,
                () => [Path.Join(folders.Windows, @"SoftwareDistribution\Download")],
                TimeSpan.FromDays(7),
                FindObstacle: WindowsUpdate.FindObstacle,
                Collections: ["Install", "SharedFileCache"]),
        ];
    }

    /// <summary>True for what only collects entries and always stays (rule C8).</summary>
    /// <param name="folder">The target folder.</param>
    /// <param name="path">Something in it.</param>
    public bool IsCollection(string folder, string path) =>
        Collections?.Contains(path[(folder.Length + 1)..], StringComparer.OrdinalIgnoreCase) == true;

    /// <summary>Returns the entry to which the path belongs, if entries only go as a whole (rule C8), or else null.</summary>
    /// <param name="folder">The target folder.</param>
    /// <param name="path">Something in it.</param>
    public string? FindWhole(string folder, string path)
    {
        if (Collections is null || path.Length <= folder.Length)
        {
            return null;
        }

        var entry = GetEntry(folder);
        return !IsCollection(folder, entry) ? entry : path.Length > entry.Length ? GetEntry(entry) : null;

        string GetEntry(string parent)
        {
            var end = path.IndexOf('\\', parent.Length + 1);
            return end < 0 ? path : path[..end];
        }
    }

    /// <summary>Everything in which items may be deleted.</summary>
    public IEnumerable<TargetPlace> GetPlaces() =>
    [
        .. GetFolders().Select(folder => new TargetPlace(folder)),
        .. (Files ?? []).Select(file => new TargetPlace(Path.GetDirectoryName(file)!, Path.GetFileName(file))),
    ];
}

/// <summary>A target folder, or a folder of which only one file is a target.</summary>
internal sealed record TargetPlace(string Folder, string? OnlyFile = null)
{
    public string Path => OnlyFile is null ? Folder : System.IO.Path.Join(Folder, OnlyFile);

    /// <summary>True for what may be deleted there. The target folder itself always stays (rule A5).</summary>
    public bool Contains(string path) => OnlyFile is null
        ? path.Length > Folder.Length && TargetRules.IsWithin(path, Folder)
        : string.Equals(path, Path, StringComparison.OrdinalIgnoreCase);
}
