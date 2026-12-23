using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Cookies;

/// <summary>The state of a cookie database and of the files that SQLite keeps next to it.</summary>
/// <param name="HasPendingChanges">The browser did not shut down properly and has to finish its last changes.</param>
/// <param name="IsRedirected">One of the files is a link.</param>
internal sealed record CookieFiles(DirectoryEntry Database, bool HasPendingChanges, bool IsRedirected)
{
    private static readonly string[] Suffixes = ["-wal", "-shm", "-journal"];

    /// <param name="folderContent">Everything in the folder of the database.</param>
    /// <exception cref="IOException">The database does not exist, or a file cannot be read.</exception>
    public static CookieFiles Read(CookieStore store, IEnumerable<DirectoryEntry> folderContent)
    {
        var files = new Dictionary<string, DirectoryEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in folderContent)
        {
            if (!files.TryAdd(file.Name, file))
            {
                throw new IOException("The folder tells upper and lower case apart.");
            }
        }

        if (!files.TryGetValue(store.FileName, out var database))
        {
            throw new FileNotFoundException();
        }

        var companions = Suffixes
            .Select(suffix => files.GetValueOrDefault(store.FileName + suffix)).OfType<DirectoryEntry>().ToList();
        var isRedirected = database.IsRedirection || companions.Exists(file => file.IsRedirection);
        return new CookieFiles(
            database,
            !isRedirected && companions.Exists(file => !file.Name.EndsWith("-shm", StringComparison.OrdinalIgnoreCase)
                && IsPending(Path.Join(store.Folder, file.Name), file)),
            isRedirected);
    }

    // SQLite ignores a file that is empty or, for a journal, starts with a zero.
    private static bool IsPending(string path, DirectoryEntry file)
    {
        if (file.Size == 0)
        {
            return false;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return stream.ReadByte() > 0;
    }
}
