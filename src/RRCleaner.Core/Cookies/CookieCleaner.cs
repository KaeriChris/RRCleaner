using System.ComponentModel;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Exclusions;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Cookies;

/// <summary>
/// The only place that changes data of a browser. The comments name the rules in docs/loeschregeln.md.
/// Never asks for the names or values of cookies (rule D4).
/// </summary>
public sealed class CookieCleaner
{
    private readonly BrowserProfileFinder _finder;
    private readonly Lazy<TargetRules> _rules;
    private readonly Func<Browser, bool> _isRunning;

    internal CookieCleaner(UserFolders folders, Lazy<TargetRules> rules, Func<Browser, bool> isRunning)
    {
        _finder = new BrowserProfileFinder(folders);
        _rules = rules;
        _isRunning = isRunning;
    }

    /// <summary>
    /// How long the database stays protected if the browser was started meanwhile. Firefox moves its cookies away and
    /// starts with none if it finds them locked. While the file is open here, it cannot do that and keeps them.
    /// </summary>
    internal TimeSpan ProtectionTime { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Called when everything is deleted but not yet committed. Only for tests.</summary>
    internal Action? BeforeCommit { get; init; }

    /// <exception cref="InvalidOperationException">
    /// The program has administrator rights. The current user may then be someone else (rule D1).
    /// </exception>
    public static CookieCleaner ForCurrentUser()
    {
        return Environment.IsPrivilegedProcess
            ? throw new InvalidOperationException("Browser data is never changed with administrator rights.")
            : new CookieCleaner(
                UserFolders.OfCurrentUser(), new Lazy<TargetRules>(() => new TargetRules()), BrowserProcesses.IsRunning);
    }

    /// <summary>
    /// Deletes the cookies of the given sites, all of them or none. Those of all other sites stay.
    /// May take a while and blocks the calling thread.
    /// </summary>
    /// <param name="preview">What the user has seen. Nothing is deleted if the cookies have changed since.</param>
    /// <param name="sites">The names of the sites in the preview that the user has confirmed.</param>
    /// <param name="exclusions">Checked again, even if the sites were already filtered.</param>
    public CookieCleaningResult Clean(
        ProfileCookies preview, IReadOnlyCollection<string> sites, IReadOnlyCollection<Exclusion> exclusions)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var confirmed = preview.Sites.Where(site => sites.Contains(site.Name))
            .ToLookup(site => exclusions.Any(exclusion => exclusion.CoversSite(site.Name)));
        var excluded = confirmed[true].Count();
        var hosts = confirmed[false].SelectMany(site => site.Hosts).ToList();
        if (hosts.Count == 0)
        {
            return new CookieCleaningResult(0, 0, excluded);
        }

        // A1: only profiles where the browser really keeps them.
        var store = CookieStore.Of(preview.Profile);
        var isProfile = _finder.Find(preview.Profile.Browser).Any(profile =>
            string.Equals(profile.DataFolder, preview.Profile.DataFolder, StringComparison.OrdinalIgnoreCase));
        if (!isProfile || preview.Database is null)
        {
            return Failed(SkipReason.Missing);
        }

        if (_isRunning(preview.Profile.Browser))
        {
            return Failed(SkipReason.BrowserRunning);
        }

        using var folder = TargetFolder.Open(new TargetPlace(store.Folder), _rules.Value, out var obstacle);
        if (folder is null)
        {
            return Failed(obstacle!.Reason);
        }

        try
        {
            using var file = folder.Folder.OpenShared(store.FileName);
            if (Check(store, folder, file, preview.Database) is { } reason)
            {
                return Failed(reason);
            }

            try
            {
                return Delete(preview.Profile.Browser, store, hosts, out var isClean) is { } failure
                    ? Failed(failure)
                    : new CookieCleaningResult(
                        hosts.Sum(host => host.CookieCount), confirmed[false].Count(), excluded, MayLeaveRemnants: !isClean);
            }
            finally
            {
                // The database is unlocked by now, so a browser that starts later can open it.
                if (_isRunning(preview.Profile.Browser))
                {
                    Thread.Sleep(ProtectionTime);
                }
            }
        }
        catch (Win32Exception error)
        {
            return Failed(WindowsErrors.ToReason(error));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Failed(SkipReason.Unreadable);
        }

        CookieCleaningResult Failed(SkipReason reason) => new(0, 0, excluded, reason);
    }

    /// <summary>Checks the files after they are protected against being replaced (rules B2 to B5).</summary>
    private static SkipReason? Check(CookieStore store, TargetFolder folder, OpenItem file, FoundItem expected)
    {
        var entry = file.ReadEntry(out var linkCount);
        var files = CookieFiles.Read(store, folder.Folder.List());
        if (entry.IsRedirection || files.IsRedirected || linkCount != 1
            || !string.Equals(file.ReadFinalPath(), store.Database, StringComparison.OrdinalIgnoreCase))
        {
            return SkipReason.Redirected;
        }

        if (entry.IsReadOnly)
        {
            return SkipReason.ReadOnly;
        }

        if (folder.RestartList.Covers(store.Database))
        {
            return SkipReason.NeededForRestart;
        }

        return files.HasPendingChanges || entry.Size != expected.SizeInBytes || entry.Version != expected.Version
            ? SkipReason.Changed
            : null;
    }

    /// <summary>Follows rule D9.</summary>
    /// <param name="isClean">True if no remnants of the deleted cookies are left in the files.</param>
    /// <returns>Null if the cookies are deleted, or why nothing has changed.</returns>
    private SkipReason? Delete(Browser browser, CookieStore store, List<CookieHost> hosts, out bool isClean)
    {
        isClean = false;
        try
        {
            using var database = SqliteDatabase.OpenForChanges(store.Database);

            var usesWal = Prepare(database);
            if (usesWal is null)
            {
                return SkipReason.Unreadable;
            }

            // Leaving this method before the COMMIT takes everything back.
            database.Execute("BEGIN EXCLUSIVE");
            if (_isRunning(browser))
            {
                return SkipReason.BrowserRunning;
            }

            if (!store.IsKnown(database))
            {
                return SkipReason.UnknownFormat;
            }

            foreach (var host in hosts)
            {
                // D6: exactly this host. Also counts what a trigger or a foreign key might change.
                var before = database.CountChanges();
                database.Execute(
                    $"DELETE FROM {store.Table} WHERE {store.HostColumn} = ?1 COLLATE BINARY", host.Host);
                if (database.CountChanges() - before != host.CookieCount)
                {
                    return SkipReason.Changed;
                }
            }

            if (database.ReadTexts("PRAGMA integrity_check") is not ["ok"]
                || database.ReadTexts("PRAGMA foreign_key_check").Count > 0)
            {
                return SkipReason.Unreadable;
            }

            BeforeCommit?.Invoke();
            if (_isRunning(browser))
            {
                return SkipReason.BrowserRunning;
            }

            database.Execute("COMMIT");
            isClean = RemoveRemnants(database, usesWal.Value);
            return null;
        }
        catch (SqliteException error)
        {
            return error.IsLocked ? SkipReason.InUse : SkipReason.Unreadable;
        }
    }

    /// <summary>Changes the settings that must be in place before the transaction.</summary>
    /// <returns>Whether the database uses a WAL file, or null if SQLite did not accept a setting.</returns>
    private static bool? Prepare(SqliteDatabase database)
    {
        // SQLite does not report an error if it keeps the old value, so each one is read again.
        // The first keeps the database locked until it is closed, also between the steps and for readers of a WAL file.
        database.Execute("PRAGMA locking_mode = EXCLUSIVE");
        database.Execute("PRAGMA foreign_keys = ON");
        database.Execute("PRAGMA temp_store = MEMORY");
        if (database.ReadTexts("PRAGMA locking_mode") is not ["exclusive"]
            || database.ReadTexts("PRAGMA foreign_keys") is not ["1"]
            || database.ReadTexts("PRAGMA temp_store") is not ["2"]
            || !CanKeepTemporaryDataInMemory(database))
        {
            return null;
        }

        if (database.ReadTexts("PRAGMA journal_mode") is ["wal"])
        {
            return true;
        }

        // The default would leave the old content in the journal as long as the database is locked.
        return database.ReadTexts("PRAGMA journal_mode = TRUNCATE") is ["truncate"] ? false : null;
    }

    /// <summary>
    /// A library built with this option ignores the setting. VACUUM would then write a copy of all cookies into the
    /// temp folder, which rule D5 forbids.
    /// </summary>
    internal static bool CanKeepTemporaryDataInMemory(SqliteDatabase database) =>
        !database.ReadTexts("PRAGMA compile_options").Contains("TEMP_STORE=0");

    /// <summary>Until then, the deleted values can still be read in the files.</summary>
    private static bool RemoveRemnants(SqliteDatabase database, bool usesWal)
    {
        try
        {
            database.Execute("VACUUM");

            // Returns "0" if nobody was in the way.
            return !usesWal || database.ReadTexts("PRAGMA wal_checkpoint(TRUNCATE)") is ["0"];
        }
        catch (SqliteException)
        {
            return false;
        }
    }
}

/// <summary>Counts only what was really deleted.</summary>
/// <param name="ExcludedSites">How many of the given sites stayed because of an exclusion.</param>
/// <param name="Obstacle">Why nothing was deleted, or null if everything else was.</param>
/// <param name="MayLeaveRemnants">
/// The browser no longer has the cookies, but their old values could still be read in its files.
/// </param>
public sealed record CookieCleaningResult(
    int DeletedCookies, int DeletedSites, int ExcludedSites, SkipReason? Obstacle = null, bool MayLeaveRemnants = false);
