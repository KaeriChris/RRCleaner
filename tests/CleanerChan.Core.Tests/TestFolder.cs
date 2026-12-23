using System.Diagnostics;
using CleanerChan.Core.Windows;

namespace CleanerChan.Core.Tests;

/// <summary>A folder of its own for each test, removed afterwards.</summary>
public sealed class TestFolder : IDisposable
{
    private readonly List<string> _junctions = [];

    // Not from %TEMP%, because that may contain a short name such as "LONGNA~1", which targets never do.
    public string Root { get; } = Directory.CreateDirectory(Path.Join(
        UserFolders.OfCurrentUser().LocalAppData, "Temp", $"CleanerChan.Tests.{Guid.NewGuid():N}")).FullName;

    public string PathOf(string relativePath) => Path.Join(Root, relativePath);

    public string AddFolder(string relativePath) => Directory.CreateDirectory(PathOf(relativePath)).FullName;

    public string AddFile(string relativePath, string content = "")
    {
        var path = PathOf(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Creates a junction. Unlike a symbolic link, it needs no special rights.</summary>
    public string AddJunction(string relativePath, string destination)
    {
        var path = PathOf(relativePath);
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", path, destination])
        {
            RedirectStandardOutput = true,
        })!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("mklink failed.");
        }

        _junctions.Add(path);
        return path;
    }

    /// <summary>Everything that is there, relative to the root.</summary>
    public IEnumerable<string> List() => Directory
        .EnumerateFileSystemEntries(Root, "*", SearchOption.AllDirectories)
        .Select(path => Path.GetRelativePath(Root, path))
        .Order(StringComparer.Ordinal);

    public void Dispose()
    {
        // The recursive deletion fails on junctions, because .NET takes them for mounted volumes.
        _junctions.ForEach(Directory.Delete);
        foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(Root, recursive: true);
    }
}

internal sealed class ShiftedTime(TimeSpan offset) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + offset;
}
