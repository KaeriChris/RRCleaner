using System.ComponentModel;
using CleanerChan.Core.Analysis;
using CleanerChan.Core.Cleaning;
using CleanerChan.Core.Windows;

namespace CleanerChan.Core.Recycling;

/// <summary>Looks at what lies on the disk for an entry of the recycle bin. Never changes anything.</summary>
internal static class StoredItem
{
    /// <summary>
    /// Finds out whether Windows could delete the item, including everything in a folder. Otherwise Windows would show
    /// a window of its own and leave files behind.
    /// </summary>
    /// <returns>Null if nothing is open in another program.</returns>
    public static SkipReason? FindObstacle(string path, CancellationToken cancellationToken)
    {
        var way = new Stack<OpenItem>();
        var open = new Stack<(OpenItem Folder, Queue<DirectoryEntry> Entries)>();
        try
        {
            way.Push(OpenItem.OpenDrive(path[..3]));
            var names = path[3..].Split('\\');
            foreach (var name in names[..^1])
            {
                way.Push(way.Peek().OpenFolder(name, forDeletion: false));
                if (way.Peek().ReadEntry(out _).IsRedirection)
                {
                    return SkipReason.Refused;
                }
            }

            Check(way.Peek(), names[^1], Directory.Exists(path));
            while (open.TryPeek(out var current))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (current.Entries.TryDequeue(out var entry))
                {
                    Check(current.Folder, entry.Name, entry.IsDirectory);
                }
                else
                {
                    open.Pop().Folder.Dispose();
                }
            }

            return null;
        }
        catch (Win32Exception error)
        {
            return WindowsErrors.ToReason(error) == SkipReason.InUse ? SkipReason.InUse : SkipReason.Refused;
        }
        catch (Exception error) when (error is IOException or ArgumentException)
        {
            return SkipReason.Refused;
        }
        finally
        {
            foreach (var (folder, _) in open)
            {
                folder.Dispose();
            }

            foreach (var folder in way)
            {
                folder.Dispose();
            }
        }

        void Check(OpenItem parent, string name, bool isDirectory)
        {
            if (!isDirectory)
            {
                parent.CheckUnused(name);
                return;
            }

            var folder = parent.OpenFolder(name, forDeletion: true);
            open.Push((folder, []));

            // Windows deletes a redirection itself and not what is behind it.
            if (!folder.ReadEntry(out _).IsRedirection)
            {
                open.Pop();
                open.Push((folder, new Queue<DirectoryEntry>(folder.List())));
            }
        }
    }

    /// <summary>In doubt, the item counts as still there.</summary>
    public static bool Exists(string path)
    {
        try
        {
            File.GetAttributes(@"\\?\" + path);
            return true;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
