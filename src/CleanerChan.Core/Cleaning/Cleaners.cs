using CleanerChan.Core.Browsers;
using CleanerChan.Core.Recycling;
using CleanerChan.Core.Windows;

namespace CleanerChan.Core.Cleaning;

/// <summary>All cleaners that work without administrator rights.</summary>
public static class Cleaners
{
    /// <exception cref="InvalidOperationException">
    /// The program has administrator rights. The current user may then be someone else (rule C3).
    /// </exception>
    public static IReadOnlyList<ICleaner> ForCurrentUser()
    {
        if (Environment.IsPrivilegedProcess)
        {
            throw new InvalidOperationException("Files of a user are never deleted with administrator rights.");
        }

        return Create(
            UserFolders.OfCurrentUser(),
            new Lazy<TargetRules>(() => new TargetRules()),
            new RecycleBin(),
            BrowserProcesses.IsRunning);
    }

    internal static IReadOnlyList<ICleaner> Create(
        UserFolders folders,
        Lazy<TargetRules> rules,
        IRecycleBin recycleBin,
        Func<Browser, bool> isRunning,
        TimeProvider? time = null) =>
    [
        .. FolderTarget.OfUser(folders).Select(target => new FolderCleaner(target, rules, isRunning, time)),
        new RecycleBinCleaner(recycleBin, rules),
    ];
}
