using System.Buffers.Binary;
using System.Runtime.InteropServices;
using RRCleaner.Core.Analysis;
using Microsoft.Win32.SafeHandles;

namespace RRCleaner.Core.Windows;

/// <summary>
/// Lists a folder through its handle. Unlike the .NET methods, this returns the file ID and the change time,
/// which the deletion rules need.
/// </summary>
internal static partial class DirectoryReader
{
    private const int FileListDirectory = 0x1;
    private const int OpenExisting = 3;
    private const int BackupSemantics = 0x02000000; // Required to open a folder.
    private const int OpenReparsePoint = 0x00200000; // Opens a redirection itself, not its destination.
    private const int FileBasicInfo = 0;
    private const int FileIdBothDirectoryInfo = 10;
    private const int FileIdBothDirectoryRestartInfo = 11;
    private const int FileIdInfo = 18;
    private const int ErrorNoMoreFiles = 18;

    /// <param name="folderEntry">The folder itself, in its state before it was listed.</param>
    /// <exception cref="IOException">The folder cannot be read or is a redirection.</exception>
    public static List<DirectoryEntry> Read(string path, out DirectoryEntry folderEntry)
    {
        // The prefix allows long paths and stops Windows from changing unusual names, such as "a. ".
        using var folder = CreateFile(
            @"\\?\" + path,
            FileListDirectory,
            FileShare.ReadWrite | FileShare.Delete,
            0,
            OpenExisting,
            BackupSemantics | OpenReparsePoint,
            0);
        if (folder.IsInvalid)
        {
            throw LastError(path);
        }

        var buffer = new byte[64 * 1024];
        var id = new byte[24];
        if (!GetFileInformationByHandleEx(folder, FileBasicInfo, buffer, 40)
            || !GetFileInformationByHandleEx(folder, FileIdInfo, id, id.Length))
        {
            throw LastError(path);
        }

        // Offsets follow the documented layouts of FILE_BASIC_INFO and FILE_ID_INFO.
        folderEntry = new DirectoryEntry(
            Path.GetFileName(path),
            (FileAttributes)BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(32)),
            0,
            BinaryPrimitives.ReadInt64LittleEndian(buffer),
            new ItemVersion(
                FileId: BinaryPrimitives.ReadInt64LittleEndian(id.AsSpan(8)),
                LastWriteTime: BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(16)),
                ChangeTime: BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(24))));

        // The folder may have been replaced since its parent was listed.
        if (folderEntry.IsRedirection)
        {
            throw new IOException($"'{path}' is a redirection.");
        }

        return Read(folder, path, buffer);
    }

    /// <summary>Lists a folder that is already open.</summary>
    /// <param name="path">Only for error messages.</param>
    /// <exception cref="IOException">The folder cannot be read.</exception>
    public static List<DirectoryEntry> Read(SafeFileHandle folder, string path) =>
        Read(folder, path, new byte[64 * 1024]);

    private static List<DirectoryEntry> Read(SafeFileHandle folder, string path, byte[] buffer)
    {
        var entries = new List<DirectoryEntry>();

        // Windows remembers in the handle how far it was listed. Without the restart, a second list would be empty.
        var infoClass = FileIdBothDirectoryRestartInfo;
        while (GetFileInformationByHandleEx(folder, infoClass, buffer, buffer.Length))
        {
            AddEntries(buffer, entries);
            infoClass = FileIdBothDirectoryInfo;
        }

        return Marshal.GetLastPInvokeError() == ErrorNoMoreFiles ? entries : throw LastError(path);
    }

    // Offsets follow the documented layout of FILE_ID_BOTH_DIR_INFO.
    private static void AddEntries(ReadOnlySpan<byte> buffer, List<DirectoryEntry> entries)
    {
        while (true)
        {
            var nameLength = BinaryPrimitives.ReadInt32LittleEndian(buffer[60..]);
            var name = new string(MemoryMarshal.Cast<byte, char>(buffer.Slice(104, nameLength)));
            if (name is not ("." or ".."))
            {
                entries.Add(new DirectoryEntry(
                    name,
                    (FileAttributes)BinaryPrimitives.ReadInt32LittleEndian(buffer[56..]),
                    BinaryPrimitives.ReadInt64LittleEndian(buffer[40..]),
                    BinaryPrimitives.ReadInt64LittleEndian(buffer[8..]),
                    new ItemVersion(
                        FileId: BinaryPrimitives.ReadInt64LittleEndian(buffer[96..]),
                        LastWriteTime: BinaryPrimitives.ReadInt64LittleEndian(buffer[24..]),
                        ChangeTime: BinaryPrimitives.ReadInt64LittleEndian(buffer[32..]))));
            }

            var next = BinaryPrimitives.ReadInt32LittleEndian(buffer);
            if (next == 0)
            {
                return;
            }

            buffer = buffer[next..];
        }
    }

    private static IOException LastError(string path)
    {
        var error = Marshal.GetLastPInvokeError();
        return new IOException($"'{path}': {Marshal.GetPInvokeErrorMessage(error)}", error);
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true,
        StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle CreateFile(
        string path, int access, FileShare share, nint securityAttributes, int disposition, int flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(
        SafeFileHandle file, int infoClass, Span<byte> buffer, int bufferSize);
}
