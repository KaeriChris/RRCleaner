using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RRCleaner.Core.Windows;

/// <summary>Tells which process is at the other end of a pipe.</summary>
internal static partial class PipeProcess
{
    /// <summary>Returns null if Windows does not know.</summary>
    public static int? FindServer(SafePipeHandle pipe) => GetNamedPipeServerProcessId(pipe, out var id) ? id : null;

    /// <summary>Returns null if Windows does not know.</summary>
    public static int? FindClient(SafePipeHandle pipe) => GetNamedPipeClientProcessId(pipe, out var id) ? id : null;

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int id);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int id);
}
