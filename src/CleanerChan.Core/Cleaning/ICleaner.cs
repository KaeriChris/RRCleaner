using CleanerChan.Core.Analysis;
using CleanerChan.Core.Exclusions;

namespace CleanerChan.Core.Cleaning;

/// <summary>Deletes what the analyzer with the same ID has found.</summary>
public interface ICleaner
{
    /// <summary>The <see cref="IAnalyzer.Id"/> of the analyzer.</summary>
    string Id { get; }

    /// <summary>
    /// Deletes the given items if they are unchanged and all deletion rules allow it. Everything else stays.
    /// May take a while and blocks the calling thread.
    /// </summary>
    /// <param name="items">Items of the analysis that the user has confirmed.</param>
    /// <param name="exclusions">Checked again, even if the items were already filtered.</param>
    /// <param name="cancellationToken">
    /// Takes effect before the next item. The result then still tells what was deleted.
    /// </param>
    CleaningResult Clean(
        IEnumerable<FoundItem> items, IReadOnlyCollection<Exclusion> exclusions, CancellationToken cancellationToken);
}

/// <summary>Counts only what was really deleted.</summary>
/// <param name="FreedBytes">Leaves out files that are still available under another name (hard links).</param>
/// <param name="Skipped">What stayed although it was given, and why. Incomplete after a cancellation.</param>
public sealed record CleaningResult(
    int DeletedFiles, int DeletedFolders, long FreedBytes, IReadOnlyList<SkippedItem> Skipped, bool WasCancelled);
