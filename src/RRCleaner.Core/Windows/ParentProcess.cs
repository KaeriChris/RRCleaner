using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RRCleaner.Core.Windows;

/// <summary>
/// The process that has started this one. For a process with administrator rights, Windows names the one that has asked
/// for it.
/// </summary>
internal sealed unsafe partial class ParentProcess : IDisposable
{
    private const uint QueryLimitedInformation = 0x1000;
    private const uint Synchronize = 0x100000;

    private readonly WaitHandle? _end;

    private ParentProcess(int id, WaitHandle? end)
    {
        Id = id;
        _end = end;
    }

    public int Id { get; }

    /// <summary>Returns null if the parent is not running any more.</summary>
    public static ParentProcess? Find()
    {
        ProcessInformation information;
        if (NtQueryInformationProcess(-1, 0, &information, sizeof(ProcessInformation), out _) < 0)
        {
            return null;
        }

        var id = (int)information.ParentId;
        var handle = OpenProcess(QueryLimitedInformation | Synchronize, false, id);
        if (handle == 0)
        {
            // Windows refuses this if the user has confirmed with the password of another account. The end of the parent
            // then only shows in the connection to it.
            const int AccessDenied = 5;
            return Marshal.GetLastPInvokeError() == AccessDenied ? new ParentProcess(id, null) : null;
        }

        var end = new ManualResetEvent(false) { SafeWaitHandle = new SafeWaitHandle(handle, ownsHandle: true) };

        // Windows gives the number of an ended process to a new one, which would then be younger than this process.
        if (GetCreationTime(handle) is { } parentTime && GetCreationTime(-1) is { } ownTime && parentTime <= ownTime)
        {
            return new ParentProcess(id, end);
        }

        end.Dispose();
        return null;
    }

    /// <summary>Calls the action as soon as the parent has ended, if Windows allows to watch it.</summary>
    public void OnEnd(Action action)
    {
        if (_end is not null)
        {
            ThreadPool.RegisterWaitForSingleObject(_end, (_, _) => action(), null, Timeout.Infinite, executeOnlyOnce: true);
        }
    }

    public void Dispose() => _end?.Dispose();

    private static long? GetCreationTime(nint process) =>
        GetProcessTimes(process, out var creation, out _, out _, out _) ? creation : null;

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int NtQueryInformationProcess(
        nint process, int infoClass, void* info, int size, out int returnedSize);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(
        nint process, out long creation, out long exit, out long kernel, out long user);

    // PROCESS_BASIC_INFORMATION
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint ExitStatus;
        public nint EnvironmentBlock;
        public nint AffinityMask;
        public nint BasePriority;
        public nint Id;
        public nint ParentId;
    }
}
