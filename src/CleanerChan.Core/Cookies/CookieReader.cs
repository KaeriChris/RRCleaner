using CleanerChan.Core.Browsers;
using CleanerChan.Core.Windows;

namespace CleanerChan.Core.Cookies;

/// <summary>
/// Lists which sites have stored cookies. Only reads, and never asks for the names or values of cookies.
/// </summary>
public sealed class CookieReader
{
    private readonly BrowserProfileFinder _finder;
    private readonly Func<Browser, bool> _isRunning;

    public CookieReader(UserFolders folders)
        : this(folders, BrowserProcesses.IsRunning)
    {
    }

    internal CookieReader(UserFolders folders, Func<Browser, bool> isRunning)
    {
        _finder = new BrowserProfileFinder(folders);
        _isRunning = isRunning;
    }

    /// <summary>Returns one result for each profile of the browser. Blocks the calling thread.</summary>
    public IReadOnlyList<ProfileCookies> Read(Browser browser, CancellationToken cancellationToken = default)
    {
        var results = new List<ProfileCookies>();
        foreach (var profile in _finder.Find(browser))
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(Read(profile));
        }

        return results;
    }

    private ProfileCookies Read(BrowserProfile profile)
    {
        var (database, query) = profile.Browser == Browser.Firefox
            ? (Path.Join(profile.DataFolder, "cookies.sqlite"), "SELECT host FROM moz_cookies")
            : (Path.Join(profile.DataFolder, "Network", "Cookies"), "SELECT host_key FROM cookies");

        // A database that can be opened does not prove that the browser is closed.
        if (_isRunning(profile.Browser))
        {
            return Failed(CookieProblem.InUse);
        }

        try
        {
            if (!File.Exists(database))
            {
                return new ProfileCookies(profile, []);
            }

            if (Redirection.Find(database) is not null)
            {
                return Failed(CookieProblem.Redirected);
            }

            var before = ReadState(database);
            if (before.HasPendingChanges)
            {
                return Failed(CookieProblem.NotShutDownCleanly);
            }

            // The database is not locked against the browser. Firefox can replace its cookies with an empty database if
            // it cannot open them on start. The check afterwards discards the result instead.
            var hosts = SqliteReader.ReadTexts(database, query);
            if (_isRunning(profile.Browser) || ReadState(database) != before)
            {
                return Failed(CookieProblem.InUse);
            }

            return new ProfileCookies(profile, GroupBySite(hosts), before.Database.Version);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Failed(CookieProblem.Unreadable);
        }

        ProfileCookies Failed(CookieProblem problem) => new(profile, [], Problem: problem);
    }

    private static List<CookieSite> GroupBySite(List<string> hosts) =>
    [
        .. hosts
            .CountBy(host => host, StringComparer.Ordinal)
            .Select(host => new CookieHost(host.Key, host.Value))
            .GroupBy(host => PublicSuffixList.Default.GetSite(host.Host), StringComparer.Ordinal)
            .Select(site => new CookieSite(site.Key, [.. site.OrderBy(host => host.Host, StringComparer.Ordinal)]))
            .OrderBy(site => site.Name, StringComparer.Ordinal),
    ];

    private static DatabaseState ReadState(string database)
    {
        var name = Path.GetFileName(database);
        var files = DirectoryReader.Read(Path.GetDirectoryName(database)!, out _)
            .ToDictionary(file => file.Name, StringComparer.OrdinalIgnoreCase);
        return files.TryGetValue(name, out var file)
            ? new DatabaseState(file, IsInUse("-wal"), IsInUse("-journal"))
            : throw new FileNotFoundException(null, database);

        // SQLite ignores a file that is empty or, for a journal, starts with a zero.
        bool IsInUse(string suffix)
        {
            if (!files.TryGetValue(name + suffix, out var companion) || companion.Size == 0)
            {
                return false;
            }

            using var stream = new FileStream(
                database + suffix, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return stream.ReadByte() > 0;
        }
    }

    /// <summary>What must stay the same while the database is read.</summary>
    private sealed record DatabaseState(DirectoryEntry Database, bool HasWal, bool HasJournal)
    {
        public bool HasPendingChanges => HasWal || HasJournal;
    }
}
