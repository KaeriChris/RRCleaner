using RRCleaner.App.ViewModels;
using RRCleaner.Core.Backups;
using RRCleaner.Core.Browsers;
using Xunit;

namespace RRCleaner.App.Tests;

public class BackupsTests
{
    private readonly FakeComputer _computer = new();

    [Fact]
    public Task Saves_only_the_selected_browsers() => TestApp.RunAsync(async () =>
    {
        var page = Open(out _);
        Assert.Equal(["Chrome", "Brave", "Firefox"], page.Rows.Select(row => row.Name));
        Assert.False(page.CanSave);
        page.Rows[0].IsSelected = page.Rows[2].IsSelected = true;
        Assert.True(page.CanSave);

        await page.SaveAsync(@"D:\Sicherungen");

        Assert.Equal(["Create Chrome", "Create Firefox"], _computer.BackupCalls);
        Assert.Equal(["Chrome ist gesichert", "Firefox ist gesichert"], page.Messages.Select(message => message.Title));
        Assert.Equal(@"D:\Sicherungen\Chrome.rrbackup", page.Messages[0].Text);
        Assert.Null(page.Messages[0].Hint);
        Assert.NotNull(page.Messages[1].Hint);
    });

    [Fact]
    public Task Restores_only_after_a_confirmation() => TestApp.RunAsync(async () =>
    {
        var page = Open(out _);
        await page.OpenAsync("file");
        Assert.True(page.HasChosen);
        Assert.Empty(_computer.BackupCalls);

        page.Discard.Execute(null);
        await page.RestoreAsync();
        Assert.Empty(_computer.BackupCalls);

        await page.OpenAsync("file");
        await page.RestoreAsync();
        Assert.Equal(["Restore Brave"], _computer.BackupCalls);
        Assert.False(page.HasChosen);
        Assert.Equal("Brave", Assert.Single(page.Remains).Name);
    });

    [Fact]
    public Task Former_state_is_only_removed_after_a_confirmation() => TestApp.RunAsync(async () =>
    {
        _computer.Remains[Browser.Edge] = new BackupRemains(true, false, true);
        var page = Open(out _);
        var row = Assert.Single(page.Remains);
        Assert.True(row.CanUndo && row.CanRemove);

        row.AskRemove.Execute(null);
        Assert.True(row.IsAsking && !row.CanUndo);
        row.Keep.Execute(null);
        Assert.Empty(_computer.BackupCalls);

        _computer.AreExclusionsBroken = true;
        await page.RemoveAsync(Browser.Edge);
        Assert.Empty(_computer.BackupCalls);

        _computer.AreExclusionsBroken = false;
        await page.RemoveAsync(Browser.Edge);
        Assert.Equal(["Remove Edge"], _computer.BackupCalls);
        Assert.False(page.HasRemains);
    });

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public Task After_an_interruption_only_the_way_back_is_offered(bool hasRemnant, bool hasCurrent) => TestApp.RunAsync(() =>
    {
        _computer.Remains[Browser.Chrome] = new BackupRemains(true, hasRemnant, hasCurrent);

        var row = Assert.Single(Open(out _).Remains);

        Assert.True(row.CanUndo);
        Assert.False(row.CanRemove);
        Assert.StartsWith("Die Wiederherstellung wurde unterbrochen.", row.Text, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Problems_are_explained() => TestApp.RunAsync(async () =>
    {
        var page = Open(out _);
        await page.OpenAsync("file");
        _computer.BackupProblem = BackupProblem.BrowserRunning;

        await page.RestoreAsync();
        Assert.Equal("Brave wurde nicht wiederhergestellt", Assert.Single(page.Messages).Title);
        Assert.True(page.HasChosen);

        await page.OpenAsync("file");
        Assert.False(page.HasChosen);
        Assert.Equal("Diese Datei lässt sich nicht verwenden", Assert.Single(page.Messages).Title);
        Assert.All(
            Enum.GetValues<BackupProblem>().Except([BackupProblem.Refused]),
            problem => Assert.NotEqual(Texts.Describe(BackupProblem.Refused), Texts.Describe(problem)));
    });

    [Fact]
    public Task Closing_the_window_cancels_first() => TestApp.RunAsync(async () =>
    {
        var page = Open(out var main);
        page.Rows[0].IsSelected = page.Rows[1].IsSelected = true;
        _computer.DuringBackup = token => token.WaitHandle.WaitOne(TimeSpan.FromSeconds(20));
        var isClosed = false;

        var saving = page.SaveAsync("folder");
        Assert.True(page.IsWorking);
        Assert.False(main.CanNavigate);
        Assert.False(main.TryClose(() => isClosed = true));
        await saving;

        Assert.True(isClosed);
        Assert.True(main.CanNavigate);
        Assert.Equal(["Create Chrome"], _computer.BackupCalls);
        Assert.True(main.TryClose(() => { }));
    });

    private BackupsViewModel Open(out MainViewModel main)
    {
        main = new MainViewModel(_computer);
        main.ShowBackups.Execute(null);
        return Assert.IsType<BackupsViewModel>(main.Page);
    }
}
