using System.Diagnostics.CodeAnalysis;
using RRCleaner.Core.Analysis;

namespace RRCleaner.Core.Updates;

/// <summary>Keeps asking in the background during a deletion, because an update can begin at any time (rule C8).</summary>
internal sealed class UpdateWatch : IDisposable
{
    /// <summary>How long the first answer may take.</summary>
    public static readonly TimeSpan FirstLimit = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan NextLimit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    // Older answers are worth nothing, whatever keeps the next one away. The computer may even have slept.
    private static readonly TimeSpan MaximumAge = Interval + NextLimit;

    private readonly CancellationTokenSource _end = new();
    private readonly TimeProvider _time;
    private readonly Task<SkipReason> _obstacle;
    private long _lastAnswer;

    /// <summary>Must be created right after <see cref="Ask"/> has found no obstacle.</summary>
    /// <param name="findObstacle">See <see cref="Cleaning.FolderTarget.FindObstacle"/>.</param>
    /// <param name="nextLimit">Only tests set it.</param>
    /// <param name="scheduler">Only tests set it.</param>
    public UpdateWatch(
        Func<SkipReason?> findObstacle,
        TimeProvider time,
        TimeSpan? nextLimit = null,
        TaskScheduler? scheduler = null)
    {
        _time = time;
        _lastAnswer = time.GetTimestamp();
        var token = _end.Token;
        _obstacle = Task.Factory.StartNew(WatchAsync, token, TaskCreationOptions.None, scheduler ?? TaskScheduler.Default)
            .Unwrap();

        async Task<SkipReason> WatchAsync()
        {
            while (true)
            {
                await Task.Delay(Interval, token).ConfigureAwait(false);
                if (await AskAsync(findObstacle, nextLimit ?? NextLimit, token).ConfigureAwait(false) is { } obstacle)
                {
                    return obstacle;
                }

                Volatile.Write(ref _lastAnswer, time.GetTimestamp());
            }
        }
    }

    /// <summary>
    /// Set if something speaks against the deletion. Null only as long as the last clear answer is recent, so a watch
    /// that fails or never gets to run is an obstacle too.
    /// </summary>
    public SkipReason? Obstacle =>
        _obstacle.IsCompletedSuccessfully ? _obstacle.Result
        : _obstacle.IsCompleted || _time.GetElapsedTime(Volatile.Read(ref _lastAnswer)) > MaximumAge
            ? SkipReason.UnknownUpdates
            : null;

    /// <summary>Everything but a clear answer in time counts as an obstacle.</summary>
    /// <exception cref="OperationCanceledException">It was cancelled.</exception>
    public static SkipReason? Ask(Func<SkipReason?> findObstacle, TimeSpan limit, CancellationToken cancellationToken) =>
        AskAsync(findObstacle, limit, cancellationToken).GetAwaiter().GetResult();

    // A question without an answer is left behind. It cannot be ended from outside, but it holds nothing up either.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "Whatever goes wrong, the answer is missing.")]
    private static async Task<SkipReason?> AskAsync(
        Func<SkipReason?> findObstacle, TimeSpan limit, CancellationToken cancellationToken)
    {
        try
        {
            return await Task.Run(findObstacle, CancellationToken.None)
                .WaitAsync(limit, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return SkipReason.UnknownUpdates;
        }
    }

    public void Dispose()
    {
        _end.Cancel();
        _end.Dispose();
    }
}
