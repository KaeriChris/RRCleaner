using RRCleaner.Core.Analysis;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Cookies;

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
        var store = CookieStore.Of(profile);

        // A database that can be opened does not prove that the browser is closed.
        if (_isRunning(profile.Browser))
        {
            return Failed(CookieProblem.InUse);
        }

        try
        {
            if (!File.Exists(store.Database))
            {
                return new ProfileCookies(profile, []);
            }

            if (Redirection.Find(store.Database) is not null)
            {
                return Failed(CookieProblem.Redirected);
            }

            var before = ReadFiles(store);
            if (before.IsRedirected)
            {
                return Failed(CookieProblem.Redirected);
            }

            if (before.HasPendingChanges)
            {
                return Failed(CookieProblem.NotShutDownCleanly);
            }

            // The database is not locked against the browser. Firefox can replace its cookies with an empty database if
            // it cannot open them on start. The check afterwards discards the result instead.
            using var database = SqliteDatabase.OpenImmutable(store.Database);
            var hosts = database.ReadTexts($"SELECT {store.HostColumn} FROM {store.Table}");
            if (_isRunning(profile.Browser) || ReadFiles(store) != before)
            {
                return Failed(CookieProblem.InUse);
            }

            return new ProfileCookies(
                profile,
                GroupBySite(hosts),
                new FoundItem(store.Database, before.Database.Size, IsDirectory: false, before.Database.Version));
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

    private static CookieFiles ReadFiles(CookieStore store) =>
        CookieFiles.Read(store, DirectoryReader.Read(store.Folder, out _));
}
