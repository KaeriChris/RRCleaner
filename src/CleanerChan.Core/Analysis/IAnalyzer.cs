namespace CleanerChan.Core.Analysis;

/// <summary>
/// Finds items of one kind that could be cleaned, such as temporary files.
/// Each analyzer can be selected on its own. Implementations only read and never change the system.
/// </summary>
public interface IAnalyzer
{
    /// <summary>
    /// Stable, unique identifier, such as "user.temp".
    /// The UI maps it to a translated name, so the core holds no display text.
    /// </summary>
    string Id { get; }

    /// <summary>Returns everything found. May take a while and blocks the calling thread.</summary>
    IReadOnlyList<AnalysisEntry> Analyze(CancellationToken cancellationToken);
}
