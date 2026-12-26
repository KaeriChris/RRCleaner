using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace RRCleaner.Core.Backups;

/// <summary>
/// Encrypts a key with the Windows account (DPAPI), so that only the same user on the same Windows can use it.
/// Browsers protect their own keys in the same way.
/// </summary>
internal static unsafe partial class UserKey
{
    private const int NoInterface = 0x1; // Fails instead of asking the user.

    /// <exception cref="CryptographicException">Windows cannot encrypt it.</exception>
    public static byte[] Protect(ReadOnlySpan<byte> key)
    {
        fixed (byte* start = key)
        {
            var input = new Blob { Size = key.Length, Data = start };
            return CryptProtectData(&input, 0, 0, 0, 0, NoInterface, out var output)
                ? Take(output)
                : throw new CryptographicException(Marshal.GetLastPInvokeError());
        }
    }

    /// <exception cref="CryptographicException">Another user, another computer, or damaged.</exception>
    public static byte[] Unprotect(ReadOnlySpan<byte> data)
    {
        fixed (byte* start = data)
        {
            var input = new Blob { Size = data.Length, Data = start };
            return CryptUnprotectData(&input, 0, 0, 0, 0, NoInterface, out var output)
                ? Take(output)
                : throw new CryptographicException(Marshal.GetLastPInvokeError());
        }
    }

    private static byte[] Take(Blob blob)
    {
        var content = new Span<byte>(blob.Data, blob.Size);
        var result = content.ToArray();
        CryptographicOperations.ZeroMemory(content);
        Marshal.FreeHGlobal((nint)blob.Data);
        return result;
    }

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(
        Blob* input, nint description, nint entropy, nint reserved, nint prompt, int flags, out Blob output);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(
        Blob* input, nint description, nint entropy, nint reserved, nint prompt, int flags, out Blob output);

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Size;
        public byte* Data;
    }
}
