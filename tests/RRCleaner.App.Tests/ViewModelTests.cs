using RRCleaner.App.ViewModels;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Cookies;
using RRCleaner.Core.Exclusions;
using Xunit;

namespace RRCleaner.App.Tests;

public class ViewModelTests
{
    private readonly FakeComputer _computer = new();

    [Fact]
    public void At_the_start_no_cookies_are_selected()
    {
        var main = new MainViewModel(_computer);

        Assert.Equal(["Chrome", "Brave", "Firefox"], main.Selection.Browsers.Select(browser => browser.Name));
        Assert.True(main.Selection.IsTempSelected);
        Assert.False(main.Selection.IsRecycleBinSelected);
        Assert.All(main.Selection.Browsers, browser => Assert.True(browser.IsCacheSelected));
        Assert.All(main.Selection.Browsers, browser => Assert.Equal(0, browser.SelectedSiteCount));
    }

    [Fact]
    public Task Preview_shows_everything_that_was_selected() => TestApp.RunAsync(async () =>
    {
        var main = new MainViewModel(_computer);
        await SelectSitesAsync(main, Browser.Brave, "amazon.de", "bahn.de");

        var preview = await PreviewAsync(main);

        Assert.Equal(
            ["Temporäre Dateien", "Cache von Chrome", "Cache von Brave", "Cookies in Brave, Profil „Privat“", "Cache von Firefox"],
            preview.Groups.Select(group => group.Name));
        Assert.Equal("1,2 GB und 36 Cookies", preview.Summary);
        Assert.Equal(4, preview.Shares.Count);
        Assert.Equal(
            [
                "Temporäre Dateien: 1 Eintrag mit Verweis auf einen anderen Ordner, dem RRCleaner nicht folgt",
                "Temporäre Dateien: 1 Eintrag, noch keine 24 Stunden alt",
            ],
            preview.Staying.Select(item => item.Text));
    });

    [Fact]
    public Task Preview_shows_every_supported_browser() => TestApp.RunAsync(async () =>
    {
        _computer.AddOtherBrowsers();

        var preview = await PreviewAsync(new MainViewModel(_computer));

        Assert.Equal(
            [
                "Temporäre Dateien", "Cache von Chrome", "Cache von Edge", "Cache von Brave", "Cache von Firefox",
                "Cache von Vivaldi", "Cache von Opera", "Cache von Opera GX",
            ],
            preview.Groups.Select(group => group.Name));
        Assert.Equal(8, preview.Shares.Count);
    });

    [Fact]
    public Task Preview_leaves_out_what_was_not_selected() => TestApp.RunAsync(async () =>
    {
        var main = new MainViewModel(_computer);
        main.Selection.IsTempSelected = false;
        Find(main, Browser.Brave).IsCacheSelected = false;
        Find(main, Browser.Firefox).IsCacheSelected = false;

        var preview = await PreviewAsync(main);

        Assert.Equal("Cache von Chrome", Assert.Single(preview.Groups).Name);
        Assert.Empty(preview.Staying);
    });

    [Fact]
    public Task Running_browser_is_skipped_until_it_is_closed() => TestApp.RunAsync(async () =>
    {
        var main = new MainViewModel(_computer);
        await SelectSitesAsync(main, Browser.Brave, "amazon.de");
        _computer.Running.Add(Browser.Brave);

        var preview = await PreviewAsync(main);
        Assert.DoesNotContain(preview.Groups, group => group.Name.Contains("Brave", StringComparison.Ordinal));
        var staying = Assert.Single(preview.Staying, item => item.Retry is not null);
        Assert.StartsWith("Brave", staying.Text, StringComparison.Ordinal);

        _computer.Running.Clear();
        staying.Retry!.Execute(null);
        await WaitAsync(preview);

        Assert.Contains(preview.Groups, group => group.Name == "Cache von Brave");
        Assert.Contains(preview.Groups, group => group is { IsCookies: true, Count: 24 });
    });

    [Fact]
    public Task Selected_cookies_that_became_unreadable_are_reported() => TestApp.RunAsync(async () =>
    {
        var main = new MainViewModel(_computer);
        await SelectSitesAsync(main, Browser.Chrome, "amazon.de");
        _computer.Problems["Kim"] = CookieProblem.NotShutDownCleanly;

        var preview = await PreviewAsync(main);

        Assert.DoesNotContain(preview.Groups, group => group.IsCookies);
        Assert.Contains(preview.Staying, item => item.Text.StartsWith("Cookies in Chrome: ", StringComparison.Ordinal));
    });

    [Fact]
    public Task Failed_check_is_reported_and_does_not_stop_the_others() => TestApp.RunAsync(async () =>
    {
        _computer.Analyzers[0] = new FakeAnalyzer("user.temp", _ => throw new IOException());

        var preview = await PreviewAsync(new MainViewModel(_computer));

        Assert.Equal(3, preview.Groups.Count);
        Assert.Equal("Temporäre Dateien, weil die Prüfung fehlgeschlagen ist", Assert.Single(preview.Staying).Text);
    });

    [Fact]
    public Task Leaving_the_page_cancels_the_check() => TestApp.RunAsync(async () =>
    {
        var cancelled = new TaskCompletionSource();
        using var started = new SemaphoreSlim(0);
        _computer.Analyzers[0] = new FakeAnalyzer("user.temp", cancellationToken =>
        {
            started.Release();
            cancellationToken.WaitHandle.WaitOne();
            cancelled.SetResult();
            cancellationToken.ThrowIfCancellationRequested();
            return [];
        });
        var main = new MainViewModel(_computer);
        main.Selection.IsWindowsTempSelected = false;
        main.Selection.AreWindowsCrashReportsSelected = false;
        main.Selection.AreWindowsUpdatesSelected = false;
        main.Selection.Start.Execute(null);
        await started.WaitAsync(TestContext.Current.CancellationToken);

        main.ShowExclusions.Execute(null);

        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Same(main.Exclusions, main.Page);
    });

    [Fact]
    public Task Taking_out_an_item_changes_the_totals() => TestApp.RunAsync(async () =>
    {
        var preview = await PreviewAsync(new MainViewModel(_computer));
        var temp = preview.Groups[0];
        Assert.Equal("653 MB", temp.MainText);

        temp.Items[0].IsSelected = false;

        Assert.Equal(("41 MB", "1 Datei"), (temp.MainText, temp.SideText));
        Assert.Equal("641 MB", preview.Summary);
    });

    [Fact]
    public Task Keeping_an_item_always_makes_it_an_exclusion() => TestApp.RunAsync(async () =>
    {
        var main = new MainViewModel(_computer);
        await SelectSitesAsync(main, Browser.Brave, "amazon.de");
        var preview = await PreviewAsync(main);

        preview.Groups[0].Items[0].KeepAlways!.Execute(null);
        preview.Groups.Single(group => group.IsCookies).Items[0].KeepAlways!.Execute(null);

        Assert.Equal(
            [(ExclusionKind.File, $@"{FakeComputer.Temp}\setup-7f21\data1.cab"), (ExclusionKind.Site, "amazon.de")],
            _computer.Saved.Select(exclusion => (exclusion.Kind, exclusion.Value)));
        Assert.Equal("641 MB", preview.Summary);
        Assert.Equal(0, Find(main, Browser.Brave).SelectedSiteCount);
    });

    [Fact]
    public Task Excluded_site_cannot_be_selected() => TestApp.RunAsync(async () =>
    {
        _computer.Saved = [Exclusion.ForSite("sparkasse.de")];
        var main = new MainViewModel(_computer);
        var chrome = Find(main, Browser.Chrome);
        await chrome.LoadAsync();

        chrome.Profile.AreAllSelected = true;

        Assert.True(chrome.Profile.AreAllSelected);
        Assert.Equal(4, chrome.SelectedSiteCount);
        Assert.DoesNotContain(chrome.Profile.SelectedSites, site => site.Site.Name == "sparkasse.de");
    });

    [Fact]
    public Task Select_all_only_selects_the_search_results() => TestApp.RunAsync(async () =>
    {
        var chrome = Find(new MainViewModel(_computer), Browser.Chrome);
        await chrome.LoadAsync();

        chrome.Profile.Search = "MÜNCHEN";
        chrome.Profile.AreAllSelected = true;
        chrome.Profile.Search = "";

        Assert.Equal("xn--mnchen-3ya.de", Assert.Single(chrome.Profile.SelectedSites).Site.Name);
        Assert.False(chrome.Profile.AreAllSelected);
    });

    [Fact]
    public Task Going_back_from_the_cookies_keeps_the_selection() => TestApp.RunAsync(async () =>
    {
        var main = new MainViewModel(_computer);
        var brave = Find(main, Browser.Brave);
        brave.Open.Execute(null);
        await SelectSitesAsync(main, Browser.Brave, "bahn.de");
        Assert.Same(main.Browsers, main.Page);

        main.Browsers.Back.Execute(null);

        Assert.Same(main.Selection, main.Page);
        Assert.Equal(1, brave.SelectedSiteCount);
    });

    [Fact]
    public Task Selection_survives_reading_the_cookies_again() => TestApp.RunAsync(async () =>
    {
        var main = new MainViewModel(_computer);
        await SelectSitesAsync(main, Browser.Brave, "bahn.de");
        var brave = Find(main, Browser.Brave);

        _computer.Running.Add(Browser.Brave);
        await brave.LoadAsync();
        Assert.True(brave.IsRunning);
        _computer.Running.Clear();
        await brave.LoadAsync();

        Assert.Equal("bahn.de", Assert.Single(brave.Profiles[0].SelectedSites).Name);
    });

    [Fact]
    public void Broken_exclusions_block_the_preview()
    {
        _computer.AreExclusionsBroken = true;
        var main = new MainViewModel(_computer);
        Assert.False(main.Selection.CanStart);

        main.Exclusions.StartOver.Execute(null);
        Assert.NotNull(main.Exclusions.Error);
        Assert.False(main.Selection.CanStart);

        _computer.AreExclusionsBroken = false;
        main.Exclusions.StartOver.Execute(null);
        Assert.True(main.Selection.CanStart);
    }

    [Fact]
    public void Exclusions_can_be_added_and_removed()
    {
        var exclusions = new ExclusionsViewModel(_computer) { KindIndex = (int)ExclusionKind.Site, Input = "kein ort" };
        exclusions.Add.Execute(null);
        Assert.NotNull(exclusions.Error);
        Assert.Empty(_computer.Saved);

        exclusions.Input = "https://www.bahn.de/reise";
        exclusions.Add.Execute(null);
        Assert.Null(exclusions.Error);
        Assert.Equal("", exclusions.Input);
        Assert.Equal("bahn.de", Assert.Single(_computer.Saved).Value);

        Assert.Single(exclusions.Rows).Remove.Execute(null);
        Assert.Empty(_computer.Saved);
    }

    [Theory]
    [InlineData(0, "0 Byte")]
    [InlineData(1536, "2 KB")]
    [InlineData(5L << 20, "5 MB")]
    [InlineData(8_912_896_000, "8,3 GB")]
    public void Sizes_are_written_in_German(long bytes, string expected) => Assert.Equal(expected, Texts.Size(bytes));

    [Theory]
    [InlineData("0.1.0", "Version 0.1.0")]
    [InlineData("1.0+", "Version 1.0")]
    [InlineData("1.0+2026-12-25", "Version 1.0")]
    [InlineData("1.0+2026-12-24", "Version 1.0, von heute")]
    [InlineData("1.0+2026-12-23", "Version 1.0, von heute")]
    [InlineData("1.0+2026-12-22", "Version 1.0, 1 Tag alt")]
    [InlineData("1.0+2026-11-24", "Version 1.0, 29 Tage alt")]
    [InlineData("1.0+2026-11-23", "Version 1.0, 1 Monat alt")]
    [InlineData("1.0+2026-04-23", "Version 1.0, 8 Monate alt")]
    [InlineData("1.0+2024-12-24", "Version 1.0, 23 Monate alt")]
    [InlineData("1.0+2024-12-23", "Version 1.0, 2 Jahre alt")]
    public void Version_shows_its_age(string version, string expected) =>
        Assert.Equal(expected, Texts.Version(version, new DateOnly(2026, 12, 23)));

    [Theory]
    [InlineData(SkipReason.PartOfUsedFolder)]
    [InlineData(SkipReason.PartOfDatabase)]
    [InlineData(SkipReason.PartOfUpdate)]
    public void Texts_distinguish_one_and_many(SkipReason reason)
    {
        Assert.StartsWith("1 Eintrag, gehört zu eine", Texts.Describe("", reason, 1), StringComparison.Ordinal);
        Assert.StartsWith("2 Einträge, gehören zu eine", Texts.Describe("", reason, 2), StringComparison.Ordinal);
    }

    internal static BrowserViewModel Find(MainViewModel main, Browser browser) =>
        main.Selection.Browsers.Single(other => other.Browser == browser);

    internal static async Task SelectSitesAsync(MainViewModel main, Browser browser, params string[] sites)
    {
        var found = Find(main, browser);
        await found.LoadAsync();
        foreach (var site in found.Profile.VisibleSites.Where(site => sites.Contains(site.Site.Name)))
        {
            site.IsSelected = true;
        }
    }

    internal static async Task<PreviewViewModel> PreviewAsync(MainViewModel main)
    {
        main.Selection.IsWindowsTempSelected = false;
        main.Selection.AreWindowsCrashReportsSelected = false;
        main.Selection.AreWindowsUpdatesSelected = false;
        main.Selection.Start.Execute(null);
        var preview = Assert.IsType<PreviewViewModel>(main.Page);
        await WaitAsync(preview);
        return preview;
    }

    internal static async Task WaitAsync(PreviewViewModel preview)
    {
        while (preview.IsChecking)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }
}
