using System.ComponentModel;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Backups;

/// <summary>
/// The folder with all data of a browser and its two neighbours that only this program creates. The folder above stays
/// open, so nobody can replace the way to them (rule B2).
/// </summary>
/// <remarks>All methods throw a <see cref="BackupException"/> or <see cref="Win32Exception"/> on failure.</remarks>
internal sealed class BrowserFolder : IDisposable
{
    /// <summary>The state from before the last restoration.</summary>
    public const string PreviousEnding = ".rrcleaner-vorher";

    /// <summary>Unfinished, or no longer needed. Never the only copy of something.</summary>
    public const string RemnantEnding = ".rrcleaner-rest";

    // Browsers rebuild or load these by themselves. The names only count directly in the folder of the browser and in
    // those of its profiles, because websites and extensions can have folders with the same names.
    private static readonly HashSet<string> ReplaceableFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cache", "Code Cache", "GPUCache", "System Cache", "Media Cache", "ShaderCache", "GrShaderCache",
        "GraphiteDawnCache", "GPUPersistentCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache", "component_crx_cache",
        "extensions_crx_cache",

        // Crash reports and statistics
        "Crashpad", "Crash Reports", "BrowserMetrics",

        // Copies that Chromium makes of a profile before updates, and models with several gigabytes
        "Snapshots", "OptGuideOnDeviceModel", "OptGuideOnDeviceClassifierModel", "optimization_guide_model_store",
    };

    private readonly TargetFolder _parent;

    private BrowserFolder(TargetFolder parent, string name)
    {
        _parent = parent;
        Name = name;
    }

    public string Name { get; }

    public string PreviousName => Name + PreviousEnding;

    public string RemnantName => Name + RemnantEnding;

    public OpenItem Parent => _parent.Folder;

    public string PreviousPath => Path.Join(_parent.Path, PreviousName);

    /// <param name="root">See <see cref="BrowserProfileFinder.GetRoot"/>.</param>
    public static BrowserFolder Open(string root, TargetRules rules)
    {
        var parent = TargetFolder.Open(new TargetPlace(Path.GetDirectoryName(root)!), rules, out var obstacle)
            ?? throw new BackupException(ToProblem(obstacle!.Reason));
        var folder = new BrowserFolder(parent, Path.GetFileName(root));

        // B14: the names are checked as a whole, because they are moved or removed as a whole.
        if (new[] { folder.Name, folder.PreviousName, folder.RemnantName }
            .Any(name => parent.RestartList.NeedsFolder(Path.Join(parent.Path, name))))
        {
            folder.Dispose();
            throw new BackupException(BackupProblem.NeededForRestart);
        }

        return folder;
    }

    /// <summary>True for a folder that a backup leaves out.</summary>
    /// <param name="depth">0 directly in the folder of the browser.</param>
    public static bool IsReplaceable(string name, int depth) => depth <= 1 && ReplaceableFolders.Contains(name);

    public bool Exists(string name) =>
        Parent.List().Exists(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Opens one of the three folders so that it can be renamed.</summary>
    public OpenItem OpenFolder(string name)
    {
        var folder = Parent.OpenFolder(name, forDeletion: true);
        if (!folder.ReadEntry(out _).IsRedirection)
        {
            return folder;
        }

        folder.Dispose();
        throw new BackupException(BackupProblem.Redirected);
    }

    /// <summary>Renames one of the three folders. Waits a little if a virus scanner still has something open.</summary>
    public void Rename(string name, string newName)
    {
        const int AccessDenied = 5; // Also if something in the folder is open.
        const int SharingViolation = 32;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var folder = OpenFolder(name);
                folder.Rename(Parent, newName);
                return;
            }
            catch (Win32Exception error) when (error.NativeErrorCode is AccessDenied or SharingViolation)
            {
                if (attempt == 10)
                {
                    throw new BackupException(BackupProblem.InUse, error);
                }

                Thread.Sleep(300);
            }
        }
    }

    /// <summary>
    /// Deletes one of the two neighbours with everything in it. Links and write-protected files stay (rules B3 and B8).
    /// </summary>
    /// <returns>False if something is left.</returns>
    public bool Remove(string name)
    {
        if (name != PreviousName && name != RemnantName)
        {
            throw new ArgumentException("The folder of the browser itself is never deleted.", nameof(name));
        }

        return !Exists(name) || Remove(Parent, name, isFolder: true);
    }

    public void Dispose() => _parent.Dispose();

    public static BackupProblem ToProblem(SkipReason reason) => reason switch
    {
        SkipReason.Missing => BackupProblem.Missing,
        SkipReason.Redirected => BackupProblem.Redirected,
        SkipReason.Protected or SkipReason.UnsupportedDrive => BackupProblem.UnsupportedPlace,
        SkipReason.NeededForRestart or SkipReason.UnknownRestart => BackupProblem.NeededForRestart,
        SkipReason.InUse => BackupProblem.InUse,
        _ => BackupProblem.Refused,
    };

    private static bool Remove(OpenItem parent, string name, bool isFolder)
    {
        try
        {
            using var item = isFolder ? parent.OpenFolder(name, forDeletion: true) : parent.OpenFile(name);
            var entry = item.ReadEntry(out _);
            if (entry.IsRedirection || (entry.IsReadOnly && !isFolder))
            {
                return false;
            }

            if (isFolder)
            {
                var isEmpty = true;
                foreach (var child in item.List())
                {
                    isEmpty &= Remove(item, child.Name, child.IsDirectory);
                }

                if (!isEmpty)
                {
                    return false;
                }
            }

            item.SetDeleted(true);
            return true;
        }
        catch (Exception error) when (error is Win32Exception or IOException or ArgumentException)
        {
            return false;
        }
    }
}
