using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Exclusions;

namespace RRCleaner.Core.Recycling;

/// <summary>
/// Lets Windows empty the recycle bin (rule B12), one drive at a time and only as a whole. If anything on a drive differs
/// from the preview, is excluded or is open in a program, everything on that drive stays.
/// </summary>
internal sealed class RecycleBinCleaner(IRecycleBin recycleBin, Lazy<TargetRules> rules) : ICleaner
{
    public string Id => RecycleBinAnalyzer.AnalyzerId;

    public CleaningResult Clean(
        IEnumerable<FoundItem> items, IReadOnlyCollection<Exclusion> exclusions, CancellationToken cancellationToken)
    {
        var skipped = new List<SkippedItem>();
        var deleted = new List<RecycledItem>();
        var wasCancelled = false;
        foreach (var drive in items.OfType<RecycledItem>().GroupBy(item => item.Drive, StringComparer.OrdinalIgnoreCase))
        {
            wasCancelled = cancellationToken.IsCancellationRequested;
            if (wasCancelled)
            {
                break;
            }

            var confirmed = drive.ToHashSet();
            try
            {
                if (FindObstacle(drive.Key, confirmed, exclusions, cancellationToken) is { } obstacle)
                {
                    skipped.Add(new SkippedItem(drive.Key, obstacle));
                    continue;
                }
            }
            catch (IOException)
            {
                skipped.Add(new SkippedItem(drive.Key, SkipReason.Refused));
                continue;
            }
            catch (OperationCanceledException)
            {
                wasCancelled = true;
                break;
            }

            try
            {
                recycleBin.Empty(drive.Key);
            }
            catch (IOException)
            {
                // Some items may be gone anyway. The check below finds out.
            }

            try
            {
                var listed = List(drive.Key);
                foreach (var item in confirmed)
                {
                    // Windows can drop a file from the list although it could not delete it.
                    if (listed.Contains(item) || recycleBin.IsOnDisk(item))
                    {
                        skipped.Add(new SkippedItem(item.Location, SkipReason.Refused));
                    }
                    else
                    {
                        deleted.Add(item);
                    }
                }
            }
            catch (IOException)
            {
                skipped.Add(new SkippedItem(drive.Key, SkipReason.Unknown));
            }
        }

        return new CleaningResult(deleted.Count, 0, deleted.Sum(item => item.SizeInBytes), skipped, wasCancelled);
    }

    /// <summary>Follows rule B14. Windows can only empty the drive as a whole, so one item keeps everything.</summary>
    public static SkipReason? FindRestartObstacle(TargetRules rules, IEnumerable<RecycledItem> items) =>
        rules.ReadRestartList() is not { } restartList ? SkipReason.UnknownRestart
        : items.Any(item => restartList.Covers(item.StoredAt) || restartList.NeedsFolder(item.StoredAt))
            ? SkipReason.NeededForRestart
        : null;

    private SkipReason? FindObstacle(
        string drive,
        HashSet<RecycledItem> confirmed,
        IReadOnlyCollection<Exclusion> exclusions,
        CancellationToken cancellationToken)
    {
        if (!rules.Value.IsSupportedDrive(drive))
        {
            return SkipReason.UnsupportedDrive;
        }

        if (confirmed.Any(item => exclusions.Any(item.IsCoveredBy)))
        {
            return SkipReason.Excluded;
        }

        if (FindRestartObstacle(rules.Value, confirmed) is { } needed)
        {
            return needed;
        }

        foreach (var item in confirmed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (recycleBin.FindObstacle(item, cancellationToken) is { } obstacle)
            {
                return obstacle;
            }
        }

        // Last, so that as little time as possible passes until the deletion.
        return confirmed.SetEquals(List(drive)) && recycleBin.Count(drive) == confirmed.Count
            ? null
            : SkipReason.Changed;
    }

    private HashSet<RecycledItem> List(string drive) =>
        [.. recycleBin.List().Where(item => string.Equals(item.Drive, drive, StringComparison.OrdinalIgnoreCase))];
}
