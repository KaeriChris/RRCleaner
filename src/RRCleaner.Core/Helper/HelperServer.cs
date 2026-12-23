using System.Diagnostics.CodeAnalysis;
using System.Text;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;

namespace RRCleaner.Core.Helper;

/// <summary>
/// Carries out the commands of the interface in the process with administrator rights.
/// It knows a fixed list of commands and ends at everything else (rule C1).
/// </summary>
internal sealed class HelperServer
{
    /// <summary>Rule C7.</summary>
    public static readonly TimeSpan IdleLimit = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How long a command may go on after its end was asked for. The helper must not stay because a call to Windows
    /// does not return.
    /// </summary>
    public static readonly TimeSpan StopLimit = TimeSpan.FromSeconds(10);

    private readonly Dictionary<string, Func<CancellationToken, byte[]>?> _commands = new(StringComparer.Ordinal);

    // Rule C2: only what this process has found itself can be deleted.
    private readonly Dictionary<string, IReadOnlyList<FoundItem>> _found = [];
    private readonly TimeSpan _idleLimit;
    private readonly TimeSpan _stopLimit;

    /// <param name="cleaners">One for each analyzer, with the same ID.</param>
    public HelperServer(IEnumerable<IAnalyzer> analyzers, IEnumerable<ICleaner> cleaners, TimeSpan idleLimit, TimeSpan stopLimit)
    {
        _idleLimit = idleLimit;
        _stopLimit = stopLimit;
        foreach (var analyzer in analyzers)
        {
            _commands.Add(HelperProtocol.Analyze + analyzer.Id, cancellationToken =>
            {
                _found.Remove(analyzer.Id);
                var entries = analyzer.Analyze(cancellationToken);
                _found[analyzer.Id] = [.. entries.OfType<FoundItem>()];
                return HelperProtocol.WriteEntries(entries);
            });
        }

        foreach (var cleaner in cleaners)
        {
            _commands.Add(HelperProtocol.Delete + cleaner.Id, cancellationToken =>
                _found.Remove(cleaner.Id, out var items)
                    ? HelperProtocol.WriteResult(cleaner.Clean(items, [], cancellationToken))
                    : HelperProtocol.WriteFailure());
        }

        // Only makes sense while another command is running.
        _commands.Add(HelperProtocol.Cancel, null);
    }

    /// <summary>
    /// Returns when the helper has to end: after the last deletion, after a cancellation, if the interface is gone,
    /// after too much time without a command, and after anything that is no valid command.
    /// A running deletion then stops before the next item. If it does not stop in time, it is left behind.
    /// The process must then end, which stops it for good.
    /// </summary>
    /// <param name="connection">Must support reading and writing at the same time.</param>
    /// <param name="cancellationToken">Ends the helper.</param>
    public async Task RunAsync(Stream connection, CancellationToken cancellationToken)
    {
        try
        {
            var next = ReadCommandAsync(connection, cancellationToken);
            while (true)
            {
                var command = await next.WaitAsync(_idleLimit, cancellationToken).ConfigureAwait(false);
                if (command is null || !_commands.TryGetValue(command, out var execute) || execute is null)
                {
                    return;
                }

                next = ReadCommandAsync(connection, cancellationToken);
                using var cancellation = new CancellationTokenSource();
                var work = Task.Run(() => Execute(execute, cancellation.Token), CancellationToken.None);
                var isInterrupted = await Task.WhenAny(work, next).ConfigureAwait(false) == next;
                if (isInterrupted)
                {
                    await cancellation.CancelAsync().ConfigureAwait(false);
                }

                var answer = await work
                    .WaitAsync(isInterrupted ? _stopLimit : Timeout.InfiniteTimeSpan, CancellationToken.None)
                    .ConfigureAwait(false);
                if (isInterrupted && await next.ConfigureAwait(false) != HelperProtocol.Cancel)
                {
                    return;
                }

                await connection.WriteAsync(answer, cancellationToken).ConfigureAwait(false);
                var isDone = command.StartsWith(HelperProtocol.Delete, StringComparison.Ordinal) && _found.Count == 0;
                if (isInterrupted || isDone)
                {
                    return;
                }
            }
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or TimeoutException)
        {
            // The interface is gone, it has not sent a command for too long, or the work does not stop.
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "The interface must learn that the command has failed. It has no use for the details.")]
    private static byte[] Execute(Func<CancellationToken, byte[]> execute, CancellationToken cancellationToken)
    {
        try
        {
            return execute(cancellationToken);
        }
        catch (Exception)
        {
            return HelperProtocol.WriteFailure();
        }
    }

    /// <summary>Returns null if the connection has ended or the line is too long for a command.</summary>
    private static async Task<string?> ReadCommandAsync(Stream connection, CancellationToken cancellationToken)
    {
        var line = new StringBuilder();
        var next = new byte[1];
        while (line.Length <= HelperProtocol.MaximumLineLength
            && await connection.ReadAsync(next, cancellationToken).ConfigureAwait(false) == 1)
        {
            if (next[0] == '\n')
            {
                return line.ToString();
            }

            line.Append((char)next[0]);
        }

        return null;
    }
}
