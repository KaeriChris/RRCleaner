using RRCleaner.App.ViewModels;
using RRCleaner.App.Views;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Cookies;
using RRCleaner.Core.Exclusions;
using RRCleaner.Core.Recycling;
using Xunit;

namespace RRCleaner.App.Tests;

public class CleaningTests
{
    private readonly FakeComputer _computer = new();

    [Fact]
    public Task Only_confirmed_items_are_deleted() => TestApp.RunAsync(async () =>
    {
        var main = new MainViewModel(_computer);
        ViewModelTests.Find(main, Browser.Brave).IsCacheSelected = false;
        ViewModelTests.Find(main, Browser.Firefox).IsCacheSelected = false;
        await ViewModelTests.SelectSitesAsync(main, Browser.Chrome, "amazon.de");
        var preview = await ViewModelTests.PreviewAsync(main);
        preview.Groups[0].Items[0].IsSelected = false;
        Assert.Empty(_computer.Cleaned);

        var cleaning = await CleanAsync(main, preview);

        Assert.Equal(["user.temp", "browser.chrome.cache"], _computer.Cleaned.Keys);
        Assert.Equal(
            [$@"{FakeComputer.Temp}\installer.log", $@"{FakeComputer.Temp}\setup-7f21"],
            _computer.Cleaned["user.temp"].Select(item => item.Location));
        Assert.Equal("341 MB frei geworden", cleaning.Title);
        Assert.Equal(["1 Datei und 1 Ordner", "1 Datei", "1 Website"], cleaning.Deleted.Select(row => row.Detail));
        Assert.Equal("24 Cookies", cleaning.Deleted[^1].Amount);
        Assert.Equal(["amazon.de"], Assert.Single(_computer.DeletedCookies).Value);

        cleaning.Close.Execute(null);
        Assert.Same(main.Selection, main.Page);
    });

    [Fact]
    public Task Result_names_what_was_skipped_and_why() => TestApp.RunAsync(async () =>
    {
        _computer.CleanerResults["user.temp"] = (items, _) => new CleaningResult(
            0,
            0,
            0,
            [
                new SkippedItem(items[0].Location, SkipReason.InUse),
                new SkippedItem(items[1].Location, SkipReason.InUse),
                new SkippedItem(items[2].Location, SkipReason.NotEmpty),
            ],
            WasCancelled: false);
        _computer.CleanerResults["browser.chrome.cache"] = (_, _) => throw new InvalidOperationException();
        var main = new MainViewModel(_computer);
        ViewModelTests.Find(main, Browser.Brave).IsCacheSelected = false;
        ViewModelTests.Find(main, Browser.Firefox).IsCacheSelected = false;

        var cleaning = await CleanAsync(main, await ViewModelTests.PreviewAsync(main));

        Assert.Equal("Nichts gelöscht", cleaning.Title);
        Assert.False(cleaning.HasDeleted);
        Assert.Equal(
            [
                "Temporäre Dateien: 1 Eintrag mit Verweis auf einen anderen Ordner, dem RRCleaner nicht folgt",
                "Temporäre Dateien: 1 Eintrag, noch keine 24 Stunden alt",
                "Temporäre Dateien: 2 Einträge, von einem anderen Programm geöffnet",
                "Temporäre Dateien: 1 Ordner, noch nicht leer",
                "Cache von Chrome: wegen eines Fehlers beendet. Ein Teil kann schon gelöscht sein.",
            ],
            cleaning.Skipped.Select(row => row.Text));
        Assert.Equal($@"z. B. {FakeComputer.Temp}\setup-7f21\data1.cab", cleaning.Skipped[2].Example);
    });

    [Fact]
    public Task Cancelling_stops_and_shows_what_is_gone() => TestApp.RunAsync(async () =>
    {
        using var started = new SemaphoreSlim(0);
        _computer.CleanerResults["user.temp"] = (_, cancellationToken) =>
        {
            started.Release();
            cancellationToken.WaitHandle.WaitOne();
            return new CleaningResult(1, 0, 41 << 20, [], WasCancelled: true);
        };
        var main = new MainViewModel(_computer);
        var preview = await ViewModelTests.PreviewAsync(main);
        preview.Delete.Execute(null);
        var cleaning = Assert.IsType<CleaningViewModel>(main.Page);
        await started.WaitAsync(TestContext.Current.CancellationToken);
        Assert.False(main.CanNavigate);

        cleaning.Cancel.Execute(null);
        await WaitAsync(cleaning);

        Assert.True(main.CanNavigate);
        Assert.Equal(["user.temp"], _computer.Cleaned.Keys);
        Assert.Equal("41 MB frei geworden", cleaning.Title);
        Assert.StartsWith("Du hast abgebrochen.", cleaning.Summary, StringComparison.Ordinal);
    });

    [Fact]
    public Task Nothing_is_deleted_if_the_exclusions_became_unreadable() => TestApp.RunAsync(async () =>
    {
        var main = new MainViewModel(_computer);
        var preview = await ViewModelTests.PreviewAsync(main);
        _computer.AreExclusionsBroken = true;

        var cleaning = await CleanAsync(main, preview);

        Assert.Empty(_computer.Cleaned);
        Assert.Equal("Nichts gelöscht", cleaning.Title);
        Assert.Contains(cleaning.Skipped, row => row.Text == "Alles, weil sich deine Ausnahmen nicht lesen lassen");
    });

    [Fact]
    public Task Cookies_of_confirmed_sites_are_deleted_and_no_longer_selected() => TestApp.RunAsync(async () =>
    {
        var main = CreateForCookies();
        var brave = ViewModelTests.Find(main, Browser.Brave);
        await ViewModelTests.SelectSitesAsync(main, Browser.Brave, "amazon.de", "bahn.de", "sparkasse.de");
        var preview = await ViewModelTests.PreviewAsync(main);
        Assert.Equal(("43 Cookies gefunden", "43 Cookies"), (preview.Title, preview.Summary));
        var items = Assert.Single(preview.Groups).Items;
        items.Single(item => item.Name == "bahn.de").IsSelected = false;
        items.Single(item => item.Name == "sparkasse.de").KeepAlways!.Execute(null);

        var cleaning = await CleanAsync(main, preview);

        Assert.Empty(_computer.Cleaned);
        Assert.Equal(["amazon.de"], _computer.DeletedCookies["Privat"]);
        Assert.Equal("24 Cookies gelöscht", cleaning.Title);
        Assert.Equal(("1 Website", "24 Cookies"), (cleaning.Deleted[0].Detail, cleaning.Deleted[0].Amount));
        Assert.False(cleaning.HasSkipped);

        // The taken out site is still there, so it stays selected.
        await brave.LoadAsync();
        Assert.Equal(["bahn.de"], brave.Profiles.SelectMany(profile => profile.SelectedSites).Select(site => site.Name));
    });

    [Fact]
    public Task Result_says_why_cookies_stay() => TestApp.RunAsync(async () =>
    {
        _computer.CookieResult = new CookieCleaningResult(0, 0, 1, SkipReason.BrowserRunning);
        var main = CreateForCookies();
        await ViewModelTests.SelectSitesAsync(main, Browser.Chrome, "amazon.de");

        var cleaning = await CleanAsync(main, await ViewModelTests.PreviewAsync(main));

        Assert.Equal("Nichts gelöscht", cleaning.Title);
        Assert.Equal(
            [
                "Cookies in Chrome: 1 Website, durch deine Ausnahmen geschützt",
                "Cookies in Chrome: Alle bleiben, weil der Browser läuft. Schließe ihn ganz und versuche es noch einmal.",
            ],
            cleaning.Skipped.Select(row => row.Text));
    });

    [Fact]
    public Task Result_admits_possible_remnants_of_cookies() => TestApp.RunAsync(async () =>
    {
        _computer.CookieResult = new CookieCleaningResult(24, 1, 0, MayLeaveRemnants: true);
        var main = CreateForCookies();
        await ViewModelTests.SelectSitesAsync(main, Browser.Chrome, "amazon.de");

        var cleaning = await CleanAsync(main, await ViewModelTests.PreviewAsync(main));

        Assert.Equal("24 Cookies gelöscht", cleaning.Title);
        Assert.Equal(
            "Cookies in Chrome: gelöscht, aber Reste davon können noch in der Datei des Browsers stehen",
            Assert.Single(cleaning.Skipped).Text);
    });

    [Fact]
    public Task Recycle_bin_of_a_drive_goes_only_as_a_whole() => TestApp.RunAsync(async () =>
    {
        _computer.Saved = [Exclusion.ForFile(@"C:\Users\Kim\Documents\Brief.docx")];
        var main = new MainViewModel(_computer);
        main.Selection.IsRecycleBinSelected = true;

        var preview = await ViewModelTests.PreviewAsync(main);
        var bin = preview.Groups.Single(group => group.Name == "Papierkorb");
        Assert.All(bin.Items, item => Assert.False(item.CanSelect));
        Assert.Equal(("300 MB", "1 Eintrag"), (bin.MainText, bin.SideText));
        Assert.Equal(["Bleibt", "", "Bleibt"], bin.Items.Select(item => item.KeepText));

        await CleanAsync(main, preview);
        Assert.Equal([@"D:\Filme\Urlaub.mp4"], _computer.Cleaned["user.recyclebin"].Select(item => item.Location));
    });

    [Fact]
    public Task Recycle_bin_shows_folders_and_unknown_sizes() => TestApp.RunAsync(async () =>
    {
        _computer.Analyzers.RemoveAll(analyzer => analyzer.Id == "user.recyclebin");
        _computer.Analyzers.Add(new FakeAnalyzer("user.recyclebin", _ =>
        [
            new RecycledItem(@"C:\Fotos", 5 << 20, @"C:\$Recycle.Bin\S-1\$R1", 1) { IsFolder = true },
            new RecycledItem(@"C:\Alt", 0, @"C:\$Recycle.Bin\S-1\$R2", 2) { IsFolder = true, IsSizeKnown = false },
            new SkippedItem(@"E:\", SkipReason.UnsupportedDrive),
        ]));
        _computer.CleanerResults["user.recyclebin"] = (_, _) =>
            new CleaningResult(0, 0, 0, [new SkippedItem(@"C:\", SkipReason.InUse)], WasCancelled: false);
        var main = new MainViewModel(_computer);
        main.Selection.IsTempSelected = false;
        main.Selection.AreCrashReportsSelected = false;
        main.Selection.IsRecycleBinSelected = true;
        Assert.All(main.Selection.Browsers, browser => browser.IsCacheSelected = false);

        var preview = await ViewModelTests.PreviewAsync(main);
        Assert.Equal(("Mindestens 5 MB gefunden", "Mindestens 5 MB"), (preview.Title, preview.Summary));
        Assert.Equal(
            ["Ordner samt Inhalt, 5 MB", "Ordner samt Inhalt, Größe unbekannt"],
            Assert.Single(preview.Groups).Items.Select(item => item.Detail));

        var cleaning = await CleanAsync(main, preview);
        Assert.Equal(
            [
                "Papierkorb auf E: bleibt stehen, weil RRCleaner auf diesem Laufwerk nichts löscht",
                "Papierkorb auf C: bleibt ganz stehen, weil ein Programm darin etwas geöffnet hat",
            ],
            cleaning.Skipped.Select(row => row.Text));
    });

    [Fact]
    public Task Closing_the_window_finishes_the_current_item_first() => TestApp.RunAsync(async () =>
    {
        using var isCancelled = new ManualResetEventSlim();
        using var mayFinish = new ManualResetEventSlim();
        _computer.CleanerResults["user.temp"] = (_, cancellationToken) =>
        {
            cancellationToken.WaitHandle.WaitOne();
            isCancelled.Set();
            mayFinish.Wait(TestContext.Current.CancellationToken);
            return new CleaningResult(1, 0, 1, [], WasCancelled: true);
        };
        var main = new MainViewModel(_computer);
        var window = new MainWindow { DataContext = main };
        var closed = new TaskCompletionSource();
        window.Closed += (_, _) => closed.SetResult();
        window.Show();
        (await ViewModelTests.PreviewAsync(main)).Delete.Execute(null);

        window.Close();
        window.Close();
        await Task.Run(() => isCancelled.Wait(TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
        Assert.False(closed.Task.IsCompleted);

        mayFinish.Set();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(["user.temp"], _computer.Cleaned.Keys);
    });

    /// <summary>Only cookies can be selected.</summary>
    private MainViewModel CreateForCookies()
    {
        var main = new MainViewModel(_computer);
        main.Selection.IsTempSelected = false;
        main.Selection.AreCrashReportsSelected = false;
        Assert.All(main.Selection.Browsers, browser => browser.IsCacheSelected = false);
        return main;
    }

    internal static async Task<CleaningViewModel> CleanAsync(MainViewModel main, PreviewViewModel preview)
    {
        Assert.True(preview.CanDelete);
        preview.Delete.Execute(null);
        var cleaning = Assert.IsType<CleaningViewModel>(main.Page);
        await WaitAsync(cleaning);
        return cleaning;
    }

    private static async Task WaitAsync(CleaningViewModel cleaning)
    {
        while (cleaning.IsCleaning)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }
}
