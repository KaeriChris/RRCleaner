using System.ComponentModel;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Cleaning;

/// <summary>Finds out whether another program uses a file or something in a folder. Never changes anything.</summary>
internal static class Usage
{
    /// <summary>
    /// Opens the item and everything in it as if to delete it, each file only for a moment. Does not look behind
    /// redirections.
    /// </summary>
    /// <param name="parent">The folder in which the item is.</param>
    /// <param name="path">Full path of the item.</param>
    /// <param name="allowsReadOnly">See <see cref="OpenItem.CheckUnused"/>.</param>
    /// <returns>
    /// The first item that is in use, or that cannot be checked for another reason. Null if there is none.
    /// </returns>
    /// <exception cref="OperationCanceledException">It was cancelled.</exception>
    public static SkippedItem? Find(
        OpenItem parent, string path, bool isDirectory, bool allowsReadOnly, CancellationToken cancellationToken)
    {
        var open = new Stack<(OpenItem Folder, string Path, Queue<DirectoryEntry> Entries)>();
        var current = path;
        try
        {
            Check(parent, isDirectory);
            while (open.TryPeek(out var folder))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (folder.Entries.TryDequeue(out var entry))
                {
                    current = Path.Join(folder.Path, entry.Name);
                    Check(folder.Folder, entry.IsDirectory);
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
            return new SkippedItem(current, WindowsErrors.ToReason(error));
        }
        catch (Exception error) when (error is IOException or ArgumentException)
        {
            return new SkippedItem(current, SkipReason.Refused);
        }
        finally
        {
            foreach (var (folder, _, _) in open)
            {
                folder.Dispose();
            }
        }

        void Check(OpenItem container, bool isFolder)
        {
            var name = Path.GetFileName(current);
            if (!isFolder)
            {
                container.CheckUnused(name, allowsReadOnly);
                return;
            }

            var entries = new Queue<DirectoryEntry>();
            var folder = container.OpenFolder(name, forDeletion: true);
            open.Push((folder, current, entries));

            // Deleting a redirection does not touch what is behind it.
            if (!folder.ReadEntry(out _).IsRedirection)
            {
                folder.List().ForEach(entries.Enqueue);
            }
        }
    }
}
