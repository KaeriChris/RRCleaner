using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace CleanerChan.Core.Analysis;

/// <summary>Runs analyzers one after another on a background thread and collects their results.</summary>
public sealed class AnalysisRunner
{
    private readonly IReadOnlyList<IAnalyzer> _analyzers;

    public AnalysisRunner(IEnumerable<IAnalyzer> analyzers)
    {
        ArgumentNullException.ThrowIfNull(analyzers);
        _analyzers = [.. analyzers];

        var duplicate = _analyzers
            .GroupBy(analyzer => analyzer.Id, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new ArgumentException($"Duplicate analyzer id '{duplicate.Key}'.", nameof(analyzers));
        }
    }

    /// <summary>
    /// Yields one result per analyzer as soon as it is done, so the UI can show progress.
    /// A failing analyzer is reported in its result and does not stop the others.
    /// </summary>
    /// <exception cref="OperationCanceledException">The caller cancelled the run.</exception>
    public async IAsyncEnumerable<AnalysisResult> RunAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var analyzer in _analyzers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return await RunOneAsync(analyzer, cancellationToken).ConfigureAwait(false);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "One broken analyzer must not stop the others. The error is passed on in the result.")]
    private static async Task<AnalysisResult> RunOneAsync(IAnalyzer analyzer, CancellationToken cancellationToken)
    {
        try
        {
            var entries = await Task.Run(() => analyzer.Analyze(cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            return new AnalysisResult(analyzer.Id, entries);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            return new AnalysisResult(analyzer.Id, [], error);
        }
    }
}
