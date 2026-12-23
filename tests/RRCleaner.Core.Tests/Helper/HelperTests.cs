using System.IO.Pipes;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Exclusions;
using RRCleaner.Core.Helper;
using Xunit;

namespace RRCleaner.Core.Tests.Helper;

/// <summary>Both sides of the helper in one process, connected by a real pipe, but with pretended targets.</summary>
public sealed class HelperTests : IAsyncLifetime
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly FakeTarget _temp = new(SystemTargets.Temp);
    private readonly FakeTarget _reports = new(SystemTargets.CrashReports);
    private readonly CancellationTokenSource _parentEnded = new();
    private NamedPipeServerStream _ui = null!;
    private NamedPipeClientStream _pipe = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var name = $"RRCleaner.Tests.{Guid.NewGuid():N}";
        _ui = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        _pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await Task.WhenAll(_ui.WaitForConnectionAsync(Token), _pipe.ConnectAsync(Token));
    }

    public async ValueTask DisposeAsync()
    {
        await _ui.DisposeAsync();
        await _pipe.DisposeAsync();
        _parentEnded.Dispose();
    }

    // C2
    [Fact]
    public async Task Deletes_what_the_helper_has_found_itself_and_then_ends()
    {
        var server = Serve();
        using var helper = new SystemHelper(_ui, server);

        var temp = Analyze(helper, 0);
        var reports = Analyze(helper, 1);
        Assert.Equal(_temp.Entries, temp);
        Assert.Equal(_reports.Entries, reports);

        // The interface cannot smuggle in another item.
        var result = Clean(helper, 0, [Item(@"C:\Windows\System32\a.dll"), .. temp.OfType<FoundItem>().Skip(1)]);
        Assert.Equal(_temp.Entries.OfType<FoundItem>(), _temp.Cleaned);
        Assert.Equal((1, 1, 5L, false), (result.DeletedFiles, result.DeletedFolders, result.FreedBytes, result.WasCancelled));
        Assert.Equal([new SkippedItem(@"C:\Windows\Temp\open", SkipReason.InUse)], result.Skipped);
        Assert.False(server.IsCompleted);

        Clean(helper, 1, reports.OfType<FoundItem>());
        Assert.NotNull(_reports.Cleaned);
        await server.WaitAsync(Patience, Token);
    }

    // T15
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("delete")]
    [InlineData("delete ")]
    [InlineData(@"delete C:\Windows\Temp")]
    [InlineData("delete user.temp")]
    [InlineData("delete windows.temp /all")]
    [InlineData("delete windows.temp ")]
    [InlineData("delete windows.temp\r")]
    [InlineData("delete windows.temp\0")]
    [InlineData("delete  windows.temp")]
    [InlineData("DELETE windows.temp")]
    [InlineData("delete Windows.Temp")]
    [InlineData("analyze *")]
    [InlineData("cancel now")]
    [InlineData("cancel")]
    [InlineData("delete windows.temp delete windows.temp delete windows.temp delete windows.temp")]
    public async Task Ends_at_everything_unknown(string line)
    {
        var server = Serve();
        using var helper = new SystemHelper(_ui, server);
        Analyze(helper, 0);

        await SendAsync(HelperProtocol.ToLine(line));

        await server.WaitAsync(Patience, Token);
        Assert.Null(_temp.Cleaned);
    }

    [Fact]
    public async Task Ends_at_an_endless_line()
    {
        var server = Serve();

        await SendAsync(new byte[1000]);

        await server.WaitAsync(Patience, Token);
    }

    // C2
    [Fact]
    public void Deletes_nothing_without_an_analysis()
    {
        using var helper = new SystemHelper(_ui, Serve());

        Assert.Throws<IOException>(() => Clean(helper, 0, []));

        Assert.Null(_temp.Cleaned);
    }

    // C1: the helper takes no exclusions, because they would be paths.
    [Fact]
    public void Keeps_the_whole_target_if_an_exclusion_covers_any_of_it()
    {
        using var helper = new SystemHelper(_ui, Serve());
        var found = Analyze(helper, 0).OfType<FoundItem>().ToList();

        var result = helper.Cleaners[0].Clean(found, [Exclusion.ForFile(found[0].Location)], Token);

        Assert.Equal(0, result.DeletedFiles);
        Assert.Equal(found.Select(item => new SkippedItem(item.Location, SkipReason.Excluded)), result.Skipped);
        Assert.Throws<ArgumentException>(() => Clean(helper, 0, found.Skip(1)));
        Assert.Null(_temp.Cleaned);
    }

    // T36
    [Fact]
    public async Task Ends_after_too_much_time_without_a_command()
    {
        var server = Serve(TimeSpan.FromMilliseconds(300));
        using var helper = new SystemHelper(_ui, server);
        _temp.OnWork = _ => Thread.Sleep(600);

        // Time in which the helper works does not count.
        var found = Analyze(helper, 0).OfType<FoundItem>();
        await server.WaitAsync(Patience, Token);

        Assert.Throws<IOException>(() => Clean(helper, 0, found));
        Assert.Null(_temp.Cleaned);
    }

    // T36
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stops_deleting_if_the_interface_ends(bool isConnectionLost)
    {
        var server = Serve();
        using var helper = new SystemHelper(_ui, server);
        var found = Analyze(helper, 0).OfType<FoundItem>();
        using var started = new SemaphoreSlim(0);
        var wasCancelled = false;
        _temp.OnWork = cancellationToken =>
        {
            started.Release();
            wasCancelled = cancellationToken.WaitHandle.WaitOne(Patience);
        };
        var cleaning = Task.Run(() => Clean(helper, 0, found), Token);
        await started.WaitAsync(Token);

        if (isConnectionLost)
        {
            helper.Dispose();
        }
        else
        {
            await _parentEnded.CancelAsync();
        }

        await server.WaitAsync(Patience, Token);
        Assert.True(wasCancelled);
        await Assert.ThrowsAnyAsync<IOException>(() => cleaning);
    }

    // C7: like a file that another program holds, so that opening it never returns.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Ends_even_if_the_work_does_not_stop(bool isCancelled)
    {
        var server = Serve(stopLimit: TimeSpan.FromMilliseconds(300));
        using var helper = new SystemHelper(_ui, server);
        var found = Analyze(helper, 0).OfType<FoundItem>();
        using var started = new SemaphoreSlim(0);
        using var cancellation = new CancellationTokenSource();
        var release = new TaskCompletionSource();
        _temp.OnWork = _ =>
        {
            started.Release();
            release.Task.Wait(CancellationToken.None);
        };
        var cleaning = Task.Run(() => helper.Cleaners[0].Clean(found, [], cancellation.Token), Token);
        await started.WaitAsync(Token);

        // Without an end in sight, the helper waits.
        await Task.Delay(600, Token);
        Assert.False(server.IsCompleted);
        await (isCancelled ? cancellation : _parentEnded).CancelAsync();

        await server.WaitAsync(Patience, Token);
        await Assert.ThrowsAnyAsync<IOException>(() => cleaning);
        release.SetResult();
    }

    [Fact]
    public async Task Cancelling_a_deletion_tells_what_is_gone_and_ends_the_helper()
    {
        var server = Serve();
        using var helper = new SystemHelper(_ui, server);
        var found = Analyze(helper, 0).OfType<FoundItem>();
        Analyze(helper, 1);
        using var cancellation = new CancellationTokenSource();
        _temp.OnWork = cancellationToken =>
        {
            cancellation.Cancel();
            cancellationToken.WaitHandle.WaitOne(Patience);
        };

        var result = helper.Cleaners[0].Clean(found, [], cancellation.Token);

        Assert.True(result.WasCancelled);
        Assert.Equal(1, result.DeletedFiles);
        await server.WaitAsync(Patience, Token);
    }

    [Fact]
    public async Task Cancelling_an_analysis_ends_the_helper()
    {
        var server = Serve();
        using var helper = new SystemHelper(_ui, server);
        using var cancellation = new CancellationTokenSource();
        _temp.OnWork = cancellationToken =>
        {
            cancellation.Cancel();
            cancellationToken.WaitHandle.WaitOne(Patience);
            cancellationToken.ThrowIfCancellationRequested();
        };

        Assert.Throws<OperationCanceledException>(() => helper.Analyzers[0].Analyze(cancellation.Token));

        await server.WaitAsync(Patience, Token);
    }

    [Fact]
    public void One_failing_target_does_not_stop_the_others()
    {
        using var helper = new SystemHelper(_ui, Serve());
        _temp.OnWork = _ => throw new InvalidOperationException();

        Assert.Throws<IOException>(() => Analyze(helper, 0));
        Assert.Equal(_reports.Entries, Analyze(helper, 1));
    }

    [Fact]
    public void Names_that_are_no_valid_text_arrive_unchanged()
    {
        using var helper = new SystemHelper(_ui, Serve());
        _temp.Entries = [Item("C:\\Windows\\Temp\\ü\ud800x"), new SkippedItem("C:\\Windows\\Temp\\\udc00", SkipReason.ReadOnly)];

        Assert.Equal(_temp.Entries, Analyze(helper, 0));
    }

    /// <summary>Like the real program, which closes the connection at its end.</summary>
    private async Task Serve(TimeSpan? idleLimit = null, TimeSpan? stopLimit = null)
    {
        var server = new HelperServer(
            [_temp, _reports],
            [_temp, _reports],
            idleLimit ?? HelperServer.IdleLimit,
            stopLimit ?? HelperServer.StopLimit);
        await server.RunAsync(_pipe, _parentEnded.Token);
        await _pipe.DisposeAsync();
    }

    private async Task SendAsync(byte[] line)
    {
        try
        {
            await _ui.WriteAsync(line, Token);
        }
        catch (IOException)
        {
            // The helper does not read to the end what it does not know.
        }
    }

    private static IReadOnlyList<AnalysisEntry> Analyze(SystemHelper helper, int target) =>
        helper.Analyzers[target].Analyze(Token);

    private static CleaningResult Clean(SystemHelper helper, int target, IEnumerable<FoundItem> items) =>
        helper.Cleaners[target].Clean(items, [], Token);

    private static FoundItem Item(string location) => new(location, 5, IsDirectory: false, new ItemVersion(1, 2, 3));

    private sealed class FakeTarget(string id) : IAnalyzer, ICleaner
    {
        public string Id => id;

        public IReadOnlyList<AnalysisEntry> Entries { get; set; } =
        [
            new SkippedItem(@"C:\Windows\Temp\new", SkipReason.TooRecent),
            Item(@"C:\Windows\Temp\old\file.txt"),
            new FoundItem(@"C:\Windows\Temp\old", 0, IsDirectory: true, new ItemVersion(4, 5, long.MaxValue)),
        ];

        public Action<CancellationToken>? OnWork { get; set; }

        /// <summary>What the cleaner was asked to delete, or null.</summary>
        public IReadOnlyList<FoundItem>? Cleaned { get; private set; }

        public IReadOnlyList<AnalysisEntry> Analyze(CancellationToken cancellationToken)
        {
            OnWork?.Invoke(cancellationToken);
            return Entries;
        }

        public CleaningResult Clean(
            IEnumerable<FoundItem> items, IReadOnlyCollection<Exclusion> exclusions, CancellationToken cancellationToken)
        {
            Cleaned = [.. items];
            OnWork?.Invoke(cancellationToken);
            return new CleaningResult(
                1, 1, 5, [new SkippedItem(@"C:\Windows\Temp\open", SkipReason.InUse)], cancellationToken.IsCancellationRequested);
        }
    }
}
