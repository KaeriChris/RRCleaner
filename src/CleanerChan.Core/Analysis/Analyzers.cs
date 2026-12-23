using CleanerChan.Core.Cleaning;
using CleanerChan.Core.Recycling;
using CleanerChan.Core.Windows;

namespace CleanerChan.Core.Analysis;

/// <summary>All analyzers that work without administrator rights.</summary>
public static class Analyzers
{
    public static IReadOnlyList<IAnalyzer> ForCurrentUser() =>
        Create(UserFolders.OfCurrentUser(), new Lazy<TargetRules>(() => new TargetRules()), new RecycleBin());

    internal static IReadOnlyList<IAnalyzer> Create(
        UserFolders folders, Lazy<TargetRules> rules, IRecycleBin recycleBin, TimeProvider? time = null) =>
    [
        .. FolderTarget.OfUser(folders).Select(target => new FolderAnalyzer(target, rules, time)),
        new RecycleBinAnalyzer(recycleBin, rules),
    ];
}
