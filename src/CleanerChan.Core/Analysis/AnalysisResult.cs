namespace CleanerChan.Core.Analysis;

/// <summary>What one analyzer found.</summary>
/// <param name="AnalyzerId">The <see cref="IAnalyzer.Id"/> of the analyzer.</param>
/// <param name="Entries">Found and skipped items. Empty if <paramref name="Error"/> is set.</param>
/// <param name="Error">The error that stopped the analyzer, or null if it finished.</param>
public sealed record AnalysisResult(
    string AnalyzerId,
    IReadOnlyList<AnalysisEntry> Entries,
    Exception? Error = null)
{
    public IEnumerable<FoundItem> Found => Entries.OfType<FoundItem>();

    public IEnumerable<SkippedItem> Skipped => Entries.OfType<SkippedItem>();

    public long TotalSizeInBytes => Found.Sum(item => item.SizeInBytes);
}
