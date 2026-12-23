namespace RRCleaner.Core.Cleaning;

/// <summary>The IDs of all targets that need administrator rights.</summary>
public static class SystemTargets
{
    public const string Temp = "windows.temp";

    /// <summary>Reports about crashes of services and of Windows itself.</summary>
    public const string CrashReports = "windows.crashreports";

    /// <summary>Installation files that Windows Update has left behind.</summary>
    public const string Updates = "windows.updates";

    public static IReadOnlyList<string> All { get; } = [Temp, CrashReports, Updates];
}
