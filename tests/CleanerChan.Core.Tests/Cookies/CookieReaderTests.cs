using CleanerChan.Core.Browsers;
using CleanerChan.Core.Cookies;
using CleanerChan.Core.Windows;
using Xunit;

namespace CleanerChan.Core.Tests.Cookies;

public sealed class CookieReaderTests : IDisposable
{
    private const string Chrome = @"Local\Google\Chrome\User Data\Default";
    private const string ChromeCookies = $@"{Chrome}\Network\Cookies";
    private const string Firefox = @"Roaming\Mozilla\Firefox\Profiles\x.default-release";
    private const string FirefoxCookies = $@"{Firefox}\cookies.sqlite";

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(Browser.Chrome, @"Local\Google\Chrome\User Data\Default")]
    [InlineData(Browser.Edge, @"Local\Microsoft\Edge\User Data\Default")]
    [InlineData(Browser.Brave, @"Local\BraveSoftware\Brave-Browser\User Data\Default")]
    [InlineData(Browser.Vivaldi, @"Local\Vivaldi\User Data\Default")]
    [InlineData(Browser.Opera, @"Roaming\Opera Software\Opera Stable\Default")]
    [InlineData(Browser.OperaGx, @"Roaming\Opera Software\Opera GX Stable\Default")]
    public void Groups_chromium_cookies_by_site(Browser browser, string profile)
    {
        AddChromium(profile, ".amazon.de", ".amazon.de", "www.amazon.de", "notamazon.de", "amazon.de.example.com");

        var result = Assert.Single(Read(browser));

        Assert.Null(result.Problem);
        Assert.NotNull(result.Version);
        Assert.Equal(["amazon.de", "example.com", "notamazon.de"], result.Sites.Select(site => site.Name));
        Assert.Equal([3, 1, 1], result.Sites.Select(site => site.CookieCount));
        Assert.Equal([new CookieHost(".amazon.de", 2), new CookieHost("www.amazon.de", 1)], result.Sites[0].Hosts);
    }

    [Fact]
    public void Reads_firefox_cookies_without_leaving_files_behind()
    {
        AddFirefox(".mozilla.org", "localhost", "www.mozilla.org");
        var before = ReadFolder();

        var result = Assert.Single(Read(Browser.Firefox));

        Assert.Null(result.Problem);
        Assert.Equal(["localhost", "mozilla.org"], result.Sites.Select(site => site.Name));
        Assert.Equal(before, ReadFolder());

        IEnumerable<string> ReadFolder() => Directory.GetFiles(_folder.PathOf(Firefox))
            .Select(file => $"{file} {Convert.ToHexString(File.ReadAllBytes(file))}").Order(StringComparer.Ordinal);
    }

    [Fact]
    public void Returns_each_profile_separately()
    {
        AddChromium(Chrome, "a.de");
        AddChromium(@"Local\Google\Chrome\User Data\Profile #2 %41 ü", "b.de");

        var results = Read(Browser.Chrome);

        Assert.Equal(
            ["Default: a.de", "Profile #2 %41 ü: b.de"],
            results.Select(result => $"{result.Profile.Name}: {Assert.Single(result.Sites).Name}")
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Profile_without_cookie_database_has_no_sites()
    {
        _folder.AddFile($@"{Chrome}\Preferences");

        var result = Assert.Single(Read(Browser.Chrome));

        Assert.Empty(result.Sites);
        Assert.Null(result.Problem);
    }

    [Fact]
    public void Shows_nothing_while_the_browser_is_running()
    {
        AddChromium(Chrome, "a.de");

        AssertProblem(CookieProblem.InUse, Read(Browser.Chrome, _ => true));
    }

    [Fact]
    public void Discards_the_result_if_the_browser_starts_meanwhile()
    {
        AddChromium(Chrome, "a.de");
        var calls = 0;

        AssertProblem(CookieProblem.InUse, Read(Browser.Chrome, _ => ++calls > 1));
        Assert.Equal(2, calls);
    }

    [Fact]
    public void Discards_the_result_if_the_database_changes_meanwhile()
    {
        AddChromium(Chrome, "a.de");
        var calls = 0;

        var results = Read(Browser.Chrome, _ =>
        {
            if (++calls == 2)
            {
                TestDatabase.Create(_folder.PathOf(ChromeCookies), "DELETE FROM cookies");
            }

            return false;
        });

        AssertProblem(CookieProblem.InUse, results);
    }

    [Fact]
    public void Reports_changes_left_in_the_wal_file()
    {
        AddFirefox("a.de");

        // As long as the connection is open, the new row is only in the WAL file.
        using var database = new TestDatabase(_folder.PathOf(FirefoxCookies));
        database.Execute("INSERT INTO moz_cookies (host) VALUES ('b.de')");

        AssertProblem(CookieProblem.NotShutDownCleanly, Read(Browser.Firefox));
    }

    [Theory]
    [InlineData("\u0001", CookieProblem.NotShutDownCleanly)]
    [InlineData("\0", null)]
    [InlineData("", null)]
    public void Reports_only_a_journal_that_is_still_needed(string journal, CookieProblem? expected)
    {
        AddChromium(Chrome, "a.de");
        _folder.AddFile($"{ChromeCookies}-journal", journal);

        Assert.Equal(expected, Assert.Single(Read(Browser.Chrome)).Problem);
    }

    [Fact]
    public void Does_not_follow_a_junction()
    {
        AddChromium("Elsewhere", "a.de");
        _folder.AddFile($@"{Chrome}\Preferences");
        _folder.AddJunction($@"{Chrome}\Network", _folder.PathOf(@"Elsewhere\Network"));

        AssertProblem(CookieProblem.Redirected, Read(Browser.Chrome));
    }

    [Fact]
    public void Reports_a_damaged_database()
    {
        _folder.AddFile($@"{Chrome}\Preferences");
        _folder.AddFile(ChromeCookies, new string('x', 5000));

        AssertProblem(CookieProblem.Unreadable, Read(Browser.Chrome));
    }

    [Fact]
    public void Reports_an_unknown_structure()
    {
        _folder.AddFile($@"{Chrome}\Preferences");
        TestDatabase.Create(_folder.PathOf(ChromeCookies), "CREATE TABLE cookies (site TEXT)");

        AssertProblem(CookieProblem.Unreadable, Read(Browser.Chrome));
    }

    private static void AssertProblem(CookieProblem expected, IReadOnlyList<ProfileCookies> results)
    {
        var result = Assert.Single(results);
        Assert.Equal(expected, result.Problem);
        Assert.Empty(result.Sites);
        Assert.Null(result.Version);
    }

    private IReadOnlyList<ProfileCookies> Read(Browser browser, Func<Browser, bool>? isRunning = null) =>
        new CookieReader(
            new UserFolders(_folder.PathOf("Local"), _folder.PathOf("Roaming")), isRunning ?? (_ => false))
            .Read(browser, TestContext.Current.CancellationToken);

    private void AddChromium(string profile, params string[] hosts)
    {
        _folder.AddFile($@"{profile}\Preferences");
        TestDatabase.Create(
            _folder.PathOf($@"{profile}\Network\Cookies"),
            $"CREATE TABLE cookies (host_key TEXT NOT NULL); INSERT INTO cookies VALUES {Rows(hosts)}");
    }

    private void AddFirefox(params string[] hosts)
    {
        _folder.AddFile($@"{Firefox}\prefs.js");
        TestDatabase.Create(
            _folder.PathOf(FirefoxCookies),
            $"PRAGMA journal_mode = WAL; CREATE TABLE moz_cookies (host TEXT); INSERT INTO moz_cookies VALUES {Rows(hosts)}");
    }

    private static string Rows(string[] hosts) => string.Join(", ", hosts.Select(host => $"('{host}')"));
}
