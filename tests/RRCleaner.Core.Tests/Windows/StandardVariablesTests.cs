using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using RRCleaner.Core.Windows;
using Xunit;

namespace RRCleaner.Core.Tests.Windows;

public class StandardVariablesTests
{
    // Tells the second process what to find.
    private const string Expected = "RRCLEANER_TEST_FOLDERS";

    [ModuleInitializer]
    internal static void RestoreLikeTheProgram()
    {
        if (Environment.GetEnvironmentVariable(Expected) is not null)
        {
            StandardVariables.Restore();
        }
    }

    // T14: in a process of its own, because Windows remembers the folders.
    [Fact]
    public async Task Folders_do_not_depend_on_the_variables_at_the_start()
    {
        if (Environment.GetEnvironmentVariable(Expected) is { } expected)
        {
            Assert.Equal(expected, Describe());
            return;
        }

        var start = new ProcessStartInfo(
            Path.ChangeExtension(typeof(StandardVariablesTests).Assembly.Location, ".exe"),
            ["-method", $"*.{nameof(Folders_do_not_depend_on_the_variables_at_the_start)}"])
        {
            RedirectStandardOutput = true,
        };
        start.Environment[Expected] = Describe();
        foreach (var name in new[]
        {
            "SystemRoot", "windir", "SystemDrive", "ProgramData", "ALLUSERSPROFILE", "PUBLIC", "USERPROFILE",
            "LOCALAPPDATA", "APPDATA", "HOMEDRIVE", "HOMEPATH", "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "OneDrive",
        })
        {
            start.Environment[name] = @"C:\Elsewhere";
        }

        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.True(process.ExitCode == 0 && output.Contains("Total: 1,", StringComparison.Ordinal), output);
    }

    private static string Describe() => string.Join('|', typeof(KnownFolder)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.FieldType == typeof(Guid))
        .Select(field => $"{field.Name}={KnownFolder.FindPath((Guid)field.GetValue(null)!)}"));
}
