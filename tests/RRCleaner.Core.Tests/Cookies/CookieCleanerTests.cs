using System.Text;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Cookies;
using RRCleaner.Core.Exclusions;
using RRCleaner.Core.Windows;
using Xunit;

namespace RRCleaner.Core.Tests.Cookies;

/// <summary>Covers T19 to T23 and T26 in docs/loeschregeln.md, as far as they concern cookies.</summary>
public sealed class CookieCleanerTests : IDisposable
{
    private const string SecretStart = "geheim-";

    // The preview puts the first two and the last one together.
    private static readonly string[] Hosts =
        [".amazon.de", "www.amazon.de", "notamazon.de", "amazon.de.example.com", "amazon.co.uk", "AMAZON.de"];

    private readonly TestFolder _folder = new();

    public static TheoryData<Browser> Browsers => [.. Enum.GetValues<Browser>()];

    public static TheoryData<Browser> BothFormats => [Browser.Chrome, Browser.Firefox];

    public void Dispose() => _folder.Dispose();

    [Theory]
    [MemberData(nameof(Browsers))]
    public void Deletes_only_the_confirmed_sites(Browser browser)
    {
        Create(browser);
        var preview = Read(browser);
        var others = preview.Sites.Where(site => site.Name != "amazon.de").ToList();

        var result = CreateCleaner().Clean(preview, ["amazon.de"], []);

        Assert.Equal(new CookieCleaningResult(6, 1, 0), result);
        Assert.Equal(
            others.SelectMany(site => site.Hosts), Read(browser).Sites.SelectMany(site => site.Hosts));
    }

    [Theory]
    [MemberData(nameof(BothFormats))]
    public void Deletes_all_sites(Browser browser)
    {
        Create(browser);
        var preview = Read(browser);

        var result = CreateCleaner().Clean(preview, [.. preview.Sites.Select(site => site.Name)], []);

        Assert.Equal(new CookieCleaningResult(12, preview.Sites.Count, 0), result);
        Assert.Empty(Read(browser).Sites);
    }

    [Fact]
    public void Sites_that_are_not_in_the_preview_are_ignored()
    {
        Create(Browser.Chrome);

        Assert.Equal(new CookieCleaningResult(0, 0, 0), CreateCleaner().Clean(Read(Browser.Chrome), ["example"], []));
    }

    [Fact]
    public void Excluded_sites_stay()
    {
        Create(Browser.Chrome);

        var result = CreateCleaner().Clean(
            Read(Browser.Chrome), ["amazon.de", "notamazon.de"], [Exclusion.ForSite("amazon.de")]);

        Assert.Equal(new CookieCleaningResult(2, 1, 1), result);
        Assert.Contains(Read(Browser.Chrome).Sites, site => site.Name == "amazon.de");
    }

    [Theory]
    [MemberData(nameof(BothFormats))]
    public void Deleted_values_are_nowhere_to_be_found(Browser browser)
    {
        Create(browser);
        var temp = Path.GetDirectoryName(_folder.Root)!;
        var before = Directory.GetFiles(temp).ToHashSet();
        Assert.Contains(Directory.GetFiles(GetFolder(browser)), file => Contains(file, "amazon.de"));

        CreateCleaner().Clean(Read(browser), ["amazon.de"], []);

        var files = Directory.GetFiles(_folder.Root, "*", SearchOption.AllDirectories);
        Assert.Contains(files, file => Contains(file, "notamazon.de"));
        Assert.All(files.Concat(Directory.GetFiles(temp).Except(before)), file =>
        {
            Assert.False(Contains(file, ".amazon.de"));
            Assert.False(Contains(file, "www.amazon.de"));
            Assert.False(Contains(file, "AMAZON.de"));
        });

        // The program made no copy either.
        Assert.Equal([], files.Select(file => Path.GetFileName(file)).Except(
            ["Preferences", "prefs.js", "Cookies", "Cookies-journal", "cookies.sqlite", "cookies.sqlite-wal", "cookies.sqlite-shm"]));

        static bool Contains(string file, string host)
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var content = new byte[stream.Length];
            stream.ReadExactly(content);
            return content.AsSpan().IndexOf(Encoding.UTF8.GetBytes(SecretStart + host)) >= 0;
        }
    }

    [Fact]
    public void Windows_can_keep_temporary_data_in_memory()
    {
        Create(Browser.Chrome);
        using var database = SqliteDatabase.OpenImmutable(GetDatabase(Browser.Chrome));

        Assert.NotEmpty(database.ReadTexts("PRAGMA compile_options"));
        Assert.True(CookieCleaner.CanKeepTemporaryDataInMemory(database));
    }

    // T20
    [Theory]
    [InlineData(1)] // The browser already runs.
    [InlineData(2)] // It starts while the database is being locked.
    [InlineData(3)] // It starts during the deletion.
    public void Nothing_changes_if_the_browser_runs(int firstCall)
    {
        foreach (var browser in new[] { Browser.Chrome, Browser.Firefox })
        {
            Create(browser);
            var preview = Read(browser);
            var calls = 0;

            AssertUnchanged(browser, SkipReason.BrowserRunning, () => CreateCleaner(_ => ++calls >= firstCall)
                .Clean(preview, ["amazon.de"], []));
        }
    }

    // T20
    [Theory]
    [MemberData(nameof(BothFormats))]
    public void Nothing_changes_if_the_database_is_locked(Browser browser)
    {
        Create(browser);
        var preview = Read(browser);
        using var other = new TestDatabase(GetDatabase(browser));
        other.Execute("BEGIN EXCLUSIVE");

        var result = CreateCleaner().Clean(preview, ["amazon.de"], []);

        Assert.Equal(new CookieCleaningResult(0, 0, 0, SkipReason.InUse), result);
        other.Execute("ROLLBACK");
    }

    // T21
    [Theory]
    [InlineData(Browser.Chrome, "UPDATE meta SET value = '25'")]
    [InlineData(Browser.Chrome, "UPDATE meta SET value = '23'")]
    [InlineData(Browser.Chrome, "UPDATE meta SET value = 'x'")]
    [InlineData(Browser.Chrome, "DELETE FROM meta")]
    [InlineData(Browser.Chrome, "ALTER TABLE cookies RENAME COLUMN encrypted_value TO secret")]
    [InlineData(Browser.Chrome, "ALTER TABLE cookies RENAME TO c; CREATE VIEW cookies AS SELECT * FROM c")]
    [InlineData(Browser.Firefox, "PRAGMA user_version = 18")]
    [InlineData(Browser.Firefox, "PRAGMA user_version = 14")]
    [InlineData(Browser.Firefox, "ALTER TABLE moz_cookies RENAME COLUMN value TO secret")]
    public void Nothing_changes_in_an_unknown_format(Browser browser, string change)
    {
        Create(browser);
        TestDatabase.Create(GetDatabase(browser), change);
        var preview = Read(browser);

        AssertUnchanged(browser, SkipReason.UnknownFormat, () => CreateCleaner().Clean(preview, ["amazon.de"], []));
    }

    // T21
    [Theory]
    [MemberData(nameof(BothFormats))]
    public void Nothing_changes_in_a_damaged_database(Browser browser)
    {
        Create(browser);
        var table = browser == Browser.Firefox ? "moz_cookies" : "cookies";
        TestDatabase.Create(GetDatabase(browser), $"CREATE INDEX by_name ON {table} (name)");
        int page;
        using (var database = SqliteDatabase.OpenImmutable(GetDatabase(browser)))
        {
            page = int.Parse(
                Assert.Single(database.ReadTexts("SELECT rootpage FROM sqlite_master WHERE name = 'by_name'")), null);
        }

        // Reading the hosts does not need the index, so the preview still works.
        using (var stream = File.OpenWrite(GetDatabase(browser)))
        {
            stream.Position = (page - 1) * 4096;
            stream.Write(new byte[4096]);
        }

        var preview = Read(browser);
        Assert.Null(preview.Problem);

        AssertUnchanged(browser, SkipReason.Unreadable, () => CreateCleaner().Clean(preview, ["amazon.de"], []));
    }

    [Fact]
    public void Nothing_changes_if_a_trigger_would_change_more()
    {
        Create(Browser.Chrome);
        TestDatabase.Create(
            GetDatabase(Browser.Chrome),
            "CREATE TRIGGER more AFTER DELETE ON cookies BEGIN DELETE FROM meta; END");
        var preview = Read(Browser.Chrome);

        AssertUnchanged(
            Browser.Chrome, SkipReason.Changed, () => CreateCleaner().Clean(preview, ["amazon.de"], []));
    }

    // T22
    [Theory]
    [MemberData(nameof(BothFormats))]
    public void All_cookies_survive_an_error_before_the_end(Browser browser)
    {
        Create(browser);
        var before = Read(browser).Sites.SelectMany(site => site.Hosts).ToList();
        var copy = _folder.AddFolder("Copy");
        var cleaner = CreateCleaner(beforeCommit: () =>
        {
            // The files as they would be left behind if the computer lost power right now.
            foreach (var file in Directory.GetFiles(GetFolder(browser), "*ookies*"))
            {
                using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var destination = File.Create(Path.Join(copy, Path.GetFileName(file)));
                source.CopyTo(destination);
            }

            throw new InvalidOperationException("Test");
        });

        Assert.Throws<InvalidOperationException>(() => cleaner.Clean(Read(browser), ["amazon.de"], []));

        Assert.Equal(before, Read(browser).Sites.SelectMany(site => site.Hosts));
        var store = CookieStore.Of(GetProfile(browser));
        using var database = SqliteDatabase.OpenForChanges(Path.Join(copy, store.FileName));
        Assert.Equal(["ok"], database.ReadTexts("PRAGMA integrity_check"));
        Assert.Equal(["12"], database.ReadTexts($"SELECT count(*) FROM {store.Table}"));
    }

    [Theory]
    [MemberData(nameof(BothFormats))]
    public void Browser_that_starts_meanwhile_cannot_move_the_database_away(Browser browser)
    {
        Create(browser);
        var preview = Read(browser);
        var database = GetDatabase(browser);
        var calls = 0;
        var cleaner = CreateCleaner(
            _ =>
            {
                if (++calls == 4)
                {
                    // Everything is done, so the browser can open its cookies again, but still not move them.
                    TestDatabase.Create(database, "BEGIN EXCLUSIVE; ROLLBACK");
                    Assert.Throws<IOException>(() => File.Move(database, database + ".bak"));
                }

                return calls == 4;
            },
            () => Assert.Throws<IOException>(() => File.Move(database, database + ".bak")));

        Assert.Equal(new CookieCleaningResult(6, 1, 0), cleaner.Clean(preview, ["amazon.de"], []));
        Assert.Equal(4, calls);
    }

    [Theory]
    [MemberData(nameof(BothFormats))]
    public void Nothing_changes_if_the_cookies_changed_since_the_preview(Browser browser)
    {
        Create(browser);
        var preview = Read(browser);
        Thread.Sleep(50); // Two quick changes can get the same time.
        TestDatabase.Create(
            GetDatabase(browser), $"UPDATE {CookieStore.Of(GetProfile(browser)).Table} SET value = 'x'");

        AssertUnchanged(browser, SkipReason.Changed, () => CreateCleaner().Clean(preview, ["amazon.de"], []));
    }

    [Theory]
    [InlineData(Browser.Chrome, "-journal")]
    [InlineData(Browser.Firefox, "-wal")]
    public void Nothing_changes_if_the_browser_left_unfinished_changes(Browser browser, string suffix)
    {
        Create(browser);
        var preview = Read(browser);
        File.WriteAllText(GetDatabase(browser) + suffix, "\u0001");

        AssertUnchanged(browser, SkipReason.Changed, () => CreateCleaner().Clean(preview, ["amazon.de"], []));
    }

    [Fact]
    public void Nothing_changes_behind_a_redirection()
    {
        Create(Browser.Chrome);
        var preview = Read(Browser.Chrome);
        var folder = GetFolder(Browser.Chrome);
        var elsewhere = _folder.PathOf("Elsewhere");
        Directory.Move(folder, elsewhere);
        _folder.AddJunction(Path.GetRelativePath(_folder.Root, folder), elsewhere);

        AssertUnchanged(
            Browser.Chrome, SkipReason.Redirected, () => CreateCleaner().Clean(preview, ["amazon.de"], []));
    }

    [Fact]
    public void Nothing_changes_in_a_read_only_file()
    {
        Create(Browser.Chrome);
        File.SetAttributes(GetDatabase(Browser.Chrome), FileAttributes.ReadOnly);
        var preview = Read(Browser.Chrome);

        AssertUnchanged(
            Browser.Chrome, SkipReason.ReadOnly, () => CreateCleaner().Clean(preview, ["amazon.de"], []));
    }

    [Fact]
    public void Nothing_changes_outside_the_profiles_of_the_browser()
    {
        Create(Browser.Chrome);
        var preview = Read(Browser.Chrome);
        preview = preview with { Profile = preview.Profile with { DataFolder = _folder.PathOf("Elsewhere") } };

        AssertUnchanged(
            Browser.Chrome, SkipReason.Missing, () => CreateCleaner().Clean(preview, ["amazon.de"], []));
    }

    [Fact]
    public void Errors_and_results_name_no_sites()
    {
        Create(Browser.Chrome);
        using var database = SqliteDatabase.OpenForChanges(GetDatabase(Browser.Chrome));
        var error = Assert.Throws<SqliteException>(
            () => database.Execute("SELECT abs('amazon.de', ?1) FROM cookies", SecretStart));
        database.Dispose();

        var result = CreateCleaner().Clean(Read(Browser.Chrome), ["amazon.de"], []);

        Assert.All([error.ToString(), result.ToString()], text =>
        {
            Assert.DoesNotContain("amazon", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(SecretStart, text, StringComparison.Ordinal);
        });
    }

    // T43, T44
    [Theory]
    [InlineData(true, SkipReason.NeededForRestart)]
    [InlineData(false, SkipReason.UnknownRestart)]
    public void Changes_nothing_if_Windows_needs_the_file_for_the_next_restart(bool isReadable, SkipReason reason)
    {
        Create(Browser.Chrome);
        var preview = Read(Browser.Chrome);
        var list = () => isReadable ? RestartList.Parse([@"\??\" + GetDatabase(Browser.Chrome), ""]) : null;

        AssertUnchanged(Browser.Chrome, reason, () => CreateCleaner(restartList: list).Clean(preview, ["amazon.de"], []));
    }

    private static Func<Browser, bool> NotRunning => _ => false;

    private UserFolders Folders => new(_folder.PathOf("Local"), _folder.PathOf("Roaming"));

    private CookieCleaner CreateCleaner(
        Func<Browser, bool>? isRunning = null, Action? beforeCommit = null, Func<RestartList?>? restartList = null) =>
        new(
            Folders,
            new Lazy<TargetRules>(() => new TargetRules(readRestartList: restartList ?? (() => RestartList.Empty))),
            isRunning ?? NotRunning)
        {
            ProtectionTime = TimeSpan.Zero,
            BeforeCommit = beforeCommit,
        };

    private ProfileCookies Read(Browser browser) =>
        Assert.Single(new CookieReader(Folders, NotRunning).Read(browser, TestContext.Current.CancellationToken));

    private BrowserProfile GetProfile(Browser browser) => Assert.Single(new BrowserProfileFinder(Folders).Find(browser));

    private string GetDatabase(Browser browser) => CookieStore.Of(GetProfile(browser)).Database;

    private string GetFolder(Browser browser) => Path.GetDirectoryName(GetDatabase(browser))!;

    private void AssertUnchanged(Browser browser, SkipReason reason, Func<CookieCleaningResult> clean)
    {
        var before = File.ReadAllBytes(GetDatabase(browser));

        Assert.Equal(new CookieCleaningResult(0, 0, 0, reason), clean());

        Assert.Equal(before, File.ReadAllBytes(GetDatabase(browser)));
    }

    /// <summary>Two cookies for each host, in the format of the real browser.</summary>
    private void Create(Browser browser)
    {
        var profile = browser switch
        {
            Browser.Chrome => @"Local\Google\Chrome\User Data\Default",
            Browser.Edge => @"Local\Microsoft\Edge\User Data\Default",
            Browser.Brave => @"Local\BraveSoftware\Brave-Browser\User Data\Default",
            Browser.Vivaldi => @"Local\Vivaldi\User Data\Default",
            Browser.Opera => @"Roaming\Opera Software\Opera Stable\Default",
            Browser.OperaGx => @"Roaming\Opera Software\Opera GX Stable\Default",
            _ => @"Roaming\Mozilla\Firefox\Profiles\x.default-release",
        };
        _folder.AddFile($@"{profile}\{(browser == Browser.Firefox ? "prefs.js" : "Preferences")}");
        string[] names = ["own", "wide"];
        var rows = Hosts.SelectMany(host => names.Select(name => $"('{host}', '{name}', '{SecretStart}{host}')"));
        TestDatabase.Create(GetDatabase(browser), browser == Browser.Firefox
            ? "PRAGMA journal_mode = WAL; PRAGMA user_version = 17;"
                + "CREATE TABLE moz_cookies (id INTEGER PRIMARY KEY, host TEXT, name TEXT, value TEXT,"
                + " CONSTRAINT moz_uniqueid UNIQUE (name, host));"
                + $"INSERT INTO moz_cookies (host, name, value) VALUES {string.Join(',', rows)}"
            : "CREATE TABLE meta (key LONGVARCHAR NOT NULL UNIQUE PRIMARY KEY, value LONGVARCHAR);"
                + "INSERT INTO meta VALUES ('version', '24');"
                + "CREATE TABLE cookies (host_key TEXT NOT NULL, name TEXT NOT NULL, value TEXT NOT NULL,"
                + " encrypted_value BLOB NOT NULL DEFAULT '');"
                + "CREATE UNIQUE INDEX cookies_unique_index ON cookies (host_key, name);"
                + $"INSERT INTO cookies (host_key, name, value) VALUES {string.Join(',', rows)}");
    }
}
