using System.ComponentModel;
using System.Runtime.InteropServices;
using RRCleaner.Core.Analysis;
using Microsoft.Win32.SafeHandles;

namespace RRCleaner.Core.Windows;

/// <summary>
/// An open file or folder. Everything below a drive is opened one name at a time, relative to the handle of its folder
/// (rule B2), so nobody can swap a part of the path between the check and the deletion.
/// Folders cannot be renamed, moved or replaced as long as they are open here. Files cannot be opened by others, except after <see cref="OpenShared"/>.
/// All methods throw a <see cref="Win32Exception"/> on failure.
/// </summary>
internal sealed unsafe partial class OpenItem : IDisposable
{
    private const uint ListDirectory = 0x1;
    private const uint ReadData = 0x1;
    private const uint WriteData = 0x2;
    private const uint ReadAttributes = 0x80;
    private const uint WriteAttributes = 0x100;
    private const uint Delete = 0x10000;
    private const uint Synchronize = 0x100000;
    private const int OpenExisting = 3;
    private const int BackupSemantics = 0x02000000; // Required to open a folder.
    private const int OpenReparsePointFlag = 0x00200000;

    private const uint FileOpen = 1;
    private const uint FileCreate = 2; // Fails if the name is already taken.
    private const uint DirectoryFile = 0x1;
    private const uint NonDirectoryFile = 0x40;
    private const uint SynchronousIo = 0x20;
    private const uint CompleteIfOplocked = 0x100;
    private const uint OpenReparsePoint = 0x200000; // Opens a redirection itself, not its destination.
    private const uint CaseInsensitive = 0x40;

    private const int FileBasicInfo = 0;
    private const int FileStandardInfo = 1;
    private const int FileRenameInfo = 3;
    private const int FileDispositionInfo = 4;
    private const int FileIdInfo = 18;

    private readonly SafeFileHandle _handle;
    private readonly string _name;

    private OpenItem(SafeFileHandle handle, string name)
    {
        _handle = handle;
        _name = name;
    }

    /// <param name="root">Such as "C:\".</param>
    public static OpenItem OpenDrive(string root)
    {
        var handle = CreateFile(
            @"\\?\" + root,
            ListDirectory | ReadAttributes | Synchronize,
            FileShare.ReadWrite,
            0,
            OpenExisting,
            BackupSemantics | OpenReparsePointFlag,
            0);
        if (handle.IsInvalid)
        {
            var error = new Win32Exception(Marshal.GetLastPInvokeError());
            handle.Dispose();
            throw error;
        }

        return new OpenItem(handle, root);
    }

    /// <summary>
    /// Resolves short names and redirections in the path of a folder on a local drive. Returns null if that fails.
    /// </summary>
    public static string? FindFinalPath(string folder)
    {
        if (folder.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return null;
        }

        using var handle = CreateFile(
            folder, ReadAttributes, FileShare.ReadWrite | FileShare.Delete, 0, OpenExisting, BackupSemantics, 0);
        if (handle.IsInvalid)
        {
            return null;
        }

        try
        {
            return new OpenItem(handle, folder).ReadFinalPath();
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    /// <summary>True if the name is exactly one part of a path and not a data stream.</summary>
    public static bool IsValidName(string name) =>
        name.Length is > 0 and < 256 && name is not ("." or "..") && name.AsSpan().IndexOfAny(@"\/:" + '\0') < 0;

    /// <summary>
    /// Opens a subfolder, or the redirection itself if it is one. The caller must check that.
    /// </summary>
    public OpenItem OpenFolder(string name, bool forDeletion) => Open(
        name,
        ListDirectory | ReadAttributes | Synchronize | (forDeletion ? Delete : 0),
        FileShare.ReadWrite,
        DirectoryFile);

    /// <summary>Opens a file for deletion. Fails if any other program has it open.</summary>
    public OpenItem OpenFile(string name) =>
        Open(name, ReadAttributes | Synchronize | Delete, FileShare.None, NonDirectoryFile);

    /// <summary>
    /// Opens a file that others may read and change meanwhile, but not delete, move or replace.
    /// </summary>
    // Windows only checks this for a handle that may read or write the content.
    public OpenItem OpenShared(string name) =>
        Open(name, ReadData | ReadAttributes | Synchronize, FileShare.ReadWrite, NonDirectoryFile);

    /// <summary>Opens a file that nobody can change as long as it is open here. Fails if a program could already do so.</summary>
    public OpenItem OpenForReading(string name) =>
        Open(name, ReadData | ReadAttributes | Synchronize, FileShare.Read, NonDirectoryFile);

    /// <summary>Creates a subfolder and opens it so that it can be renamed. Fails if the name is taken.</summary>
    public OpenItem CreateFolder(string name) => Open(
        name, ListDirectory | ReadAttributes | Synchronize | Delete, FileShare.ReadWrite, DirectoryFile, FileCreate);

    /// <summary>Creates a file and opens it for writing. Fails if the name is taken.</summary>
    public OpenItem CreateFile(string name) => Open(
        name, WriteData | ReadAttributes | WriteAttributes | Synchronize, FileShare.None, NonDirectoryFile, FileCreate);

    /// <summary>The content of a file. Disposing the stream also closes this item.</summary>
    public FileStream OpenStream(FileAccess access) => new(_handle, access, bufferSize: 0);

    /// <param name="time">As a raw Windows file time.</param>
    /// <exception cref="IOException">Windows does not accept the time.</exception>
    public void SetLastWriteTime(long time) => File.SetLastWriteTimeUtc(_handle, DateTime.FromFileTimeUtc(time));

    /// <summary>
    /// Renames a folder that was opened for deletion or created here. Fails if the new name is taken or if anything in
    /// the folder is open.
    /// </summary>
    /// <param name="parent">The folder that contains it. It has to be open, with all folders above it.</param>
    // Windows wants a full path here. Nobody can redirect it, because all folders on the way are open.
    public void Rename(OpenItem parent, string newName)
    {
        if (!IsValidName(newName))
        {
            throw new ArgumentException("Not a single name.", nameof(newName));
        }

        var path = $@"\\?\{parent.ReadFinalPath().TrimEnd('\\')}\{newName}";
        var length = path.Length * sizeof(char);
        var size = sizeof(RenameInfo) + length;
        var buffer = new byte[size];
        fixed (byte* start = buffer)
        {
            var info = (RenameInfo*)start;
            info->FileNameLength = length;
            path.CopyTo(new Span<char>(&info->FileName, path.Length));
            if (!SetFileInformationByHandle(_handle, FileRenameInfo, info, size))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
        }
    }

    /// <summary>Fails if any other program has the file open or runs it. Opens it only for a moment.</summary>
    /// <param name="allowsReadOnly">
    /// Windows does not tell whether a read-only file runs as a program. True accepts that, false makes it fail.
    /// </param>
    public void CheckUnused(string name, bool allowsReadOnly)
    {
        const int AccessDenied = 5;
        try
        {
            // Windows refuses write access to a program that is running. Nothing is written.
            Open(name, ReadAttributes | Synchronize | Delete | WriteData, FileShare.None, NonDirectoryFile).Dispose();
        }
        catch (Win32Exception error) when (allowsReadOnly && error.NativeErrorCode == AccessDenied)
        {
            // Read-only files cannot be opened for writing, but Windows can still delete them.
            OpenFile(name).Dispose();
        }
    }

    public DirectoryEntry ReadEntry(out int linkCount)
    {
        BasicInfo basic;
        StandardInfo standard;
        IdInfo id;
        Read(FileBasicInfo, &basic, sizeof(BasicInfo));
        Read(FileStandardInfo, &standard, sizeof(StandardInfo));
        Read(FileIdInfo, &id, sizeof(IdInfo));
        linkCount = standard.NumberOfLinks;
        return new DirectoryEntry(
            _name,
            basic.Attributes,
            standard.EndOfFile,
            basic.CreationTime,
            new ItemVersion(id.FileId, basic.LastWriteTime, basic.ChangeTime));
    }

    /// <summary>Where the item really is, for example "C:\Users\Kim\AppData\Local\Temp".</summary>
    public string ReadFinalPath()
    {
        const string Prefix = @"\\?\";
        var buffer = new char[512];
        while (true)
        {
            int length;
            fixed (char* start = buffer)
            {
                length = GetFinalPathNameByHandle(_handle, start, buffer.Length, 0);
            }

            if (length == 0)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            if (length < buffer.Length)
            {
                var path = new string(buffer, 0, length);
                return path.StartsWith(Prefix, StringComparison.Ordinal) ? path[Prefix.Length..] : path;
            }

            buffer = new char[length + 1];
        }
    }

    /// <exception cref="IOException">The folder cannot be read.</exception>
    public List<DirectoryEntry> List() => DirectoryReader.Read(_handle, _name);

    /// <summary>
    /// Marks the item for deletion or takes that back. Windows deletes it as soon as this handle is closed.
    /// </summary>
    public void SetDeleted(bool isDeleted)
    {
        var disposition = isDeleted ? (byte)1 : (byte)0;
        if (!SetFileInformationByHandle(_handle, FileDispositionInfo, &disposition, sizeof(byte)))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    /// <summary>
    /// True if the item is in a folder that a program such as OneDrive keeps in sync, or if Windows gives no clear answer.
    /// </summary>
    public bool IsSynced()
    {
        const int InfoBasic = 0;
        const int InvalidFunction = unchecked((int)0x80070001); // ERROR_INVALID_FUNCTION: the drive has no such folder at all
        const int NotUnderSyncRoot = unchecked((int)0x80070186); // ERROR_CLOUD_FILE_NOT_UNDER_SYNC_ROOT
        try
        {
            long id;
            return CfGetSyncRootInfoByHandle(_handle, InfoBasic, &id, sizeof(long), out _)
                is not (NotUnderSyncRoot or InvalidFunction);
        }
        catch (DllNotFoundException)
        {
            // This Windows has no support for synced folders.
            return false;
        }
    }

    public void Dispose() => _handle.Dispose();

    private OpenItem Open(string name, uint access, FileShare share, uint kind, uint disposition = FileOpen)
    {
        if (!IsValidName(name))
        {
            throw new ArgumentException("Not a single name.", nameof(name));
        }

        fixed (char* characters = name)
        {
            var length = (ushort)(name.Length * sizeof(char));
            var unicodeName = new UnicodeString { Length = length, MaximumLength = length, Buffer = characters };
            var attributes = new ObjectAttributes
            {
                Length = sizeof(ObjectAttributes),
                RootDirectory = _handle.DangerousGetHandle(),
                ObjectName = &unicodeName,
                Attributes = CaseInsensitive,
            };
            IoStatusBlock status;
            var result = NtCreateFile(
                out var handle, access, &attributes, &status, null, 0, share, disposition,
                kind | SynchronousIo | OpenReparsePoint | CompleteIfOplocked, null, 0);
            GC.KeepAlive(this);
            if (result < 0)
            {
                throw new Win32Exception(RtlNtStatusToDosError(result));
            }

            var item = new OpenItem(new SafeFileHandle(handle, ownsHandle: true), name);

            // Another program holds the file and has to let go first (oplock). It may never do so, and waiting for it
            // cannot be cancelled. That counts as in use.
            const int OplockBreakInProgress = 0x108;
            const int SharingViolation = 32;
            if (result == OplockBreakInProgress)
            {
                item.Dispose();
                throw new Win32Exception(SharingViolation);
            }

            return item;
        }
    }

    private void Read(int infoClass, void* info, int size)
    {
        if (!GetFileInformationByHandleEx(_handle, infoClass, info, size))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true,
        StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle CreateFile(
        string path, uint access, FileShare share, nint securityAttributes, int disposition, int flags, nint template);

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int NtCreateFile(
        out nint handle, uint access, ObjectAttributes* attributes, IoStatusBlock* status, long* allocationSize,
        uint fileAttributes, FileShare share, uint disposition, uint options, void* extendedAttributes, uint length);

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int RtlNtStatusToDosError(int status);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, void* info, int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetFileInformationByHandle(SafeFileHandle file, int infoClass, void* info, int size);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetFinalPathNameByHandle(SafeFileHandle file, char* path, int length, int flags);

    [LibraryImport("cldapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CfGetSyncRootInfoByHandle(
        SafeFileHandle file, int infoClass, void* info, int size, out int returnedSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public char* Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes
    {
        public int Length;
        public nint RootDirectory;
        public UnicodeString* ObjectName;
        public uint Attributes;
        public nint SecurityDescriptor;
        public nint SecurityQualityOfService;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock
    {
        public nint Status;
        public nint Information;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo
    {
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public FileAttributes Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StandardInfo
    {
        public long AllocationSize;
        public long EndOfFile;
        public int NumberOfLinks;
        public byte DeletePending;
        public byte Directory;
    }

    // The name follows right after its length. The buffer for it is larger than this structure.
    [StructLayout(LayoutKind.Sequential)]
    private struct RenameInfo
    {
        public int ReplaceIfExists;
        public nint RootDirectory;
        public int FileNameLength;
        public char FileName;
    }

    // NTFS only uses the lower half of the ID.
    [StructLayout(LayoutKind.Sequential)]
    private struct IdInfo
    {
        public ulong VolumeSerialNumber;
        public long FileId;
        public long UpperFileId;
    }
}
