using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Tests.Recycling;
using RRCleaner.Core.Windows;
using Xunit;

namespace RRCleaner.Core.Tests.Analysis;

public sealed class AnalyzersTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Each_analyzer_finds_only_its_own_files()
    {
        _folder.AddFile(@"Local\Temp\a.tmp");
        _folder.AddFile(@"Local\CrashDumps\app.exe.1234.dmp");
        _folder.AddFile(@"Local\Microsoft\Windows\WER\ReportArchive\AppCrash_1\Report.wer");
        _folder.AddFile(@"Local\Microsoft\Windows\WER\ReportQueue\AppCrash_2\Report.wer");
        _folder.AddFile(@"Local\Microsoft\Windows\WER\other.txt");
        AddChromium(@"Local\Google\Chrome\User Data\Default");
        AddChromium(@"Local\Google\Chrome\User Data\Profile 1");
        AddChromium(@"Local\Microsoft\Edge\User Data\Default");
        AddChromium(@"Local\BraveSoftware\Brave-Browser\User Data\Default");
        AddChromium(@"Local\Vivaldi\User Data\Default");
        AddOpera(@"Opera Software\Opera Stable\Default");
        AddOpera(@"Opera Software\Opera GX Stable\Default");
        _folder.AddFile(@"Roaming\Mozilla\Firefox\Profiles\x.default-release\prefs.js");
        _folder.AddFile(@"Roaming\Mozilla\Firefox\Profiles\x.default-release\cookies.sqlite");
        _folder.AddFile(@"Local\Mozilla\Firefox\Profiles\x.default-release\cache2\entries\A1");
        _folder.AddFile(@"Local\Mozilla\Firefox\Profiles\x.default-release\settings.json");

        var analyzers = Analyzers.Create(
            new UserFolders(_folder.PathOf("Local"), _folder.PathOf("Roaming")),
            new Lazy<TargetRules>(() => new TargetRules(readRestartList: () => RestartList.Empty)),
            new FakeRecycleBin(),
            new ShiftedTime(TimeSpan.FromDays(2)));
        var token = TestContext.Current.CancellationToken;
        var results = await new AnalysisRunner(analyzers).RunAsync(token).ToListAsync(token);

        Assert.All(results, result => Assert.Null(result.Error));
        var files = results.ToDictionary(
            result => result.AnalyzerId,
            result => result.Found.Where(item => !item.IsDirectory)
                .Select(item => Path.GetRelativePath(_folder.Root, item.Location)).Order(StringComparer.Ordinal));
        Assert.Equal(
            [
                "browser.brave.cache", "browser.chrome.cache", "browser.edge.cache", "browser.firefox.cache",
                "browser.opera.cache", "browser.operagx.cache", "browser.vivaldi.cache", "user.crashreports",
                "user.recyclebin", "user.temp",
            ],
            files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal([@"Local\Temp\a.tmp"], files["user.temp"]);
        Assert.Equal(
            [
                @"Local\CrashDumps\app.exe.1234.dmp",
                @"Local\Microsoft\Windows\WER\ReportArchive\AppCrash_1\Report.wer",
                @"Local\Microsoft\Windows\WER\ReportQueue\AppCrash_2\Report.wer",
            ],
            files["user.crashreports"]);
        Assert.Equal(
            [
                .. ChromiumCache(@"Local\Google\Chrome\User Data\Default"),
                .. ChromiumCache(@"Local\Google\Chrome\User Data\Profile 1"),
            ],
            files["browser.chrome.cache"]);
        Assert.Equal(ChromiumCache(@"Local\Microsoft\Edge\User Data\Default"), files["browser.edge.cache"]);
        Assert.Equal(
            ChromiumCache(@"Local\BraveSoftware\Brave-Browser\User Data\Default"), files["browser.brave.cache"]);
        Assert.Equal(
            [@"Local\Mozilla\Firefox\Profiles\x.default-release\cache2\entries\A1"], files["browser.firefox.cache"]);
        Assert.Equal(ChromiumCache(@"Local\Vivaldi\User Data\Default"), files["browser.vivaldi.cache"]);
        Assert.Equal(OperaCache(@"Opera Software\Opera Stable\Default"), files["browser.opera.cache"]);
        Assert.Equal(OperaCache(@"Opera Software\Opera GX Stable\Default"), files["browser.operagx.cache"]);
    }

    private void AddChromium(string profile)
    {
        _folder.AddFile($@"{profile}\Preferences");
        _folder.AddFile($@"{profile}\Login Data");
        _folder.AddFile($@"{profile}\Network\Cookies");
        foreach (var file in ChromiumCache(profile))
        {
            _folder.AddFile(file);
        }
    }

    private void AddOpera(string profile)
    {
        _folder.AddFile($@"Roaming\{profile}\Preferences");
        _folder.AddFile($@"Roaming\{profile}\Login Data");
        _folder.AddFile($@"Roaming\{profile}\Network\Cookies");
        foreach (var file in OperaCache(profile))
        {
            _folder.AddFile(file);
        }
    }

    private static string[] OperaCache(string profile) =>
    [
        $@"Local\{profile}\Cache\Cache_Data\data_0",
        $@"Local\{profile}\System Cache\Cache_Data\data_0",
        $@"Roaming\{profile}\Code Cache\js\index",
        $@"Roaming\{profile}\GPUCache\data_0",
    ];

    private static string[] ChromiumCache(string profile) =>
        [$@"{profile}\Cache\Cache_Data\data_0", $@"{profile}\Code Cache\js\index", $@"{profile}\GPUCache\data_0"];
}
