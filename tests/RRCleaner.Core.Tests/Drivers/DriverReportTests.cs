using RRCleaner.Core.Drivers;
using Xunit;

namespace RRCleaner.Core.Tests.Drivers;

public class DriverReportTests
{
    private const string Pci = @"PCI\VEN_1022&DEV_1\3&1";
    private const string Acpi = @"ACPI\PNP0A08\0";
    private const string Hal = @"ACPI_HAL\PNP0C08\0";
    private const string HalRoot = @"ROOT\ACPI_HAL\0000";
    private const string Hub = @"USB\ROOT_HUB30\4&1";

    [Theory]
    [InlineData(DeviceKind.BuiltIn, Pci, Acpi, Hal, HalRoot)]
    [InlineData(DeviceKind.BuiltIn, Hub, Pci, Acpi, Hal, HalRoot)]
    [InlineData(DeviceKind.BuiltIn, @"HDAUDIO\FUNC_01\4&1", Pci, Acpi, Hal, HalRoot)]
    [InlineData(DeviceKind.BuiltIn, Pci)]
    [InlineData(DeviceKind.Attached, @"USB\VID_1&PID_2\5&1", Hub, Pci, Acpi, Hal, HalRoot)]
    [InlineData(DeviceKind.Attached, @"HID\VID_1&PID_2\6&1", @"USB\VID_1&PID_2\5&1", Hub, Pci, Acpi, Hal, HalRoot)]
    [InlineData(DeviceKind.Attached, @"DISPLAY\ABC1234\5&1", Pci, Acpi, Hal, HalRoot)]
    [InlineData(DeviceKind.Virtual, @"ROOT\SCSIADAPTER\0000", @"HTREE\ROOT\0")]
    [InlineData(DeviceKind.Virtual, @"SCSI\CDROM&VEN_X\1&1", @"ROOT\SCSIADAPTER\0000", @"HTREE\ROOT\0")]
    [InlineData(DeviceKind.Virtual, @"SWD\MMDEVAPI\{0}", @"HDAUDIO\FUNC_01\4&1", Pci, Acpi, Hal, HalRoot)]
    public void Tells_real_devices_from_virtual_ones(DeviceKind expected, params string[] path) =>
        Assert.Equal(expected, DeviceList.Classify(path, isGraphics: false));

    [Fact]
    public void A_virtual_screen_is_no_graphics_card()
    {
        Assert.Equal(DeviceKind.Graphics, DeviceList.Classify([Pci, Acpi, Hal, HalRoot], isGraphics: true));
        Assert.Equal(DeviceKind.Virtual, DeviceList.Classify([@"ROOT\DISPLAY\0000", @"HTREE\ROOT\0"], isGraphics: true));
    }

    [Theory]
    [InlineData(DeviceKind.BuiltIn, 28, true)]
    [InlineData(DeviceKind.BuiltIn, 0, false)]
    [InlineData(DeviceKind.BuiltIn, 22, false)]
    [InlineData(DeviceKind.Virtual, 9, false)]
    public void Only_faults_of_real_devices_are_conspicuous(DeviceKind kind, int problem, bool expected) =>
        Assert.Equal(expected, new Device("x", "x", kind, problem, null, false).IsConspicuous);

    [Fact]
    public void Unusual_names_do_not_get_into_the_query()
    {
        var condition = EventLog.GetGraphicsCondition(["igfxn", "NVLDDMKM", "x' or @Name='y"]);

        Assert.Contains("@Name='igfxn'", condition, StringComparison.Ordinal);
        Assert.DoesNotContain("NVLDDMKM", condition, StringComparison.Ordinal);
        Assert.DoesNotContain("'y'", condition, StringComparison.Ordinal);
    }

    /// <summary>Asks the real Windows. What it answers depends on the computer.</summary>
    [Fact]
    public void Reads_devices_and_events()
    {
        var report = DriverReport.Create();

        Assert.NotNull(report.Events);
        Assert.Contains(report.Devices, device => device.Kind == DeviceKind.BuiltIn);
        Assert.Contains(report.Devices, device => device.Kind == DeviceKind.Virtual);
        Assert.Contains(report.Devices, device => device is { Name: not null, Driver: { Provider: not null } });
        Assert.DoesNotContain(report.Devices, device => device.HardwareId.Length == 0);
    }

    [Fact]
    public void Counts_events_of_the_real_log()
    {
        // Every start of Windows writes this one.
        var events = EventLog.Find(DriverEventKind.HardwareError, "Provider[@Name='EventLog'] and EventID=6005", days: 36500);

        Assert.NotNull(events);
        Assert.True(events.Count > 0);
        Assert.InRange(events.Latest, new DateTime(2020, 1, 1), DateTime.UtcNow.AddMinutes(1));
        Assert.Throws<IOException>(() => EventLog.Find(DriverEventKind.HardwareError, "this is no query"));
    }
}
