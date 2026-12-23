using RRCleaner.App.Services;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Cookies;
using RRCleaner.Core.Exclusions;
using RRCleaner.Core.Helper;
using RRCleaner.Core.Recycling;

namespace RRCleaner.App.Tests;

/// <summary>A computer with Chrome, Brave with two profiles, and Firefox.</summary>
internal sealed class FakeComputer : IComputer
{
    public const string Temp = @"C:\Users\Kim\AppData\Local\Temp";

    private readonly HashSet<Browser> _others = [];
    private readonly HashSet<string> _emptySites = [];

    public HashSet<Browser> Running { get; } = [];

    /// <summary>Per profile name.</summary>
    public Dictionary<string, CookieProblem> Problems { get; } = [];

    public List<IAnalyzer> Analyzers { get; } =
    [
        new FakeAnalyzer("user.temp", _ =>
        [
            File($@"{Temp}\installer.log", 41 << 20),
            File($@"{Temp}\setup-7f21\data1.cab", 612 << 20),
            new FoundItem($@"{Temp}\setup-7f21", 0, IsDirectory: true, default),
            new SkippedItem($@"{Temp}\editor.lock", SkipReason.TooRecent),
            new SkippedItem($@"{Temp}\link", SkipReason.Redirected),
        ]),
        new FakeAnalyzer("user.crashreports", _ => []),
        new FakeAnalyzer("user.recyclebin", _ =>
        [
            new RecycledItem(@"C:\Users\Kim\Desktop\Fotos alt", 900 << 20, @"C:\$Recycle.Bin\S-1\$R1", 1) { IsFolder = true },
            new RecycledItem(@"C:\Users\Kim\Documents\Brief.docx", 24 << 10, @"C:\$Recycle.Bin\S-1\$R2.docx", 2),
            new RecycledItem(@"D:\Filme\Urlaub.mp4", 300 << 20, @"D:\$Recycle.Bin\S-1\$R3.mp4", 3),
        ]),
        new FakeAnalyzer("browser.chrome.cache", _ => [File(@"C:\chrome\cache\f_0001", 300 << 20)]),
        new FakeAnalyzer("browser.brave.cache", _ => [File(@"C:\brave\cache\f_0001", 200 << 20)]),
        new FakeAnalyzer("browser.firefox.cache", _ => [File(@"C:\firefox\cache2\entries\A1", 100 << 20)]),
    ];

    /// <summary>What the helper finds in the folder for updates.</summary>
    public IReadOnlyList<AnalysisEntry> Updates { get; set; } = [];

    /// <summary>What the cleaners were asked to delete, by their ID.</summary>
    public Dictionary<string, IReadOnlyList<FoundItem>> Cleaned { get; } = [];

    /// <summary>Per cleaner ID. The others delete everything.</summary>
    public Dictionary<string, Func<IReadOnlyList<FoundItem>, CancellationToken, CleaningResult>> CleanerResults { get; } = [];

    /// <summary>The names of the sites whose cookies should be deleted, by profile.</summary>
    public Dictionary<string, IReadOnlyCollection<string>> DeletedCookies { get; } = [];

    /// <summary>Replaces the result of deleting cookies. By default everything is deleted.</summary>
    public CookieCleaningResult? CookieResult { get; set; }

    public IReadOnlyList<Exclusion> Saved { get; set; } = [];

    /// <summary>Loading and saving the exclusions fails.</summary>
    public bool AreExclusionsBroken { get; set; }

    /// <summary>Adds the remaining supported browsers, each with one profile.</summary>
    public void AddOtherBrowsers()
    {
        foreach (var browser in Enum.GetValues<Browser>().Where(browser => FindProfiles(browser).Count == 0))
        {
            _others.Add(browser);
            Analyzers.Add(new FakeAnalyzer(
                $"browser.{browser.ToString().ToLowerInvariant()}.cache", _ => [File($@"C:\{browser}\f_0001", 50 << 20)]));
        }
    }

    public IReadOnlyList<BrowserProfile> FindProfiles(Browser browser) => browser switch
    {
        Browser.Chrome => [new BrowserProfile(browser, "Kim", @"C:\chrome\Default", [])],
        Browser.Brave =>
        [
            new BrowserProfile(browser, "Privat", @"C:\brave\Default", []),
            new BrowserProfile(browser, "Arbeit", @"C:\brave\Profile 1", []),
        ],
        Browser.Firefox => [new BrowserProfile(browser, "default-release", @"C:\firefox\p", [])],
        _ => _others.Contains(browser) ? [new BrowserProfile(browser, "Default", $@"C:\{browser}\Default", [])] : [],
    };

    public bool IsRunning(Browser browser) => Running.Contains(browser);

    public IReadOnlyList<ProfileCookies> ReadCookies(Browser browser) =>
    [
        .. FindProfiles(browser).Select(profile =>
            Running.Contains(browser) ? new ProfileCookies(profile, [], Problem: CookieProblem.InUse)
            : Problems.TryGetValue(profile.Name, out var problem) ? new ProfileCookies(profile, [], Problem: problem)
            : new ProfileCookies(profile, [.. GetSites(profile).Where(site => !_emptySites.Contains(site.Name))])),
    ];

    public IReadOnlyList<IAnalyzer> GetAnalyzers() => Analyzers;

    public IReadOnlyList<ICleaner> GetCleaners() => [.. Analyzers.Select(analyzer => new FakeCleaner(this, analyzer.Id))];

    /// <summary>How the user answers the question for administrator rights. By default, they decline.</summary>
    public Func<ISystemHelper?> OnHelperStart { get; set; } = () => null;

    public int HelperStarts { get; private set; }

    public Task<ISystemHelper?> StartHelperAsync(CancellationToken cancellationToken)
    {
        HelperStarts++;
        return Task.FromResult(OnHelperStart());
    }

    public CookieCleaningResult DeleteCookies(
        ProfileCookies preview, IReadOnlyCollection<string> sites, IReadOnlyCollection<Exclusion> exclusions)
    {
        DeletedCookies.Add(preview.Profile.Name, sites);
        if (CookieResult is not null)
        {
            return CookieResult;
        }

        _emptySites.UnionWith(sites);
        return new CookieCleaningResult(
            preview.Sites.Where(site => sites.Contains(site.Name)).Sum(site => site.CookieCount), sites.Count, 0);
    }

    public IReadOnlyList<Exclusion> LoadExclusions() => AreExclusionsBroken ? throw new IOException() : Saved;

    public void SaveExclusions(IEnumerable<Exclusion> exclusions) =>
        Saved = AreExclusionsBroken ? throw new IOException() : [.. exclusions];

    private static CookieSite[] GetSites(BrowserProfile profile) => profile.Name == "Arbeit"
        ? [Site("github.com", 9)]
        : [Site("", 1), Site("amazon.de", 24), Site("bahn.de", 12), Site("sparkasse.de", 7), Site("xn--mnchen-3ya.de", 3)];

    private static FoundItem File(string location, long size) => new(location, size, IsDirectory: false, default);

    private static CookieSite Site(string name, int count) => new(name, [new CookieHost(name, count)]);
}

internal sealed class FakeHelper(FakeComputer computer) : ISystemHelper
{
    private readonly TaskCompletionSource _ended = new();

    public IReadOnlyList<IAnalyzer> Analyzers { get; } =
    [
        new FakeAnalyzer("windows.temp", _ =>
        [
            new FoundItem(@"C:\Windows\Temp\setup\a.log", 600 << 20, IsDirectory: false, default),
            new FoundItem(@"C:\Windows\Temp\setup", 0, IsDirectory: true, default),
            new FoundItem(@"C:\Windows\Temp\b.log", 40 << 20, IsDirectory: false, default),
            new SkippedItem(@"C:\Windows\Temp\c.log", SkipReason.TooRecent),
        ]),
        new FakeAnalyzer("windows.crashreports", _ =>
            [new FoundItem(@"C:\Windows\MEMORY.DMP", 1290L << 20, IsDirectory: false, default)]),
        new FakeAnalyzer("windows.updates", _ => computer.Updates),
    ];

    public IReadOnlyList<ICleaner> Cleaners => [.. Analyzers.Select(analyzer => new FakeCleaner(computer, analyzer.Id))];

    public Task Ended => _ended.Task;

    public bool IsDisposed { get; private set; }

    public void End() => _ended.TrySetResult();

    public void Dispose()
    {
        IsDisposed = true;
        End();
    }
}

internal sealed class FakeCleaner(FakeComputer computer, string id) : ICleaner
{
    public string Id => id;

    public CleaningResult Clean(
        IEnumerable<FoundItem> items, IReadOnlyCollection<Exclusion> exclusions, CancellationToken cancellationToken)
    {
        var confirmed = items.ToList();
        computer.Cleaned.Add(id, confirmed);
        return computer.CleanerResults.TryGetValue(id, out var clean)
            ? clean(confirmed, cancellationToken)
            : new CleaningResult(
                confirmed.Count(item => !item.IsDirectory),
                confirmed.Count(item => item.IsDirectory),
                confirmed.Sum(item => item.SizeInBytes),
                [],
                WasCancelled: false);
    }
}

internal sealed class FakeAnalyzer(string id, Func<CancellationToken, IReadOnlyList<AnalysisEntry>> analyze) : IAnalyzer
{
    public string Id => id;

    public IReadOnlyList<AnalysisEntry> Analyze(CancellationToken cancellationToken) => analyze(cancellationToken);
}
