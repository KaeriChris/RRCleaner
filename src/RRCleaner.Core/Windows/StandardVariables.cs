using System.ComponentModel;
using System.Runtime.InteropServices;

namespace RRCleaner.Core.Windows;

/// <summary>
/// Windows builds some folders, such as the one for program data, from environment variables of the process.
/// Whoever starts the process can set them.
/// </summary>
public static unsafe partial class StandardVariables
{
    /// <summary>
    /// Sets the variables that matter to their real values. Must run before anything else asks Windows for a folder,
    /// because Windows remembers the answers.
    /// </summary>
    public static void Restore()
    {
        const int MaximumLength = 260;
        var buffer = stackalloc char[MaximumLength];
        var length = GetSystemWindowsDirectoryW(buffer, MaximumLength);
        if (length is 0 or >= MaximumLength)
        {
            throw new Win32Exception();
        }

        var windows = new string(buffer, 0, (int)length);
        Environment.SetEnvironmentVariable("SystemRoot", windows);
        Environment.SetEnvironmentVariable("windir", windows);
        Environment.SetEnvironmentVariable("SystemDrive", windows[..2]);

        // Windows knows the profile from the account, but builds the folders in it from the variable.
        Environment.SetEnvironmentVariable("USERPROFILE", KnownFolder.GetPath(KnownFolder.Profile));
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetSystemWindowsDirectoryW(char* buffer, uint size);
}
