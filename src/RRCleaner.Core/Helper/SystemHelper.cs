using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Exclusions;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Helper;

/// <summary>The side of the interface: starts the helper and talks to it.</summary>
public sealed class SystemHelper : ISystemHelper
{
    public const string FileName = "RRCleaner.Helper.exe";

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);

    private readonly NamedPipeServerStream _connection;
    private readonly BinaryReader _reader;
    private readonly IDisposable? _process;
    private readonly Dictionary<string, int> _foundCounts = [];

    internal SystemHelper(NamedPipeServerStream connection, Task ended, IDisposable? process = null)
    {
        _connection = connection;
        _reader = new BinaryReader(new BufferedStream(connection));
        _process = process;
        Ended = ended;
        Analyzers = [.. SystemTargets.All.Select(id => new Analyzer(this, id))];
        Cleaners = [.. SystemTargets.All.Select(id => new Cleaner(this, id))];
    }

    public IReadOnlyList<IAnalyzer> Analyzers { get; }

    public IReadOnlyList<ICleaner> Cleaners { get; }

    public Task Ended { get; }

    /// <summary>Windows asks the user for administrator rights. That can take any time.</summary>
    /// <returns>Null if the user has declined.</returns>
    /// <exception cref="IOException">The helper cannot be started.</exception>
    public static async Task<ISystemHelper?> StartAsync(CancellationToken cancellationToken)
    {
        NamedPipeServerStream? pipe = null;
        Process? process = null;
        try
        {
            pipe = CreatePipe(Environment.ProcessId);

            // The question of Windows blocks the thread.
            process = await Task.Run(Launch, CancellationToken.None).ConfigureAwait(false)
                ?? throw new IOException("The helper has not started.");
            var ended = process.WaitForExitAsync(CancellationToken.None);
            var connected = pipe.WaitForConnectionAsync(cancellationToken);
            await Task.WhenAny(connected, ended, Task.Delay(ConnectTimeout, cancellationToken)).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!connected.IsCompletedSuccessfully || PipeProcess.FindClient(pipe.SafePipeHandle) != process.Id)
            {
                throw new IOException("The helper has not connected.");
            }

            var helper = new SystemHelper(pipe, ended, process);
            (pipe, process) = (null, null);
            return helper;
        }
        catch (Win32Exception error)
        {
            const int Cancelled = 1223;
            return error.NativeErrorCode == Cancelled ? null : throw new IOException("The helper cannot be started.", error);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or InvalidOperationException)
        {
            throw new IOException("The helper cannot be started.", error);
        }
        finally
        {
            // Without the connection, the helper ends by itself.
            if (pipe is not null)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
            }

            process?.Dispose();
        }
    }

    public void Dispose()
    {
        try
        {
            // Disposing alone would wait for a running answer and leave the helper at work.
            _connection.Disconnect();
        }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        {
            // The helper has already ended.
        }

        // The reader owns nothing else. Disposing it would try to write to a helper that may be gone.
        _connection.Dispose();
        _process?.Dispose();
    }

    /// <summary>
    /// Fails if a pipe with this name exists. Only this user and administrators can open it, and nobody through the network.
    /// </summary>
    internal static NamedPipeServerStream CreatePipe(int processId)
    {
        using var user = WindowsIdentity.GetCurrent();
        var access = new PipeSecurity();
        access.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        access.AddAccessRule(new PipeAccessRule(user.User!, PipeAccessRights.FullControl, AccessControlType.Allow));

        // The user may confirm with the password of another account.
        access.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.ReadWrite,
            AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(
            HelperProtocol.GetPipeName(processId),
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance,
            inBufferSize: 0,
            outBufferSize: 0,
            access);
    }

    private static Process? Launch() => Process.Start(new ProcessStartInfo(Path.Join(AppContext.BaseDirectory, FileName))
    {
        UseShellExecute = true,
        Verb = "runas",
        WorkingDirectory = Environment.SystemDirectory,
    });

    private T Ask<T>(string command, Func<BinaryReader, T> read, CancellationToken cancellationToken)
    {
        try
        {
            _connection.Write(HelperProtocol.ToLine(command));
            using (cancellationToken.Register(() => Send(HelperProtocol.Cancel)))
            {
                return read(_reader);
            }
        }
        // Disposing the helper in the middle of an answer can cause any of them.
        catch (Exception error) when (error is InvalidOperationException or OperationCanceledException)
        {
            throw new IOException("The helper has ended.", error);
        }

        void Send(string line)
        {
            try
            {
                _connection.Write(HelperProtocol.ToLine(line));
            }
            catch (Exception error) when (error is IOException or InvalidOperationException)
            {
                // The helper has already ended.
            }
        }
    }

    private sealed class Analyzer(SystemHelper helper, string id) : IAnalyzer
    {
        public string Id => id;

        public IReadOnlyList<AnalysisEntry> Analyze(CancellationToken cancellationToken)
        {
            try
            {
                var entries = helper.Ask(HelperProtocol.Analyze + id, HelperProtocol.ReadEntries, cancellationToken);
                helper._foundCounts[id] = entries.OfType<FoundItem>().Count();
                return entries;
            }
            catch (IOException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                throw;
            }
        }
    }

    private sealed class Cleaner(SystemHelper helper, string id) : ICleaner
    {
        public string Id => id;

        public CleaningResult Clean(
            IEnumerable<FoundItem> items, IReadOnlyCollection<Exclusion> exclusions, CancellationToken cancellationToken)
        {
            var all = items.ToList();
            if (all.Count != helper._foundCounts.GetValueOrDefault(id))
            {
                throw new ArgumentException("The helper can only delete everything that it has found.", nameof(items));
            }

            if (all.Exists(item => exclusions.Any(exclusion => exclusion.CoversPath(item.Location))))
            {
                return new CleaningResult(
                    0, 0, 0, [.. all.Select(item => new SkippedItem(item.Location, SkipReason.Excluded))], WasCancelled: false);
            }

            return helper.Ask(HelperProtocol.Delete + id, HelperProtocol.ReadResult, cancellationToken);
        }
    }
}
