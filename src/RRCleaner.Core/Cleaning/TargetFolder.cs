using System.ComponentModel;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Cleaning;

/// <summary>
/// A target folder that passed all checks. It and all folders above it stay open, so none of them can be replaced.
/// </summary>
internal sealed class TargetFolder : IDisposable
{
    private readonly List<OpenItem> _way;

    private TargetFolder(string path, List<OpenItem> way, RestartList restartList)
    {
        RestartList = restartList;
        Path = path;
        _way = way;
    }

    public string Path { get; }

    public OpenItem Folder => _way[^1];

    /// <summary>What must stay in this folder for the next restart (rule B14), as of the time of opening.</summary>
    public RestartList RestartList { get; }

    /// <param name="place">The folder to open. If only one file in it is a target, the caller must keep to that.</param>
    /// <param name="obstacle">Why the target is not allowed or cannot be opened. Null on success.</param>
    /// <returns>Null if there is an obstacle.</returns>
    public static TargetFolder? Open(TargetPlace place, TargetRules rules, out SkippedItem? obstacle)
    {
        var path = place.Folder;
        obstacle = rules.CheckTarget(place) is { } reason ? new SkippedItem(place.Path, reason) : null;
        if (obstacle is not null)
        {
            return null;
        }

        var current = System.IO.Path.GetPathRoot(path)!;
        var names = path[current.Length..].Split('\\');
        var way = new List<OpenItem>();
        TargetFolder? result = null;
        try
        {
            way.Add(OpenItem.OpenDrive(current));
            foreach (var name in names)
            {
                current = System.IO.Path.Join(current, name);
                way.Add(way[^1].OpenFolder(name, forDeletion: false));
                if (way[^1].ReadEntry(out _).IsRedirection)
                {
                    obstacle = new SkippedItem(current, SkipReason.Redirected);
                    return null;
                }
            }

            if (!string.Equals(way[^1].ReadFinalPath(), path, StringComparison.OrdinalIgnoreCase))
            {
                obstacle = new SkippedItem(path, SkipReason.Redirected);
                return null;
            }

            if (way[^1].IsSynced())
            {
                obstacle = new SkippedItem(path, SkipReason.Protected);
                return null;
            }

            if (rules.ReadRestartList()?.For(path) is not { } restartList)
            {
                obstacle = new SkippedItem(path, SkipReason.UnknownRestart);
                return null;
            }

            if (restartList.Covers(path))
            {
                obstacle = new SkippedItem(path, SkipReason.NeededForRestart);
                return null;
            }

            return result = new TargetFolder(path, way, restartList);
        }
        catch (Win32Exception error)
        {
            obstacle = new SkippedItem(current, WindowsErrors.ToReason(error));
            return null;
        }
        finally
        {
            if (result is null)
            {
                Close(way);
            }
        }
    }

    public void Dispose() => Close(_way);

    private static void Close(List<OpenItem> way)
    {
        for (var i = way.Count - 1; i >= 0; i--)
        {
            way[i].Dispose();
        }
    }
}
