using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using CleanerChan.Core.Analysis;
using CleanerChan.Core.Windows;

namespace CleanerChan.Core.Recycling;

/// <summary>Uses only documented functions of the Windows shell.</summary>
internal sealed partial class RecycleBin : IRecycleBin
{
    private const uint NoConfirmation = 0x1;
    private const uint NoProgress = 0x2;
    private const uint NoSound = 0x4;
    private const int FileSystemPath = unchecked((int)0x80058000); // SIGDN_FILESYSPATH

    private static readonly Guid FolderId = new("B7534046-3ECB-4C18-BE4E-64CD4CB7D6AC");
    private static readonly Guid EnumItemsHandler = new("94F60519-2850-4924-AA5A-D15E84868039"); // BHID_EnumItems

    // The display name would lack the extension if the Explorer hides it.
    private static readonly PropertyKey FileName = new(new Guid("41CF5AE0-F75A-4806-BD87-59C7D9248EB9"), 100);
    private static readonly PropertyKey Size = new(new Guid("B725F130-47EF-101A-A5F1-02608C9EEBAC"), 12);
    private static readonly PropertyKey DeletedFrom = new(new Guid("9B174B33-40FF-11D2-A27E-00C04FC30871"), 2);
    private static readonly PropertyKey DateDeleted = new(new Guid("9B174B33-40FF-11D2-A27E-00C04FC30871"), 3);

    public IReadOnlyList<RecycledItem> List() => RunOnShellThread(() =>
    {
        var items = new List<RecycledItem>();
        IShellItem2? folder = null;
        IEnumShellItems? enumerator = null;
        try
        {
            Check(SHGetKnownFolderItem(FolderId, 0, 0, typeof(IShellItem2).GUID, out folder));
            Check(folder.BindToHandler(0, EnumItemsHandler, typeof(IEnumShellItems).GUID, out enumerator));
            while (true)
            {
                var result = enumerator.Next(1, out var item, out var count);
                if (count == 0)
                {
                    Check(result);
                    return items;
                }

                try
                {
                    items.Add(Read(item!));
                }
                finally
                {
                    Release(item);
                }
            }
        }
        finally
        {
            Release(enumerator);
            Release(folder);
        }
    });

    public long Count(string drive) => RunOnShellThread(() =>
    {
        var info = new QueryInfo { StructSize = Marshal.SizeOf<QueryInfo>() };
        Check(SHQueryRecycleBin(drive, ref info));
        return info.ItemCount;
    });

    public void Empty(string drive) => RunOnShellThread(() =>
    {
        // Without a drive, Windows would empty all recycle bins.
        ArgumentException.ThrowIfNullOrEmpty(drive);
        Check(SHEmptyRecycleBin(0, drive, NoConfirmation | NoProgress | NoSound));
        return true;
    });

    public SkipReason? FindObstacle(RecycledItem item, CancellationToken cancellationToken) =>
        StoredItem.FindObstacle(item.StoredAt, cancellationToken);

    public bool IsOnDisk(RecycledItem item) => StoredItem.Exists(item.StoredAt);

    private static RecycledItem Read(IShellItem2 item)
    {
        Check(item.GetDisplayName(FileSystemPath, out var storedAt));
        Check(item.GetString(FileName, out var name));
        Check(item.GetString(DeletedFrom, out var folder));
        Check(item.GetFileTime(DateDeleted, out var time));

        // Windows does not always know the size of a folder.
        var isSizeKnown = item.GetUInt64(Size, out var bytes) >= 0;
        return new RecycledItem(Path.Join(folder, name), isSizeKnown ? (long)bytes : 0, storedAt, time)
        {
            IsFolder = Directory.Exists(storedAt),
            IsSizeKnown = isSizeKnown,
        };
    }

    private static void Check(int result)
    {
        if (result < 0)
        {
            throw new IOException($"The recycle bin reported error 0x{result:X8}.", result);
        }
    }

    // The shell expects a thread of its own kind (STA), which pool threads are not.
    private static T RunOnShellThread<T>(Func<T> action)
    {
        T result = default!;
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
#pragma warning disable CA1031 // The error is thrown again on the calling thread.
            catch (Exception caught)
#pragma warning restore CA1031
            {
                error = ExceptionDispatchInfo.Capture(caught);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
        return result;
    }

    private static void Release(object? item) => (item as ComObject)?.FinalRelease();

    [LibraryImport("shell32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int SHGetKnownFolderItem(
        in Guid folderId, uint flags, nint token, in Guid interfaceId,
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IShellItem2>))] out IShellItem2 item);

    [LibraryImport("shell32.dll", EntryPoint = "SHQueryRecycleBinW", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int SHQueryRecycleBin(string drive, ref QueryInfo info);

    [LibraryImport("shell32.dll", EntryPoint = "SHEmptyRecycleBinW", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int SHEmptyRecycleBin(nint window, string drive, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct QueryInfo
    {
        public int StructSize;
        public long TotalSize;
        public long ItemCount;
    }
}
