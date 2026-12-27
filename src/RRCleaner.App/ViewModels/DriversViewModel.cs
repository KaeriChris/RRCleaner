using RRCleaner.App.Services;
using RRCleaner.Core.Drivers;

namespace RRCleaner.App.ViewModels;

/// <summary>The page that shows whether Windows reports errors of devices and drivers. It changes nothing.</summary>
internal sealed class DriversViewModel : ViewModel
{
    private readonly IComputer _computer;
    private DriverReport? _report;
    private bool _isChecking;

    public DriversViewModel(IComputer computer)
    {
        _computer = computer;
        Check = new Command(CheckAsync);
    }

    public Command Check { get; }

    public bool IsChecking
    {
        get => _isChecking;
        private set => Set(ref _isChecking, value);
    }

    /// <summary>Windows does not list its devices.</summary>
    public bool HasFailed { get; private set; }

    public bool HasReport => _report is not null;

    public string Title => ConspicuousCount == 0
        ? "Keine Auffälligkeiten"
        : Texts.Count(ConspicuousCount, "Auffälligkeit", "Auffälligkeiten");

    public string Summary => (ConspicuousCount, IsLogUnreadable) switch
    {
        (0, false) => $"Windows meldet bei den Geräten keinen Fehler. Auch im Ereignisprotokoll steht in den letzten {DriverReport.Days} Tagen keiner.",
        (0, true) => "Windows meldet bei den Geräten keinen Fehler.",
        _ => "Eine Auffälligkeit heißt nicht, dass etwas kaputt ist. Läuft der PC ohne Probleme, kannst du auch erst einmal abwarten.",
    };

    public bool IsLogUnreadable => _report is { Events: null };

    public IReadOnlyList<DriverRow> Graphics { get; private set; } = [];

    public bool HasGraphics => Graphics.Count > 0;

    public IReadOnlyList<DriverRow> BuiltIn { get; private set; } = [];

    public string BuiltInSummary => Summarize(DeviceKind.BuiltIn);

    public IReadOnlyList<DriverRow> Attached { get; private set; } = [];

    public string AttachedSummary => Summarize(DeviceKind.Attached);

    public IReadOnlyList<DriverRow> Events { get; private set; } = [];

    public bool HasEvents => Events.Count > 0;

    /// <summary>Virtual devices with a problem, which is no reason to worry.</summary>
    public IReadOnlyList<DriverRow> Virtual { get; private set; } = [];

    public bool HasVirtual => Virtual.Count > 0;

    private int ConspicuousCount => _report is null
        ? 0
        : _report.Devices.Count(device => device.IsConspicuous) + (_report.Events?.Count ?? 0) + (HasGraphics ? 0 : 1);

    public async Task CheckAsync()
    {
        if (IsChecking)
        {
            return;
        }

        IsChecking = true;
        try
        {
            _report = await Task.Run(_computer.CheckDrivers);
        }
        catch (IOException)
        {
            _report = null;
        }

        HasFailed = _report is null;
        Graphics = GetRows(DeviceKind.Graphics, _ => true);
        BuiltIn = GetRows(DeviceKind.BuiltIn, device => device.Problem != 0);
        Attached = GetRows(DeviceKind.Attached, device => device.Problem != 0);
        Virtual = GetRows(DeviceKind.Virtual, device => device.Problem != 0);
        Events = [.. (_report?.Events ?? []).Select(Describe)];
        IsChecking = false;
        NotifyAll();
    }

    private static DriverRow Describe(Device device)
    {
        // Two devices can have the same name, and without a driver it often says nothing.
        var detail = device.Kind == DeviceKind.Graphics ? Describe(device.Driver) : $"Kennung: {device.HardwareId}";
        var (status, advice) = device switch
        {
            { Problem: not 0, Kind: DeviceKind.Virtual } => (Texts.DescribeProblem(device.Problem), null),
            { Problem: not 0 } => (Texts.DescribeProblem(device.Problem), Texts.Advise(device.Problem)),
            { HasBasicDriver: true } => (
                "Es läuft nur der einfache Ersatztreiber von Windows.",
                "Installiere den Treiber vom Hersteller der Grafikkarte. Ohne ihn sind Spiele und Videos langsam."),
            _ => ("Windows meldet keinen Fehler.", null),
        };
        return new DriverRow(device.Name ?? "Unbekanntes Gerät", detail, status, advice, device.IsConspicuous);
    }

    private static string Describe(DriverVersion? driver) => driver is null
        ? "Kein Treiber installiert"
        : string.Join(
            ", ",
            new[] { $"Treiber {driver.Version}", driver.Date is { } date ? $"vom {Texts.Date(date)}" : null, driver.Provider }
                .Where(part => part is not null));

    private static DriverRow Describe(DriverEvents events)
    {
        var (title, advice) = events.Kind switch
        {
            DriverEventKind.GraphicsRestart => (
                "Der Grafiktreiber hat nicht mehr reagiert, und Windows hat ihn neu gestartet",
                "Einzelne Aussetzer sind meist harmlos. Häufen sie sich, hilft oft ein anderer Treiber vom Hersteller. Auch Übertaktung oder Hitze können der Grund sein."),
            DriverEventKind.GraphicsError => (
                "Der Grafiktreiber hat Fehler gemeldet",
                "Das ist nur wichtig, wenn das Bild ausfällt oder Spiele abstürzen. Dann hilft oft ein anderer Treiber vom Hersteller."),
            _ => (
                "Windows hat Hardwarefehler aufgezeichnet (WHEA)",
                "Sie kommen von Prozessor, Arbeitsspeicher, Mainboard oder einer Steckkarte. Häufen sie sich oder stürzt der PC ab, nimm zuerst jede Übertaktung zurück, auch die des Arbeitsspeichers."),
        };
        return new DriverRow(
            title,
            $"{events.Count}-mal in den letzten {DriverReport.Days} Tagen, zuletzt am {Texts.Time(events.Latest)}",
            null,
            advice,
            IsConspicuous: true);
    }

    private DriverRow[] GetRows(DeviceKind kind, Func<Device, bool> isShown) =>
    [
        .. from device in _report?.Devices ?? []
           where device.Kind == kind && isShown(device)
           orderby device.IsConspicuous descending, device.Name
           select Describe(device),
    ];

    private string Summarize(DeviceKind kind)
    {
        var devices = _report?.Devices.Where(device => device.Kind == kind).ToList() ?? [];
        var count = Texts.Count(devices.Count, "Gerät", "Geräte");
        var conspicuous = devices.Count(device => device.IsConspicuous);
        return conspicuous == 0 ? $"{count} geprüft, kein Fehler" : $"{count} geprüft, {conspicuous} mit Fehler";
    }
}

/// <param name="Status">Null if the name says it all.</param>
/// <param name="Advice">What helps, or null.</param>
internal sealed record DriverRow(string Name, string Detail, string? Status, string? Advice, bool IsConspicuous);
