using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;

namespace RRCleaner.Core.Recycling;

/// <summary>
/// Lists what Windows will delete when it empties the recycle bin (rule B12). Only local NTFS drives count (rule A4).
/// </summary>
internal sealed class RecycleBinAnalyzer(IRecycleBin recycleBin, Lazy<TargetRules> rules) : IAnalyzer
{
    public const string AnalyzerId = "user.recyclebin";

    public string Id => AnalyzerId;

    public IReadOnlyList<AnalysisEntry> Analyze(CancellationToken cancellationToken)
    {
        var entries = new List<AnalysisEntry>();
        foreach (var drive in recycleBin.List().GroupBy(item => item.Drive, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!rules.Value.IsSupportedDrive(drive.Key))
            {
                entries.Add(new SkippedItem(drive.Key, SkipReason.UnsupportedDrive));
            }
            else if (recycleBin.Count(drive.Key) != drive.Count())
            {
                // The preview could not name everything that Windows would delete.
                entries.Add(new SkippedItem(drive.Key, SkipReason.Unreadable));
            }
            else if (RecycleBinCleaner.FindRestartObstacle(rules.Value, drive) is { } obstacle)
            {
                entries.Add(new SkippedItem(drive.Key, obstacle));
            }
            else
            {
                entries.AddRange(drive);
            }
        }

        return entries;
    }
}
