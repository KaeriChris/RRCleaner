using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Tests;

/// <summary>A folder of its own for each test, removed afterwards.</summary>
public sealed class TestFolder : IDisposable
{
    private readonly List<string> _junctions = [];

    // Not from %TEMP%, because that may contain a short name such as "LONGNA~1", which targets never do.
    public string Root { get; } = Directory.CreateDirectory(Path.Join(
        UserFolders.OfCurrentUser().LocalAppData, "Temp", $"RRCleaner.Tests.{Guid.NewGuid():N}")).FullName;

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

    /// <summary>Nobody can list the folder until the result is disposed.</summary>
    public IDisposable Lock(string relativePath)
    {
        var folder = new DirectoryInfo(PathOf(relativePath));
        var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        var rule = new FileSystemAccessRule(everyone, FileSystemRights.ListDirectory, AccessControlType.Deny);
        Change(access => access.AddAccessRule(rule));
        return new Restorer(() => Change(access => access.RemoveAccessRule(rule)));

        void Change(Action<DirectorySecurity> change)
        {
            var access = folder.GetAccessControl();
            change(access);
            folder.SetAccessControl(access);
        }
    }

    /// <summary>Everything that is there, relative to the root.</summary>
    public IEnumerable<string> List() => Directory
        .EnumerateFileSystemEntries(Root, "*", SearchOption.AllDirectories)
        .Select(path => Path.GetRelativePath(Root, path))
        .Order(StringComparer.Ordinal);

    public void Dispose()
    {
        // The recursive deletion fails on junctions, because .NET takes them for mounted volumes.
        _junctions.Where(Directory.Exists).ToList().ForEach(Directory.Delete);
        foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(Root, recursive: true);
    }
}

internal sealed class Restorer(Action restore) : IDisposable
{
    public void Dispose() => restore();
}

internal sealed class ShiftedTime(TimeSpan offset) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + offset;
}
