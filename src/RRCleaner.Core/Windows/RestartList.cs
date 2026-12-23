using System.Security;
using Microsoft.Win32;
using RRCleaner.Core.Cleaning;

namespace RRCleaner.Core.Windows;

/// <summary>
/// The files and folders that Windows will move, replace or delete at the next restart (rule B14). Installers put them
/// there, and without them an installation stays incomplete. This class only reads the list.
/// </summary>
internal sealed class RestartList
{
    private const string Key = @"SYSTEM\CurrentControlSet\Control\Session Manager";
    private const string PathStart = @"\??\";

    private static readonly string[] Values = ["PendingFileRenameOperations", "PendingFileRenameOperations2"];

    private readonly HashSet<string> _paths;

    private RestartList(IEnumerable<string> paths) => _paths = new(paths, StringComparer.OrdinalIgnoreCase);

    public static RestartList Empty { get; } = new([]);

    /// <summary>Returns null if the list cannot be read or understood.</summary>
    public static RestartList? Read()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(Key);
            if (key is null)
            {
                return null;
            }

            var entries = new List<string>();
            foreach (var name in Values)
            {
                switch (key.GetValue(name))
                {
                    case null:
                        break;
                    case string[] texts:
                        entries.AddRange(texts);
                        break;
                    default:
                        return null;
                }
            }

            return Parse(entries);
        }
        catch (Exception error) when (error is IOException or SecurityException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <param name="entries">
    /// Pairs of a source and a destination. The destination is empty if Windows will delete the source.
    /// Both stay in any case, so it does not matter which is which.
    /// </param>
    /// <returns>Null if an entry cannot be understood.</returns>
    public static RestartList? Parse(IEnumerable<string> entries)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries.Where(entry => entry.Length > 0))
        {
            if (ToPath(entry) is not { } path)
            {
                return null;
            }

            paths.Add(path);
            paths.Add(Resolve(path));
        }

        return new RestartList(paths);
    }

    /// <summary>Only what matters for this folder. That keeps the checks of its content fast.</summary>
    public RestartList For(string folder) =>
        new(_paths.Where(path => TargetRules.IsWithin(path, folder) || TargetRules.IsWithin(folder, path)));

    /// <summary>True if the file or folder is on the list or in a folder that is.</summary>
    public bool Covers(string path) => _paths.Any(listed => TargetRules.IsWithin(path, listed));

    /// <summary>True if something on the list is in the folder. It may not exist yet.</summary>
    public bool NeedsFolder(string folder) => _paths.Any(listed => TargetRules.IsWithin(listed, folder));

    private static string? ToPath(string entry)
    {
        // Before the path can be "*" with a digit, and "!" if Windows may replace the destination.
        var start = entry.IndexOf(PathStart, StringComparison.Ordinal);
        if (start < 0 || entry[..start].Any(sign => sign != '!' && sign != '*' && !char.IsAsciiDigit(sign)))
        {
            return null;
        }

        var path = entry[(start + PathStart.Length)..];
        if (path is not [>= 'A' and <= 'Z' or >= 'a' and <= 'z', ':', '\\', ..])
        {
            return null;
        }

        var names = path[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return names.All(OpenItem.IsValidName) ? path[..3] + string.Join('\\', names) : null;
    }

    /// <summary>Replaces short names such as "LONGNA~1" as far as the path exists.</summary>
    private static string Resolve(string path)
    {
        var rest = "";
        for (var existing = path; existing is not null; existing = Path.GetDirectoryName(existing))
        {
            if (OpenItem.FindFinalPath(existing) is { } final)
            {
                return rest.Length == 0 ? final : Path.Join(final, rest);
            }

            rest = Path.Join(Path.GetFileName(existing), rest);
        }

        return path;
    }
}
