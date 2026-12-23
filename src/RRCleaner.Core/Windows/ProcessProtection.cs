using System.Runtime.InteropServices;

namespace RRCleaner.Core.Windows;

internal static unsafe partial class ProcessProtection
{
    private const int RedirectionTrustPolicy = 16;
    private const uint Enforce = 1;

    /// <summary>
    /// Keeps this process from following junctions that were created without administrator rights (rule C5).
    /// Returns false if this Windows does not support it.
    /// </summary>
    public static bool BlockUntrustedRedirections()
    {
        var flags = Enforce;
        return SetProcessMitigationPolicy(RedirectionTrustPolicy, &flags, sizeof(uint));
    }

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessMitigationPolicy(int policy, void* value, nint size);
}
