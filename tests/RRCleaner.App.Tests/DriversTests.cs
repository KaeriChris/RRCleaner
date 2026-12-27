using RRCleaner.App.ViewModels;
using RRCleaner.Core.Drivers;
using Xunit;

namespace RRCleaner.App.Tests;

public class DriversTests
{
    private readonly FakeComputer _computer = new();

    /// <summary>Four things that count, a device that is switched off and a virtual one.</summary>
    internal static DriverReport Conspicuous { get; } = new(
        [
            FakeComputer.Graphics,
            FakeComputer.Graphics with { Name = "Microsoft Basic Display Adapter", HasBasicDriver = true },
            new Device("Audio", @"PCI\VEN_1", DeviceKind.BuiltIn, 0, null, false),
            new Device("Netzwerkcontroller", @"PCI\VEN_10EC&DEV_8125", DeviceKind.BuiltIn, 28, null, false),
            new Device(null, @"USB\VID_0000&PID_0002", DeviceKind.Attached, 43, null, false),
            new Device("Bluetooth", @"USB\VID_1&PID_2", DeviceKind.Attached, 22, null, false),
            new Device("Pseudo SCSI Adapter", @"ROOT\SCSIADAPTER", DeviceKind.Virtual, 9, null, false),
        ],
        [new DriverEvents(DriverEventKind.GraphicsRestart, 3, new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc))]);

    [Fact]
    public Task Opening_the_page_checks_at_once() => TestApp.RunAsync(async () =>
    {
        var page = await OpenAsync();

        Assert.True(page.HasReport);
        Assert.Equal("Keine Auffälligkeiten", page.Title);
        var graphics = Assert.Single(page.Graphics);
        Assert.Equal("Treiber 32.0.1.2, vom 3. November 2026, Advanced Micro Devices, Inc.", graphics.Detail);
        Assert.Equal("Windows meldet keinen Fehler.", graphics.Status);
        Assert.Equal("1 Gerät geprüft, kein Fehler", page.BuiltInSummary);
        Assert.False(page.HasEvents || page.HasVirtual || page.IsLogUnreadable || page.HasFailed);
    });

    [Fact]
    public Task Only_real_faults_count() => TestApp.RunAsync(async () =>
    {
        _computer.Drivers = Conspicuous;

        var page = await OpenAsync();

        Assert.Equal("4 Auffälligkeiten", page.Title);
        Assert.Equal([true, false], page.Graphics.Select(row => row.IsConspicuous));
        Assert.Equal("2 Geräte geprüft, 1 mit Fehler", page.BuiltInSummary);
        Assert.Equal("Der Treiber fehlt oder ist nicht fertig eingerichtet (Code 28).", Assert.Single(page.BuiltIn).Status);
        Assert.Equal(["Unbekanntes Gerät", "Bluetooth"], page.Attached.Select(row => row.Name));
        Assert.StartsWith("3-mal in den letzten 30 Tagen, zuletzt am 20. Dezember 2026", Assert.Single(page.Events).Detail, StringComparison.Ordinal);

        var device = Assert.Single(page.Virtual);
        Assert.False(device.IsConspicuous);
        Assert.Null(device.Advice);
    });

    [Fact]
    public Task Says_what_could_not_be_checked() => TestApp.RunAsync(async () =>
    {
        _computer.Drivers = new DriverReport([FakeComputer.Graphics], null);
        var page = await OpenAsync();
        Assert.True(page.IsLogUnreadable);
        Assert.DoesNotContain("Ereignisprotokoll", page.Summary, StringComparison.Ordinal);

        _computer.Drivers = null;
        await page.CheckAsync();
        Assert.True(page.HasFailed);
        Assert.False(page.HasReport || page.IsLogUnreadable);

        _computer.Drivers = new DriverReport([], []);
        await page.CheckAsync();
        Assert.False(page.HasFailed);
        Assert.Equal("1 Auffälligkeit", page.Title);
    });

    internal static async Task WaitAsync(DriversViewModel page)
    {
        while (page.IsChecking)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    private async Task<DriversViewModel> OpenAsync()
    {
        var main = new MainViewModel(_computer);
        main.ShowDrivers.Execute(null);
        Assert.True(main.IsShowingDrivers);
        var page = Assert.IsType<DriversViewModel>(main.Page);
        await WaitAsync(page);
        return page;
    }
}
