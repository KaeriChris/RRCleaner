using System.ComponentModel;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Recycling;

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

            var used = Usage.Find(way.Peek(), path, Directory.Exists(path), allowsReadOnly: true, cancellationToken);
            return used is null or { Reason: SkipReason.InUse } ? used?.Reason : SkipReason.Refused;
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
            foreach (var folder in way)
            {
                folder.Dispose();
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
