using RRCleaner.App.ViewModels;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Exclusions;
using Xunit;

namespace RRCleaner.App.Tests;

/// <summary>Targets that need the helper with administrator rights.</summary>
public sealed class WindowsTests : IDisposable
{
    private readonly FakeComputer _computer = new();
    private readonly FakeHelper _helper;

    public WindowsTests()
    {
        _helper = new FakeHelper(_computer);
        _computer.OnHelperStart = () => _helper;
    }

    public void Dispose() => _helper.Dispose();

    [Fact]
    public Task The_helper_starts_only_after_an_explanation() => TestApp.RunAsync(async () =>
    {
        var main = Create();
        Assert.Equal("Für die Windows-Dateien fragt Windows nach Adminrechten.", main.Selection.Hint);
        main.Selection.Start.Execute(null);
        var question = Assert.IsType<AdministratorViewModel>(main.Page);
        Assert.True(main.IsCleaning);

        question.Back.Execute(null);
        Assert.Same(main.Selection, main.Page);
        Assert.Equal(0, _computer.HelperStarts);

        var preview = await PreviewAsync(main);
        Assert.Equal(1, _computer.HelperStarts);
        Assert.Equal(
            ["Temporäre Dateien von Windows", "Absturzberichte von Windows"], preview.Groups.Select(group => group.Name));
        Assert.Equal(
            "Temporäre Dateien von Windows: 1 Eintrag, noch keine 24 Stunden alt", Assert.Single(preview.Staying).Text);
    });

    [Theory]
    [InlineData(SkipReason.TooRecent, "1 Eintrag, noch keine sieben Tage alt")]
    [InlineData(SkipReason.UpdatePending, "bleiben stehen, weil Windows ein Update noch nicht fertig installiert hat")]
    [InlineData(SkipReason.UpdateNeedsRestart, "bleiben stehen, weil Windows für ein Update noch einen Neustart braucht")]
    [InlineData(
        SkipReason.UpdatesDisabled,
        "bleiben stehen, weil Windows Update abgeschaltet ist und nicht sagen kann, was es noch braucht")]
    [InlineData(SkipReason.UnknownUpdates, "bleiben stehen, weil unklar ist, was Windows Update noch braucht")]
    public Task Says_why_leftovers_of_updates_stay(SkipReason reason, string text) => TestApp.RunAsync(async () =>
    {
        _computer.Updates = [new SkippedItem(@"C:\Windows\SoftwareDistribution\Download", reason)];

        var preview = await PreviewAsync(Create());

        Assert.Equal($"Reste von Windows-Updates: {text}", preview.Staying[^1].Text);
    });

    [Fact]
    public Task Deletes_leftovers_of_updates_with_the_helper() => TestApp.RunAsync(async () =>
    {
        const string Update = @"C:\Windows\SoftwareDistribution\Download\Install\old.exe";
        _computer.Updates = [new FoundItem(Update, 100 << 20, IsDirectory: false, default)];
        var main = Create();
        main.Selection.IsWindowsTempSelected = main.Selection.AreWindowsCrashReportsSelected = false;
        Assert.True(main.Selection.NeedsAdministrator);

        await CleaningTests.CleanAsync(main, await PreviewAsync(main));

        Assert.Equal(Update, Assert.Single(_computer.Cleaned["windows.updates"]).Location);
    });

    /// <summary>The helper can only delete everything that it has found for a target.</summary>
    [Fact]
    public Task No_target_of_Windows_offers_single_items() => TestApp.RunAsync(async () =>
    {
        _computer.Updates =
        [
            new FoundItem(@"C:\Windows\SoftwareDistribution\Download\a.cab", 100 << 20, IsDirectory: false, default),
            new FoundItem(@"C:\Windows\SoftwareDistribution\Download\b.cab", 50 << 20, IsDirectory: false, default),
        ];
        var main = Create();

        var preview = await PreviewAsync(main);

        Assert.Equal(SystemTargets.All, preview.Groups.Select(group => group.CleanerId));
        Assert.All(preview.Groups, group =>
        {
            Assert.All(group.Items, item => Assert.Equal((false, null, ""), (item.CanSelect, item.KeepAlways, item.KeepText)));
            Assert.StartsWith("Dieser Bereich geht nur im Ganzen.", group.Note, StringComparison.Ordinal);
        });

        // An exclusion of a single item keeps the whole target.
        _computer.Saved = [.. preview.Groups.Select(group => Exclusion.ForFile(group.Items[0].Name))];
        preview = await PreviewAsync(Create());
        Assert.Equal(SystemTargets.All, preview.Groups.Select(group => group.CleanerId));
        Assert.All(preview.Groups, group => Assert.Equal(0, group.Count));
        Assert.False(preview.CanDelete);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Does_not_claim_that_nothing_was_found_without_a_check(bool isAsked) => TestApp.RunAsync(async () =>
    {
        _computer.OnHelperStart = () => null;
        var main = Create();
        main.Selection.Start.Execute(null);
        var question = Assert.IsType<AdministratorViewModel>(main.Page);
        (isAsked ? question.Continue : question.LeaveOut).Execute(null);
        var preview = Assert.IsType<PreviewViewModel>(main.Page);
        await ViewModelTests.WaitAsync(preview);

        Assert.Equal("Windows-Dateien nicht geprüft", preview.Title);
        Assert.False(preview.CanDelete);
    });

    [Fact]
    public Task Without_a_target_of_Windows_nobody_is_asked() => TestApp.RunAsync(async () =>
    {
        var main = new MainViewModel(_computer);

        await ViewModelTests.PreviewAsync(main);

        Assert.Equal(0, _computer.HelperStarts);
        Assert.Equal("Dafür sind keine Adminrechte nötig.", main.Selection.Hint);
    });

    [Fact]
    public Task Deletes_with_the_helper_and_then_ends_it() => TestApp.RunAsync(async () =>
    {
        var main = Create();
        var preview = await PreviewAsync(main);
        Assert.All(preview.Groups.SelectMany(group => group.Items), item => Assert.False(item.CanSelect));

        var cleaning = await CleaningTests.CleanAsync(main, preview);

        Assert.True(_helper.IsDisposed);
        Assert.Equal(
            [@"C:\Windows\Temp\setup\a.log", @"C:\Windows\Temp\b.log", @"C:\Windows\Temp\setup"],
            _computer.Cleaned["windows.temp"].Select(item => item.Location));
        Assert.Equal([@"C:\Windows\MEMORY.DMP"], _computer.Cleaned["windows.crashreports"].Select(item => item.Location));
        Assert.Equal("1,9 GB frei geworden", cleaning.Title);
    });

    [Fact]
    public Task An_exclusion_keeps_the_whole_target() => TestApp.RunAsync(async () =>
    {
        _computer.Saved = [Exclusion.ForFile(@"C:\Windows\Temp\b.log")];
        var main = Create();
        var preview = await PreviewAsync(main);
        Assert.Equal(0, preview.Groups[0].Count);
        Assert.All(preview.Groups[0].Items, item => Assert.Equal("Bleibt", item.KeepText));

        await CleaningTests.CleanAsync(main, preview);

        Assert.Equal(["windows.crashreports"], _computer.Cleaned.Keys);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Everything_else_works_without_administrator_rights(bool isAsked) => TestApp.RunAsync(async () =>
    {
        _computer.OnHelperStart = () => null;
        var main = Create();
        main.Selection.IsTempSelected = true;
        main.Selection.Start.Execute(null);
        var question = Assert.IsType<AdministratorViewModel>(main.Page);
        (isAsked ? question.Continue : question.LeaveOut).Execute(null);
        var preview = Assert.IsType<PreviewViewModel>(main.Page);
        await ViewModelTests.WaitAsync(preview);

        Assert.Equal(isAsked ? 1 : 0, _computer.HelperStarts);
        Assert.Equal("Temporäre Dateien", Assert.Single(preview.Groups).Name);
        Assert.True(preview.CanDelete);

        // Only this button may bring up the question again.
        preview.Restart.Execute(null);
        await ViewModelTests.WaitAsync(preview);
        Assert.Equal(isAsked ? 1 : 0, _computer.HelperStarts);
        _computer.OnHelperStart = () => _helper;
        var reason = isAsked ? "weil Adminrechte fehlen" : "weil du es ausgelassen hast";
        preview.Staying.Single(item => item.Text == $"Alles unter „Windows“, {reason}").Retry!.Execute(null);
        await ViewModelTests.WaitAsync(preview);
        Assert.Equal(3, preview.Groups.Count);
    });

    [Fact]
    public Task A_helper_that_does_not_start_is_reported() => TestApp.RunAsync(async () =>
    {
        _computer.OnHelperStart = () => throw new IOException();

        var preview = await PreviewAsync(Create());
        AssertReported();

        // Checking again without the question keeps the reason.
        preview.Restart.Execute(null);
        await ViewModelTests.WaitAsync(preview);
        Assert.Equal(1, _computer.HelperStarts);
        AssertReported();

        void AssertReported() => Assert.Equal(
            "Alles unter „Windows“, weil sich das Hilfsprogramm nicht starten ließ. Hast du die ZIP-Datei ganz entpackt? "
                + "Vielleicht hat auch dein Virenschutz „RRCleaner.Helper.exe“ blockiert oder entfernt.",
            Assert.Single(preview.Staying).Text);
    });

    [Fact]
    public Task The_preview_expires_with_the_helper() => TestApp.RunAsync(async () =>
    {
        var preview = await PreviewAsync(Create());
        Assert.True(preview.CanDelete);

        _helper.End();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.True(preview.IsExpired);
        Assert.False(preview.CanDelete);

        using var second = new FakeHelper(_computer);
        _computer.OnHelperStart = () => second;
        preview.Restart.Execute(null);
        await ViewModelTests.WaitAsync(preview);
        Assert.False(preview.IsExpired);
        Assert.True(preview.CanDelete);

        // Another check goes on with the same helper.
        preview.Restart.Execute(null);
        await ViewModelTests.WaitAsync(preview);
        Assert.Equal(2, _computer.HelperStarts);
    });

    [Fact]
    public Task Leaving_the_preview_ends_the_helper() => TestApp.RunAsync(async () =>
    {
        var main = Create();
        await PreviewAsync(main);

        main.ShowExclusions.Execute(null);

        Assert.True(_helper.IsDisposed);
    });

    /// <summary>Only targets of Windows are selected.</summary>
    private MainViewModel Create()
    {
        var main = new MainViewModel(_computer);
        main.Selection.IsTempSelected = false;
        main.Selection.AreCrashReportsSelected = false;
        Assert.All(main.Selection.Browsers, browser => browser.IsCacheSelected = false);
        return main;
    }

    private static async Task<PreviewViewModel> PreviewAsync(MainViewModel main)
    {
        main.Selection.Start.Execute(null);
        Assert.IsType<AdministratorViewModel>(main.Page).Continue.Execute(null);
        var preview = Assert.IsType<PreviewViewModel>(main.Page);
        await ViewModelTests.WaitAsync(preview);
        return preview;
    }
}
