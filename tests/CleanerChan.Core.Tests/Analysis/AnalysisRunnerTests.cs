using CleanerChan.Core.Analysis;
using Xunit;

namespace CleanerChan.Core.Tests.Analysis;

public class AnalysisRunnerTests
{
    private static CancellationToken TestToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Returns_results_in_order_with_total_size()
    {
        var runner = new AnalysisRunner(
        [
            new FakeAnalyzer("first", [Item(100), Item(50)]),
            new FakeAnalyzer("second", []),
        ]);

        var results = await runner.RunAsync(TestToken).ToListAsync(TestToken);

        Assert.Equal(["first", "second"], results.Select(result => result.AnalyzerId));
        Assert.Equal([150L, 0L], results.Select(result => result.TotalSizeInBytes));
        Assert.All(results, result => Assert.Null(result.Error));
    }

    [Fact]
    public async Task Failing_analyzer_is_reported_and_does_not_stop_the_others()
    {
        var error = new UnauthorizedAccessException();
        var runner = new AnalysisRunner(
        [
            new FakeAnalyzer("broken", [], error),
            new FakeAnalyzer("working", [Item(2)]),
        ]);

        var results = await runner.RunAsync(TestToken).ToListAsync(TestToken);

        Assert.Same(error, results[0].Error);
        Assert.Null(results[1].Error);
        Assert.Single(results[1].Found);
    }

    [Fact]
    public async Task Cancelling_during_an_analyzer_throws_instead_of_reporting_an_error()
    {
        using var cancellation = new CancellationTokenSource();
        var runner = new AnalysisRunner([new FakeAnalyzer("slow", [], onAnalyze: cancellation.Cancel)]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await runner.RunAsync(cancellation.Token).ToListAsync(TestToken));
    }

    [Fact]
    public void Rejects_duplicate_ids()
    {
        Assert.Throws<ArgumentException>(
            () => new AnalysisRunner([new FakeAnalyzer("same", []), new FakeAnalyzer("same", [])]));
    }

    private static FoundItem Item(long size) => new("a", size, IsDirectory: false, default);

    private sealed class FakeAnalyzer(
        string id, AnalysisEntry[] entries, Exception? error = null, Action? onAnalyze = null) : IAnalyzer
    {
        public string Id => id;

        public IReadOnlyList<AnalysisEntry> Analyze(CancellationToken cancellationToken)
        {
            onAnalyze?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            return error is null ? entries : throw error;
        }
    }
}
