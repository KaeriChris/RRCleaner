using System.IO.Pipes;
using System.Security.Principal;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Helper;

/// <summary>The program with administrator rights. It serves only the process that has started it.</summary>
public static class HelperHost
{
    private const int ConnectTimeout = 10_000;

    /// <summary>Returns when the helper has to end.</summary>
    /// <param name="args">Must be empty (rule C1).</param>
    /// <returns>The exit code. Only 0 means that there was a connection to the interface.</returns>
    public static async Task<int> RunAsync(IReadOnlyCollection<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Count > 0 || !Environment.IsPrivilegedProcess)
        {
            return 1;
        }

        // The user, or any program of the user, has set the variables.
        StandardVariables.ReplaceAll();

        // If this Windows cannot do that, the checks of the cleaner still protect.
        ProcessProtection.BlockUntrustedRedirections();
        using var parent = ParentProcess.Find();
        if (parent is null)
        {
            return 1;
        }

        using var end = new CancellationTokenSource();
        parent.OnEnd(end.Cancel);
        using var connection = await ConnectAsync(parent.Id, end.Token).ConfigureAwait(false);
        if (connection is null)
        {
            return 1;
        }

        var rules = new Lazy<TargetRules>(() => new TargetRules());
        var targets = FolderTarget.OfSystem(SystemFolders.OfThisComputer());
        var server = new HelperServer(
            targets.Select(target => new FolderAnalyzer(target, rules)),
            targets.Select(target => new FolderCleaner(target, rules, _ => false)),
            HelperServer.IdleLimit,
            HelperServer.StopLimit);
        await server.RunAsync(connection, end.Token).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Returns null if the process offers no connection, or if another one has taken its place (rule C7).</summary>
    internal static async Task<Stream?> ConnectAsync(int processId, CancellationToken cancellationToken)
    {
        // Rule C6: the other side learns nothing about this process and cannot act with its rights.
        var pipe = new NamedPipeClientStream(
            ".",
            HelperProtocol.GetPipeName(processId),
            PipeDirection.InOut,
            PipeOptions.Asynchronous,
            TokenImpersonationLevel.Anonymous);
        try
        {
            await pipe.ConnectAsync(ConnectTimeout, cancellationToken).ConfigureAwait(false);
            if (PipeProcess.FindServer(pipe.SafePipeHandle) == processId)
            {
                return pipe;
            }
        }
        catch (Exception error)
            when (error is IOException or TimeoutException or UnauthorizedAccessException or OperationCanceledException)
        {
            // Same as no connection.
        }

        await pipe.DisposeAsync().ConfigureAwait(false);
        return null;
    }
}
