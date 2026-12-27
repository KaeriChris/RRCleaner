namespace RRCleaner.Core.Drivers;

public enum DeviceKind
{
    Graphics,

    /// <summary>On the mainboard or plugged into it.</summary>
    BuiltIn,

    /// <summary>Connected through USB or Bluetooth, or a monitor. Some of them are part of the mainboard too.</summary>
    Attached,

    /// <summary>Exists only as software, such as a virtual drive.</summary>
    Virtual,
}

/// <param name="Name">As in the device manager, or null.</param>
/// <param name="HardwareId">The part of the ID that names the model, such as "PCI\VEN_1002&amp;DEV_747E".</param>
/// <param name="Problem">The code from the device manager, or 0.</param>
/// <param name="Driver">Null if there is none.</param>
/// <param name="HasBasicDriver">Windows uses its simple replacement because it has no fitting graphics driver.</param>
public sealed record Device(
    string? Name, string HardwareId, DeviceKind Kind, int Problem, DriverVersion? Driver, bool HasBasicDriver)
{
    // CM_PROB_DISABLED, CM_PROB_HELD_FOR_EJECT
    private static readonly int[] Intended = [22, 47];

    /// <summary>The user or a program has switched it off, which is no fault.</summary>
    public bool IsSwitchedOff => Intended.Contains(Problem);

    /// <summary>Virtual devices do not count, because they say nothing about the hardware or its drivers.</summary>
    public bool IsConspicuous => Kind != DeviceKind.Virtual && (HasBasicDriver || (Problem != 0 && !IsSwitchedOff));
}

/// <param name="Provider">Who has made the driver, or null.</param>
/// <param name="Date">Null if unknown or, as with the drivers of Windows itself, meaningless.</param>
public sealed record DriverVersion(string Version, string? Provider, DateOnly? Date);
