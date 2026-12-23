using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Windows;
using Xunit;

namespace RRCleaner.Core.Tests.Analysis;

public sealed class FolderAnalyzerTests : IDisposable
{
    private static readonly TimeSpan Day = TimeSpan.FromHours(24);

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Finds_content_with_folders_after_their_content_but_not_the_target()
    {
        var target = _folder.AddFolder("Temp");
        var top = _folder.AddFile(@"Temp\top.txt", "12345");
        var inner = _folder.AddFile(@"Temp\sub\inner.txt", "123");
        var empty = _folder.AddFolder(@"Temp\sub\empty");
        _folder.AddFile(@"Temp2\neighbour.txt");

        var found = Analyze(target).Cast<FoundItem>().ToList();

        Assert.Equal([top, inner, empty, _folder.PathOf(@"Temp\sub")], found.Select(item => item.Location));
        Assert.Equal([5L, 3L, 0L, 0L], found.Select(item => item.SizeInBytes));
        Assert.Equal([false, false, true, true], found.Select(item => item.IsDirectory));
        Assert.Equal(4, found.Select(item => item.Version.FileId).Distinct().Count());
        Assert.Equal(File.GetLastWriteTimeUtc(top).ToFileTimeUtc(), found[0].Version.LastWriteTime);
    }

    [Fact]
    public void Never_follows_a_junction_and_keeps_the_folders_above_it()
    {
        var target = _folder.AddFolder("Temp");
        _folder.AddFile(@"Outside\precious.txt");
        var old = _folder.AddFile(@"Temp\sub\old.txt");
        var junction = _folder.AddJunction(@"Temp\sub\link", _folder.PathOf("Outside"));

        var entries = Analyze(target);

        Assert.Equal(
            [(old, null), (junction, SkipReason.Redirected)],
            entries.Select(entry => (entry.Location, (entry as SkippedItem)?.Reason)).OrderBy(entry => entry.Reason));
    }

    [Theory]
    [InlineData(@"link")]
    [InlineData(@"link\Temp")]
    public void Skips_the_whole_target_if_the_way_to_it_is_redirected(string target)
    {
        _folder.AddFile(@"Outside\Temp\precious.txt");
        var junction = _folder.AddJunction("link", _folder.PathOf("Outside"));

        var entry = Assert.Single(Analyze(_folder.PathOf(target)));

        Assert.Equal(new SkippedItem(junction, SkipReason.Redirected), entry);
    }

    [Fact]
    public void Skips_new_files_even_with_an_old_write_date()
    {
        var target = _folder.AddFolder("Temp");
        var file = _folder.AddFile(@"Temp\unpacked.txt");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddYears(-1));
        File.SetCreationTimeUtc(file, DateTime.UtcNow.AddYears(-1));

        Assert.Equal([new SkippedItem(file, SkipReason.TooRecent)], Analyze(target, Day));
    }

    [Fact]
    public void Skips_files_from_the_future_and_the_folder_around_them()
    {
        var target = _folder.AddFolder("Temp");
        var file = _folder.AddFile(@"Temp\sub\future.txt");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddYears(1));

        Assert.Equal([new SkippedItem(file, SkipReason.TooRecent)], Analyze(target, Day, TimeSpan.FromDays(2)));
    }

    [Theory]
    [InlineData(23, false)]
    [InlineData(25, true)]
    public void Applies_the_minimum_age_to_files_and_folders(int ageInHours, bool isFound)
    {
        var target = _folder.AddFolder("Temp");
        _folder.AddFile("Temp\\file.txt");
        _folder.AddFolder(@"Temp\empty");

        var entries = Analyze(target, Day, TimeSpan.FromHours(ageInHours));

        Assert.Equal(2, entries.Count);
        Assert.All(entries, entry => Assert.Equal(isFound, entry is FoundItem));
    }

    [Fact]
    public void Shows_what_the_deletion_would_refuse()
    {
        var target = _folder.AddFolder("Temp");
        var mail = _folder.AddFile(@"Temp\sub\Archiv.PST");
        var key = _folder.AddFolder(@"Temp\.ssh");
        _folder.AddFile(@"Temp\.ssh\id_ed25519");
        var readOnly = _folder.AddFile(@"Temp\fixed.txt");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);

        Assert.Equal(
            [
                new SkippedItem(key, SkipReason.Protected),
                new SkippedItem(readOnly, SkipReason.ReadOnly),
                new SkippedItem(mail, SkipReason.Protected),
            ],
            Analyze(target));
    }

    [Fact]
    public void Ignores_a_missing_target()
    {
        Assert.Empty(Analyze(_folder.PathOf("missing")));
    }

    [Fact]
    public void Lists_files_that_are_in_use_and_folders_with_many_files()
    {
        var target = _folder.AddFolder("Temp");
        for (var i = 0; i < 2000; i++)
        {
            _folder.AddFile($@"Temp\file with a rather long name {i}.txt");
        }

        using var locked = new FileStream(
            _folder.PathOf(@"Temp\locked.txt"), FileMode.Create, FileAccess.Write, FileShare.None);

        Assert.Equal(2001, Analyze(target).Count);
    }

    private static IReadOnlyList<AnalysisEntry> Analyze(
        string target, TimeSpan minimumAge = default, TimeSpan timeOffset = default) =>
        new FolderAnalyzer(
            new FolderTarget("test", () => [target], minimumAge),
            new Lazy<TargetRules>(() => new TargetRules(readRestartList: () => RestartList.Empty)),
            new ShiftedTime(timeOffset))
            .Analyze(TestContext.Current.CancellationToken);
}
