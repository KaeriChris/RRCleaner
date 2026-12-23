using RRCleaner.Core.Browsers;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Cleaning;

/// <summary>A fixed kind of folders whose content may be cleaned, and of single files (rule A1).</summary>
/// <param name="GetFolders">Returns the folders that exist at the moment. Some may be missing.</param>
/// <param name="MinimumAge">Younger items stay. Zero turns the check off.</param>
/// <param name="Browser">Set if the folders belong to a browser, which then must not run.</param>
/// <param name="Files">Full paths of single files. Nothing else in their folders is touched. Some may be missing.</param>
internal sealed record FolderTarget(
    string Id,
    Func<IEnumerable<string>> GetFolders,
    TimeSpan MinimumAge = default,
    Browser? Browser = null,
    IReadOnlyList<string>? Files = null)
{
    private static readonly TimeSpan Day = TimeSpan.FromHours(24);

    /// <summary>All targets that need no administrator rights.</summary>
    public static IReadOnlyList<FolderTarget> OfUser(UserFolders folders)
    {
        var finder = new BrowserProfileFinder(folders);
        var reports = Path.Join(folders.LocalAppData, @"Microsoft\Windows\WER");
        return
        [
            new FolderTarget("user.temp", () => [Path.Join(folders.LocalAppData, "Temp")], Day),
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
            new FolderTarget(SystemTargets.Temp, () => [Path.Join(folders.Windows, "Temp")], Day),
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
        ];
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
