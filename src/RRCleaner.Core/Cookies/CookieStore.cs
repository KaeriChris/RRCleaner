using System.Globalization;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Cookies;

/// <summary>Where a browser keeps the cookies of a profile, and in which form.</summary>
/// <param name="Folder">The folder that contains the database.</param>
/// <param name="VersionQuery">Reads the version of the structure.</param>
/// <param name="OldestVersion">The oldest version whose structure is known well enough to change it.</param>
/// <param name="NewestVersion">The newest such version.</param>
/// <param name="Columns">Columns that the table must have. The first one contains the host.</param>
internal sealed record CookieStore(
    string Folder,
    string FileName,
    string Table,
    IReadOnlyList<string> Columns,
    string VersionQuery,
    int OldestVersion,
    int NewestVersion)
{
    public string Database => Path.Join(Folder, FileName);

    public string HostColumn => Columns[0];

    // Versions are documented in Chromium's sqlite_persistent_cookie_store.cc and Firefox's CookiePersistentStorage.cpp.
    // Firefox 140 ESR uses version 15. Later ones only changed the unit of a time and added a column.
    public static CookieStore Of(BrowserProfile profile) => profile.Browser == Browser.Firefox
        ? new CookieStore(
            profile.DataFolder, "cookies.sqlite", "moz_cookies", ["host", "name", "value"], "PRAGMA user_version", 15, 17)
        : new CookieStore(
            Path.Join(profile.DataFolder, "Network"),
            "Cookies",
            "cookies",
            ["host_key", "name", "value", "encrypted_value"],
            "SELECT value FROM meta WHERE key = 'version'",
            24,
            24);

    /// <summary>False if the structure is not one that this program knows.</summary>
    /// <exception cref="SqliteException">The database cannot be read, or something is missing.</exception>
    public bool IsKnown(SqliteDatabase database)
    {
        var columns = database.ReadTexts($"SELECT name FROM pragma_table_info('{Table}')");
        return database.ReadTexts($"SELECT type FROM sqlite_master WHERE name = '{Table}'") is ["table"]
            && Columns.All(columns.Contains)
            && database.ReadTexts(VersionQuery) is [var text]
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            && version >= OldestVersion
            && version <= NewestVersion;
    }
}
