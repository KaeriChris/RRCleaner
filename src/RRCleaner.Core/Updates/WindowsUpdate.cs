using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Security;
using Microsoft.Win32;
using RRCleaner.Core.Analysis;

namespace RRCleaner.Core.Updates;

/// <summary>
/// Asks Windows Update whether it still needs its downloads (rule C8). This class only reads. It neither changes a
/// service nor searches on the internet.
/// </summary>
internal static partial class WindowsUpdate
{
    private const string ServiceKey = @"SYSTEM\CurrentControlSet\Services\wuauserv";
    private const int Disabled = 4; // SERVICE_DISABLED
    private const int InProcess = 1; // CLSCTX_INPROC_SERVER

    // Includes hidden updates. Without the second part, Windows would leave out optional ones.
    private const string NotInstalled = "IsInstalled=0 or (IsInstalled=0 and DeploymentAction='OptionalInstallation')";

    private static readonly Guid SystemInformation = new("C01B9BA0-BEA7-41BA-B604-D0A36F469133");
    private static readonly Guid Installer = new("D2E0FE7F-D23E-48E1-93C0-6FA8CC346474");
    private static readonly Guid Searcher = new("B699E5E8-67FF-4177-88B0-3684A3388BFB");

    /// <summary>May take seconds or never return, so use <see cref="UpdateWatch"/>.</summary>
    /// <returns>Null if Windows Update needs nothing.</returns>
    /// <exception cref="IOException">Windows Update reports an error.</exception>
    public static SkipReason? FindObstacle() => FindObstacle(ReadStartType(), ReadState);

    /// <param name="startType">Of the service, or null if it is not readable.</param>
    /// <param name="readState">Not called if the service is off, because Windows would turn it on again to answer.</param>
    internal static SkipReason? FindObstacle(int? startType, Func<UpdateState> readState) => startType switch
    {
        null => SkipReason.UnknownUpdates,
        Disabled => SkipReason.UpdatesDisabled,
        _ => readState().Obstacle,
    };

    /// <summary>Returns null if it is not readable.</summary>
    internal static int? ReadStartType()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(ServiceKey);
            return key?.GetValue("Start") as int?;
        }
        catch (Exception error) when (error is IOException or SecurityException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static UpdateState ReadState()
    {
        var information = Create<ISystemInformation>(SystemInformation);
        var installer = Create<IUpdateInstaller>(Installer);
        var searcher = Create<IUpdateSearcher>(Searcher);
        ISearchResult? result = null;
        IUpdateCollection? updates = null;
        try
        {
            Check(information.GetRebootRequired(out var isRestartNeeded));
            Check(installer.GetRebootRequiredBeforeInstallation(out var isRestartNeededFirst));
            Check(installer.GetIsBusy(out var isBusy));
            Check(searcher.PutOnline(0));
            Check(searcher.Search(NotInstalled, out result));
            Check(result.GetResultCode(out var resultCode));
            Check(result.GetUpdates(out updates));
            return new UpdateState(
                isRestartNeeded != 0 || isRestartNeededFirst != 0, isBusy != 0, resultCode, IsAnyDownloaded(updates));
        }
        finally
        {
            Release(updates);
            Release(result);
            Release(searcher);
            Release(installer);
            Release(information);
        }
    }

    private static bool IsAnyDownloaded(IUpdateCollection updates)
    {
        Check(updates.GetCount(out var count));
        for (var i = 0; i < count; i++)
        {
            Check(updates.GetItem(i, out var update));
            try
            {
                Check(update.GetIsDownloaded(out var isDownloaded));
                if (isDownloaded != 0)
                {
                    return true;
                }
            }
            finally
            {
                Release(update);
            }
        }

        return false;
    }

    private static unsafe T Create<T>(Guid id)
        where T : class
    {
        Check(CoCreateInstance(id, 0, InProcess, typeof(T).GUID, out var pointer));
        try
        {
            return UniqueComInterfaceMarshaller<T>.ConvertToManaged(pointer)!;
        }
        finally
        {
            UniqueComInterfaceMarshaller<T>.Free(pointer);
        }
    }

    private static void Check(int result)
    {
        if (result < 0)
        {
            throw new IOException($"Windows Update reported error 0x{result:X8}.", result);
        }
    }

    private static void Release(object? item) => (item as ComObject)?.FinalRelease();

    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static unsafe partial int CoCreateInstance(
        in Guid classId, nint outer, int context, in Guid interfaceId, out void* instance);
}
