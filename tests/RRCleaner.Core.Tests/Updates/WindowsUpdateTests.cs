using System.Diagnostics;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Updates;
using Xunit;

namespace RRCleaner.Core.Tests.Updates;

/// <summary>Tests T45, T46 and T50 from part F of docs/loeschregeln.md, as far as they need no folder.</summary>
public class WindowsUpdateTests
{
    private const int Manual = 3;
    private const int Disabled = 4;

    private static readonly UpdateState Idle = new(false, false, UpdateState.Succeeded, false);

    // T45
    [Fact]
    public void Every_doubt_is_an_obstacle()
    {
        Assert.Null(Idle.Obstacle);
        Assert.Equal(SkipReason.UpdateNeedsRestart, (Idle with { NeedsRestart = true }).Obstacle);
        Assert.Equal(SkipReason.UpdatePending, (Idle with { IsInstalling = true }).Obstacle);
        Assert.Equal(SkipReason.UpdatePending, (Idle with { HasDownload = true }).Obstacle);

        // Not started, in progress, succeeded with errors, failed, aborted
        Assert.All(
            [0, 1, 3, 4, 5],
            code => Assert.Equal(SkipReason.UnknownUpdates, (Idle with { ResultCode = code }).Obstacle));
    }

    // T50
    [Theory]
    [InlineData(Disabled, SkipReason.UpdatesDisabled)]
    [InlineData(null, SkipReason.UnknownUpdates)]
    public void Asks_nothing_if_the_service_may_be_off(int? startType, SkipReason expected) => Assert.Equal(
        expected, WindowsUpdate.FindObstacle(startType, () => throw new InvalidOperationException("It was asked.")));

    [Fact]
    public void Asks_if_the_service_is_on() => Assert.Null(WindowsUpdate.FindObstacle(Manual, () => Idle));

    // T46: asks the real Windows Update. What it answers depends on the computer.
    [Fact]
    public void Gets_an_answer_from_Windows_without_changing_the_service()
    {
        var before = WindowsUpdate.ReadStartType();
        Assert.NotNull(before);

        var obstacle = WindowsUpdate.FindObstacle();

        Assert.NotEqual(SkipReason.UnknownUpdates, obstacle);
        Assert.Equal(before, WindowsUpdate.ReadStartType());
    }

    // T45
    [Fact]
    public void No_answer_is_an_obstacle()
    {
        var token = TestContext.Current.CancellationToken;
        using var never = new ManualResetEventSlim();
        SkipReason? Wait()
        {
            never.Wait(token);
            return null;
        }

        Assert.Equal(SkipReason.UnknownUpdates, UpdateWatch.Ask(Wait, TimeSpan.FromMilliseconds(50), token));
        Assert.Equal(SkipReason.UnknownUpdates, UpdateWatch.Ask(() => throw new IOException(), UpdateWatch.FirstLimit, token));

        using var cancelled = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        Assert.ThrowsAny<OperationCanceledException>(() => UpdateWatch.Ask(Wait, UpdateWatch.FirstLimit, cancelled.Token));
        never.Set();
    }

    // T47
    [Fact]
    public async Task Goes_on_asking_until_there_is_an_obstacle()
    {
        var token = TestContext.Current.CancellationToken;
        var questions = 0;
        using var watch = new UpdateWatch(
            () => ++questions < 2 ? null : SkipReason.UpdatePending, TimeProvider.System);
        Assert.Null(watch.Obstacle);
        var time = Stopwatch.StartNew();
        while (watch.Obstacle is null && time.Elapsed < TimeSpan.FromSeconds(20))
        {
            await Task.Delay(20, token);
        }

        Assert.Equal(SkipReason.UpdatePending, watch.Obstacle);
        Assert.Equal(2, questions);
    }

    // T47
    [Fact]
    public async Task A_missing_answer_later_on_is_an_obstacle()
    {
        var token = TestContext.Current.CancellationToken;
        using var never = new ManualResetEventSlim();
        using var watch = new UpdateWatch(
            () =>
            {
                never.Wait(token);
                return null;
            },
            TimeProvider.System,
            TimeSpan.FromMilliseconds(50));
        var time = Stopwatch.StartNew();
        while (watch.Obstacle is null && time.Elapsed < TimeSpan.FromSeconds(20))
        {
            await Task.Delay(20, token);
        }

        Assert.Equal(SkipReason.UnknownUpdates, watch.Obstacle);
        never.Set();
    }
}
