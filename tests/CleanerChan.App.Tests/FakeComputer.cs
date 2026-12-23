using CleanerChan.App.Services;
using CleanerChan.Core.Analysis;
using CleanerChan.Core.Browsers;
using CleanerChan.Core.Cleaning;
using CleanerChan.Core.Cookies;
using CleanerChan.Core.Exclusions;
using CleanerChan.Core.Recycling;

namespace CleanerChan.App.Tests;

/// <summary>A computer with Chrome, Brave with two profiles, and Firefox.</summary>
internal sealed class FakeComputer : IComputer
{
    public const string Temp = @"C:\Users\Kim\AppData\Local\Temp";

    private readonly HashSet<Browser> _others = [];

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

    /// <summary>What the cleaners were asked to delete, by their ID.</summary>
    public Dictionary<string, IReadOnlyList<FoundItem>> Cleaned { get; } = [];

    /// <summary>Per cleaner ID. The others delete everything.</summary>
    public Dictionary<string, Func<IReadOnlyList<FoundItem>, CancellationToken, CleaningResult>> CleanerResults { get; } = [];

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
            : new ProfileCookies(profile, profile.Name == "Arbeit"
                ? [Site("github.com", 9)]
                : [Site("", 1), Site("amazon.de", 24), Site("bahn.de", 12), Site("sparkasse.de", 7), Site("xn--mnchen-3ya.de", 3)])),
    ];

    public IReadOnlyList<IAnalyzer> GetAnalyzers() => Analyzers;

    public IReadOnlyList<ICleaner> GetCleaners() => [.. Analyzers.Select(analyzer => new FakeCleaner(this, analyzer.Id))];

    public IReadOnlyList<Exclusion> LoadExclusions() => AreExclusionsBroken ? throw new IOException() : Saved;

    public void SaveExclusions(IEnumerable<Exclusion> exclusions) =>
        Saved = AreExclusionsBroken ? throw new IOException() : [.. exclusions];

    private static FoundItem File(string location, long size) => new(location, size, IsDirectory: false, default);

    private static CookieSite Site(string name, int count) => new(name, [new CookieHost(name, count)]);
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
