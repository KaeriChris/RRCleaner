namespace RRCleaner.Core.Drivers;

/// <param name="Devices">All devices that are present.</param>
/// <param name="Events">Null if the event log cannot be read.</param>
public sealed record DriverReport(IReadOnlyList<Device> Devices, IReadOnlyList<DriverEvents>? Events)
{
    /// <summary>How far back the event log is searched.</summary>
    public const int Days = 30;

    /// <summary>
    /// Asks Windows about its devices and drivers. This only reads, and needs neither administrator rights nor the
    /// internet.
    /// </summary>
    /// <exception cref="IOException">Windows does not list its devices.</exception>
    public static DriverReport Create()
    {
        var devices = DeviceList.Read(out var graphicsServices);
        return new DriverReport(devices, EventLog.Read(graphicsServices));
    }
}

public enum DriverEventKind
{
    /// <summary>The graphics driver did not respond, so Windows has restarted it.</summary>
    GraphicsRestart,

    /// <summary>The graphics driver has reported an error itself.</summary>
    GraphicsError,

    /// <summary>The processor, the memory or the mainboard has reported an error (WHEA).</summary>
    HardwareError,
}

/// <param name="Count">At least 1.</param>
/// <param name="Latest">In UTC.</param>
public sealed record DriverEvents(DriverEventKind Kind, int Count, DateTime Latest);
