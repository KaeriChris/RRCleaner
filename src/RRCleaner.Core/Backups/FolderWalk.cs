using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Backups;

/// <summary>Goes through the data of a browser, except for what it can rebuild.</summary>
internal abstract class FolderWalk(CancellationToken cancellationToken)
{
    protected CancellationToken CancellationToken => cancellationToken;

    protected static IEnumerable<DirectoryEntry> List(OpenItem folder, int depth)
    {
        foreach (var entry in folder.List().OrderBy(entry => entry.Name, StringComparer.Ordinal))
        {
            if (entry.IsDirectory && BrowserFolder.IsReplaceable(entry.Name, depth))
            {
                continue;
            }

            // Leaving it out would make the backup incomplete without anybody noticing.
            if (entry.IsRedirection)
            {
                throw new BackupException(BackupProblem.Redirected);
            }

            yield return entry;
        }
    }

    protected static OpenItem OpenFolder(OpenItem parent, string name)
    {
        var folder = parent.OpenFolder(name, forDeletion: false);
        if (!folder.ReadEntry(out _).IsRedirection)
        {
            return folder;
        }

        folder.Dispose();
        throw new BackupException(BackupProblem.Redirected);
    }
}

internal sealed class FolderCounter(CancellationToken cancellationToken) : FolderWalk(cancellationToken)
{
    public int FileCount { get; private set; }

    public long SizeInBytes { get; private set; }

    public void Add(OpenItem folder, int depth)
    {
        foreach (var entry in List(folder, depth))
        {
            CancellationToken.ThrowIfCancellationRequested();
            if (entry.IsDirectory)
            {
                using var child = OpenFolder(folder, entry.Name);
                Add(child, depth + 1);
            }
            else
            {
                // The size in the list of the folder can be outdated.
                using var file = folder.OpenForReading(entry.Name);
                FileCount++;
                SizeInBytes += file.ReadEntry(out _).Size;
            }
        }
    }
}

internal sealed class FolderCopier(BackupWriter writer, Steps steps, CancellationToken cancellationToken)
    : FolderWalk(cancellationToken)
{
    public void Copy(OpenItem folder, int depth)
    {
        foreach (var entry in List(folder, depth))
        {
            if (entry.IsDirectory)
            {
                using var child = OpenFolder(folder, entry.Name);
                writer.EnterFolder(entry.Name);
                Copy(child, depth + 1);
                writer.LeaveFolder();
                continue;
            }

            using var file = folder.OpenForReading(entry.Name);
            var current = file.ReadEntry(out _);
            if (current.IsRedirection)
            {
                throw new BackupException(BackupProblem.Redirected);
            }

            using var content = file.OpenStream(FileAccess.Read);
            steps.Copy(
                content,
                writer.StartFile(entry.Name, current.Version.LastWriteTime, current.Size),
                current.Size,
                CancellationToken);
        }
    }
}

/// <summary>Reads everything and keeps nothing.</summary>
internal sealed class BackupChecker(Steps steps, CancellationToken cancellationToken) : IBackupVisitor
{
    public void EnterFolder(string name)
    {
    }

    public void LeaveFolder()
    {
    }

    public void AddFile(string name, long lastWriteTime, long size, Stream content) =>
        steps.Copy(content, Stream.Null, size, cancellationToken);
}

/// <summary>Writes a backup into a new, empty folder.</summary>
internal sealed class BackupUnpacker(OpenItem target, Steps steps, CancellationToken cancellationToken)
    : IBackupVisitor, IDisposable
{
    private readonly Stack<OpenItem> _folders = new();

    private OpenItem Current => _folders.TryPeek(out var folder) ? folder : target;

    public void EnterFolder(string name) => _folders.Push(Current.CreateFolder(Check(name)));

    public void LeaveFolder() => _folders.Pop().Dispose();

    public void AddFile(string name, long lastWriteTime, long size, Stream content)
    {
        using var file = Current.CreateFile(Check(name));
        using var stream = file.OpenStream(FileAccess.Write);
        steps.Copy(content, stream, size, cancellationToken);

        // Browsers compare the time of some files with a note, for example for extensions.
        file.SetLastWriteTime(lastWriteTime);
    }

    public void Dispose()
    {
        while (_folders.TryPop(out var folder))
        {
            folder.Dispose();
        }
    }

    private static string Check(string name) =>
        OpenItem.IsValidName(name) ? name : throw new InvalidDataException("Not a single name.");
}

/// <summary>Copies streams and reports how much is done.</summary>
/// <param name="start">How many bytes were done before.</param>
/// <param name="total">How many bytes there are.</param>
internal sealed class Steps(IProgress<double>? progress, long start, long total)
{
    private readonly byte[] _buffer = new byte[1 << 17];
    private long _done = start;
    private int _reported = -1;

    /// <exception cref="EndOfStreamException">The source is shorter than expected.</exception>
    public void Copy(Stream source, Stream destination, long size, CancellationToken cancellationToken)
    {
        while (size > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = source.Read(_buffer, 0, (int)Math.Min(size, _buffer.Length));
            if (count == 0)
            {
                throw new EndOfStreamException();
            }

            destination.Write(_buffer, 0, count);
            size -= count;
            _done += count;
            var percent = (int)(100 * _done / Math.Max(total, 1));
            if (percent != _reported)
            {
                _reported = percent;
                progress?.Report(percent / 100.0);
            }
        }
    }
}
