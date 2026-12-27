using System.Runtime.InteropServices;

namespace RRCleaner.Core.Drivers;

/// <summary>Reads the devices from the configuration manager of Windows, which the device manager uses too.</summary>
internal static partial class DeviceList
{
    private const int Success = 0; // CR_SUCCESS
    private const int NoSuchDevice = 0x0D; // CR_NO_SUCH_DEVNODE
    private const int BufferSmall = 0x1A; // CR_BUFFER_SMALL
    private const int OnlyPresent = 0x100; // CM_GETIDLIST_FILTER_PRESENT
    private const int HasProblem = 0x400; // DN_HAS_PROBLEM
    private const int MaxIdLength = 200; // MAX_DEVICE_ID_LEN
    private const int MaxDepth = 64;

    private static readonly Guid GraphicsClass = new("4d36e968-e325-11ce-bfc1-08002be10318");

    // All drivers that come with Windows have this date, no matter how new they are.
    private static readonly DateOnly DateOfWindowsDrivers = new(2006, 6, 21);

    private static readonly Guid DeviceProperties = new("a45c254e-df1c-4efd-8020-67d146a850e0");
    private static readonly Guid DriverProperties = new("a8b865dd-2e3d-4094-ad97-e593a70c75d6");

    private static readonly PropertyKey Name = new(new("b725f130-47ef-101a-a5f1-02608c9eebac"), 10);
    private static readonly PropertyKey CompatibleIds = new(DeviceProperties, 4);
    private static readonly PropertyKey Service = new(DeviceProperties, 6);
    private static readonly PropertyKey ClassId = new(DeviceProperties, 10);
    private static readonly PropertyKey DriverDate = new(DriverProperties, 2);
    private static readonly PropertyKey DriverVersionText = new(DriverProperties, 3);
    private static readonly PropertyKey DriverProvider = new(DriverProperties, 9);

    /// <param name="graphicsServices">The names of the graphics drivers in the event log.</param>
    /// <exception cref="IOException">Windows reports an error.</exception>
    public static IReadOnlyList<Device> Read(out IReadOnlyList<string> graphicsServices)
    {
        var devices = new List<Device>();
        var services = new List<string>();
        foreach (var id in ReadIds())
        {
            // Devices may disappear at any time.
            if (Check(CM_Locate_DevNodeW(out var node, id, 0), NoSuchDevice)
                && Check(CM_Get_DevNode_Status(out var status, out var problem, node, 0), NoSuchDevice))
            {
                var service = ReadText(node, Service);
                var kind = Classify([id, .. ReadParents(node)], IsGraphics(node));
                if (kind == DeviceKind.Graphics && service is not null)
                {
                    services.Add(service);
                }

                devices.Add(new Device(
                    ReadText(node, Name),
                    id[..Math.Max(id.LastIndexOf('\\'), 0)],
                    kind,
                    (status & HasProblem) != 0 ? problem : 0,
                    ReadDriver(node),
                    kind == DeviceKind.Graphics && "BasicDisplay".Equals(service, StringComparison.OrdinalIgnoreCase)));
            }
        }

        graphicsServices = services;
        return devices;
    }

    /// <param name="path">The IDs of the device, its parent and so on. Real hardware is below ACPI.</param>
    internal static DeviceKind Classify(IReadOnlyList<string> path, bool isGraphics)
    {
        var isAttached = false;
        foreach (var id in path)
        {
            if (Starts(id, @"ACPI_HAL\"))
            {
                break;
            }

            if (Starts(id, @"ROOT\") || Starts(id, @"SWD\"))
            {
                return DeviceKind.Virtual;
            }

            isAttached |= (Starts(id, "USB") && !id.Contains(@"\ROOT_", StringComparison.OrdinalIgnoreCase)) || Starts(id, "BTH") || Starts(id, @"DISPLAY\");
        }

        // Also if the path is incomplete. A fault must not get lost among the virtual devices.
        return isGraphics ? DeviceKind.Graphics : isAttached ? DeviceKind.Attached : DeviceKind.BuiltIn;

        static bool Starts(string id, string start) => id.StartsWith(start, StringComparison.OrdinalIgnoreCase);
    }

    private static string[] ReadIds()
    {
        while (true)
        {
            Check(CM_Get_Device_ID_List_SizeW(out var length, null, OnlyPresent));
            var buffer = new char[length];
            if (Check(CM_Get_Device_ID_ListW(null, buffer, length, OnlyPresent), BufferSmall))
            {
                return
                [
                    .. new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries)
                        // The root of the tree is no device.
                        .Where(id => !id.StartsWith(@"HTREE\", StringComparison.OrdinalIgnoreCase)),
                ];
            }
        }
    }

    private static List<string> ReadParents(int node)
    {
        var parents = new List<string>();
        var buffer = new char[MaxIdLength + 1];
        while (parents.Count < MaxDepth && CM_Get_Parent(out node, node, 0) == Success
            && CM_Get_Device_IDW(node, buffer, buffer.Length, 0) == Success)
        {
            parents.Add(new string(buffer, 0, Array.IndexOf(buffer, '\0')));
        }

        return parents;
    }

    private static bool IsGraphics(int node) => Read(node, ClassId) is { Length: 16 } id
        ? new Guid(id) == GraphicsClass

        // Without a driver there is no class, but the hardware tells what it is.
        : ReadText(node, CompatibleIds)?.Contains(@"PCI\CC_03", StringComparison.OrdinalIgnoreCase) == true;

    private static DriverVersion? ReadDriver(int node)
    {
        if (ReadText(node, DriverVersionText) is not { } version)
        {
            return null;
        }

        DateOnly? date = null;
        if (Read(node, DriverDate) is { Length: 8 } bytes
            && BitConverter.ToInt64(bytes) is var time and > 0
            && time <= DateTime.MaxValue.ToFileTimeUtc())
        {
            var day = DateOnly.FromDateTime(DateTime.FromFileTimeUtc(time));
            date = day == DateOfWindowsDrivers ? null : day;
        }

        return new DriverVersion(version, ReadText(node, DriverProvider), date);
    }

    /// <summary>A list becomes a text with a zero character between its parts.</summary>
    private static string? ReadText(int node, PropertyKey key)
    {
        var text = new string(MemoryMarshal.Cast<byte, char>(Read(node, key))).TrimEnd('\0');
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>Returns null if the device does not have the property or Windows does not tell.</summary>
    private static byte[]? Read(int node, PropertyKey key)
    {
        var buffer = new byte[512];
        while (true)
        {
            var size = buffer.Length;
            var result = CM_Get_DevNode_PropertyW(node, key, out _, buffer, ref size, 0);
            if (result == BufferSmall && size > buffer.Length)
            {
                buffer = new byte[size];
                continue;
            }

            return result == Success ? buffer[..size] : null;
        }
    }

    /// <summary>Returns false for the accepted error.</summary>
    private static bool Check(int result, int accepted = Success) => result == Success
        || (result == accepted
            ? false
            : throw new IOException($"The configuration manager of Windows reported error 0x{result:X}."));

    // DEVPROPKEY
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct PropertyKey(Guid Group, int Id);

    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CM_Get_Device_ID_List_SizeW(out int length, string? filter, int flags);

    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CM_Get_Device_ID_ListW(string? filter, [Out] char[] buffer, int length, int flags);

    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CM_Locate_DevNodeW(out int node, string id, int flags);

    [LibraryImport("cfgmgr32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CM_Get_DevNode_Status(out int status, out int problem, int node, int flags);

    [LibraryImport("cfgmgr32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CM_Get_Parent(out int parent, int node, int flags);

    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CM_Get_Device_IDW(int node, [Out] char[] buffer, int length, int flags);

    [LibraryImport("cfgmgr32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CM_Get_DevNode_PropertyW(
        int node, in PropertyKey key, out int type, [Out] byte[] buffer, ref int size, int flags);
}
