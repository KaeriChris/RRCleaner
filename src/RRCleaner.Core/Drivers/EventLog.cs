using System.Runtime.InteropServices;

namespace RRCleaner.Core.Drivers;

/// <summary>Searches the system log of Windows for errors of the graphics driver and the hardware.</summary>
internal static partial class EventLog
{
    private const string Log = "System";
    private const int NewestFirst = 0x201; // EvtQueryChannelPath, EvtQueryReverseDirection
    private const int NoMoreItems = 259; // ERROR_NO_MORE_ITEMS
    private const int BatchSize = 64;
    private const int Timeout = 10_000;

    // The drivers of NVIDIA and AMD can use another name in the log than for their service.
    private static readonly string[] GraphicsSources = ["nvlddmkm", "amdkmdag", "amdwddmg"];

    /// <param name="graphicsServices">The services of the graphics drivers in use.</param>
    /// <returns>Null if the log cannot be read.</returns>
    public static IReadOnlyList<DriverEvents>? Read(IEnumerable<string> graphicsServices)
    {
        try
        {
            return
            [
                .. from search in new[]
                   {
                       Find(DriverEventKind.GraphicsRestart, "Provider[@Name='Display'] and EventID=4101"),
                       Find(DriverEventKind.GraphicsError, GetGraphicsCondition(graphicsServices)),
                       Find(DriverEventKind.HardwareError, "Provider[@Name='Microsoft-Windows-WHEA-Logger'] and Level>=1 and Level<=3"),
                   }
                   where search is not null
                   select search,
            ];
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Only critical events and errors.</summary>
    internal static string GetGraphicsCondition(IEnumerable<string> services)
    {
        // The names become part of a query, so anything unusual is left out.
        var names = GraphicsSources.Concat(services.Where(name => name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')))
            .Distinct(StringComparer.OrdinalIgnoreCase).Select(name => $"@Name='{name}'");
        return $"Provider[{string.Join(" or ", names)}] and Level>=1 and Level<=2";
    }

    /// <summary>Returns null if there is nothing.</summary>
    /// <param name="condition">For the system part of an event, in the XPath of the event log.</param>
    /// <exception cref="IOException">The log cannot be read.</exception>
    internal static DriverEvents? Find(DriverEventKind kind, string condition, int days = DriverReport.Days)
    {
        var age = (long)TimeSpan.FromDays(days).TotalMilliseconds;
        using var query = EvtQuery(
            0, Log, $"*[System[{condition} and TimeCreated[timediff(@SystemTime) <= {age}]]]", NewestFirst);
        if (query.IsInvalid)
        {
            throw CreateError();
        }

        var events = new nint[BatchSize];
        DateTime? latest = null;
        var count = 0;
        while (EvtNext(query, events.Length, events, Timeout, 0, out var returned))
        {
            try
            {
                latest ??= ReadTime(events[0]);
                count += returned;
            }
            finally
            {
                foreach (var item in events.AsSpan(0, returned))
                {
                    _ = EvtClose(item);
                }
            }
        }

        return Marshal.GetLastPInvokeError() != NoMoreItems ? throw CreateError()
            : latest is null ? null
            : new DriverEvents(kind, count, latest.Value);
    }

    private static DateTime ReadTime(nint item)
    {
        using var context = EvtCreateRenderContext(1, ["Event/System/TimeCreated/@SystemTime"], 0);
        return !context.IsInvalid && EvtRender(context, item, 0, Marshal.SizeOf<Variant>(), out var value, out _, out _)
            ? DateTime.FromFileTimeUtc(value.Value)
            : throw CreateError();
    }

    private static IOException CreateError() =>
        new($"The event log reported error {Marshal.GetLastPInvokeError()}.");

    // EVT_VARIANT. The value is a FILETIME here.
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Variant(long Value, int Count, int Type);

    private sealed class EventHandle() : SafeHandle(0, ownsHandle: true)
    {
        public override bool IsInvalid => handle == 0;

        protected override bool ReleaseHandle() => EvtClose(handle);
    }

    [LibraryImport("wevtapi.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial EventHandle EvtQuery(nint session, string path, string query, int flags);

    [LibraryImport("wevtapi.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EvtNext(
        EventHandle query, int size, [Out] nint[] events, int timeout, int flags, out int returned);

    [LibraryImport("wevtapi.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial EventHandle EvtCreateRenderContext(int count, string[] paths, int flags);

    [LibraryImport("wevtapi.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EvtRender(
        EventHandle context, nint item, int flags, int size, out Variant value, out int used, out int count);

    [LibraryImport("wevtapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EvtClose(nint item);
}
