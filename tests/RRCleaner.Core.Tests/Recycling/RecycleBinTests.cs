using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Exclusions;
using RRCleaner.Core.Recycling;
using RRCleaner.Core.Windows;
using Xunit;

namespace RRCleaner.Core.Tests.Recycling;

/// <summary>Works with a made-up recycle bin, because tests must never empty the real one.</summary>
public class RecycleBinTests
{
    private static readonly RecycledItem Letter = new(@"C:\Users\Kim\Desktop\Brief.docx", 10, @"C:\$Recycle.Bin\S-1\$R1.docx", 1);
    private static readonly RecycledItem Folder = new(@"C:\Users\Kim\Desktop\Fotos", 500, @"C:\$Recycle.Bin\S-1\$R2", 2);
    private static readonly RecycledItem Film = new(@"D:\Film.mp4", 9000, @"D:\$Recycle.Bin\S-1\$R3.mp4", 3);
    private static readonly RecycledItem OnStick = new(@"E:\Notiz.txt", 1, @"E:\$Recycle.Bin\S-1\$R4.txt", 4);

    private readonly FakeRecycleBin _bin = new(Letter, Folder, Film, OnStick);
    private readonly Lazy<TargetRules> _rules;
    private RestartList? _restartList = RestartList.Empty;

    public RecycleBinTests() => _rules = new(() =>
        new TargetRules(isSupportedDrive: drive => drive != @"E:\", readRestartList: () => _restartList));

    [Fact]
    public void Lists_only_local_drives()
    {
        Assert.Equal([Letter, Folder, Film, new SkippedItem(@"E:\", SkipReason.UnsupportedDrive)], Analyze());
    }

    [Fact]
    public void Offers_nothing_if_Windows_counts_more_than_it_lists()
    {
        _bin.Hidden = 1;

        Assert.All(Analyze(), entry => Assert.IsType<SkippedItem>(entry));
    }

    [Fact]
    public void Empties_the_confirmed_drives()
    {
        var result = Clean();

        Assert.Equal((3, 9510L), (result.DeletedFiles, result.FreedBytes));
        Assert.Empty(result.Skipped);
        Assert.Equal([OnStick], _bin.Items);
    }

    // T43, T44
    [Theory]
    [InlineData(@"\??\C:\$Recycle.Bin\S-1\$R1.docx")]
    [InlineData(@"!\??\c:\$recycle.bin\S-1\$R2\inner.jpg")]
    public void Keeps_everything_on_a_drive_if_Windows_needs_an_item_for_the_next_restart(string entry)
    {
        var items = Analyze().OfType<FoundItem>().ToList();
        _restartList = RestartList.Parse([entry, ""]);

        Assert.Contains(new SkippedItem(@"C:\", SkipReason.NeededForRestart), Analyze());
        var result = Clean(items);

        Assert.Equal([new SkippedItem(@"C:\", SkipReason.NeededForRestart)], result.Skipped);
        Assert.Equal([Letter, Folder, OnStick], _bin.Items);
    }

    // T44
    [Fact]
    public void Keeps_everything_if_the_list_for_the_restart_is_unreadable()
    {
        var items = Analyze().OfType<FoundItem>().ToList();
        _restartList = null;

        Assert.All(Analyze(), entry => Assert.IsType<SkippedItem>(entry));
        Assert.Equal(0, Clean(items).DeletedFiles);
        Assert.Equal([Letter, Folder, Film, OnStick], _bin.Items);
    }

    // T41
    [Fact]
    public void Keeps_everything_on_a_drive_that_changed_since_the_preview()
    {
        var items = Analyze().OfType<FoundItem>().ToList();
        var added = Letter with { StoredAt = @"C:\$Recycle.Bin\S-1\$R5.docx" };
        _bin.Items.Add(added);

        var result = Clean(items);

        Assert.Equal(1, result.DeletedFiles);
        Assert.Equal([new SkippedItem(@"C:\", SkipReason.Changed)], result.Skipped);
        Assert.Equal([Letter, Folder, OnStick, added], _bin.Items);
    }

    [Fact]
    public void Keeps_everything_on_a_drive_if_the_user_took_an_item_out()
    {
        Assert.Equal(1, Clean([Letter, Film]).DeletedFiles);
        Assert.Contains(Folder, _bin.Items);
        Assert.Contains(Letter, _bin.Items);
    }

    // T41
    [Theory]
    [InlineData(@"C:\Users\Kim\Desktop")]
    [InlineData(@"C:\Users\Kim\Desktop\Fotos\Hochzeit")]
    public void Keeps_everything_on_a_drive_with_an_exclusion(string excluded)
    {
        var result = Clean(exclusions: [Exclusion.TryCreate(ExclusionKind.Folder, excluded)!]);

        Assert.Equal(1, result.DeletedFiles);
        Assert.Equal([new SkippedItem(@"C:\", SkipReason.Excluded)], result.Skipped);
        Assert.Contains(Letter, _bin.Items);
    }

    [Fact]
    public void Counts_only_what_is_gone_after_an_error()
    {
        _bin.OnEmpty = drive =>
        {
            _bin.Items.Remove(Letter);
            throw new IOException();
        };

        var result = Clean();

        Assert.Equal((1, 10L), (result.DeletedFiles, result.FreedBytes));
        Assert.Contains(new SkippedItem(Folder.Location, SkipReason.Refused), result.Skipped);
    }

    // T40
    [Fact]
    public void Keeps_everything_on_a_drive_with_an_open_file()
    {
        _bin.OpenItem = Folder;

        var result = Clean();

        Assert.Equal(1, result.DeletedFiles);
        Assert.Equal([new SkippedItem(@"C:\", SkipReason.InUse)], result.Skipped);
        Assert.Equal([Letter, Folder, OnStick], _bin.Items);
    }

    // T42
    [Fact]
    public void Does_not_count_what_is_still_on_the_disk()
    {
        _bin.LeftOnDisk.Add(Letter);

        var result = Clean();

        Assert.Equal((2, 9500L), (result.DeletedFiles, result.FreedBytes));
        Assert.Equal([new SkippedItem(Letter.Location, SkipReason.Refused)], result.Skipped);
        Assert.DoesNotContain(Letter, _bin.Items);
    }

    [Fact]
    public void Says_that_the_result_is_unknown_if_it_cannot_be_checked()
    {
        _bin.OnEmpty = drive =>
        {
            _bin.Items.RemoveAll(item => item.Drive == drive);
            _bin.CannotBeListed = true;
        };

        var result = Clean([Letter, Folder]);

        Assert.Equal((0, 0L), (result.DeletedFiles, result.FreedBytes));
        Assert.Equal([new SkippedItem(@"C:\", SkipReason.Unknown)], result.Skipped);
    }

    [Fact]
    public void Stops_before_the_next_drive()
    {
        using var cancellation = new CancellationTokenSource();
        _bin.OnEmpty = drive =>
        {
            _bin.Items.RemoveAll(item => item.Drive == drive);
            cancellation.Cancel();
        };

        var result = new RecycleBinCleaner(_bin, _rules).Clean([Letter, Folder, Film], [], cancellation.Token);

        Assert.True(result.WasCancelled);
        Assert.Equal(2, result.DeletedFiles);
        Assert.Contains(Film, _bin.Items);
    }

    [Fact]
    public void The_real_recycle_bin_can_be_read()
    {
        var bin = new RecycleBin();

        Assert.All(bin.List(), item => Assert.True(Path.IsPathFullyQualified(item.Location)));
        Assert.True(bin.Count(@"C:\") >= 0);
        Assert.Throws<ArgumentException>(() => bin.Empty(""));
    }

    private IReadOnlyList<AnalysisEntry> Analyze() =>
        new RecycleBinAnalyzer(_bin, _rules).Analyze(TestContext.Current.CancellationToken);

    private CleaningResult Clean(IEnumerable<FoundItem>? items = null, IReadOnlyList<Exclusion>? exclusions = null) =>
        new RecycleBinCleaner(_bin, _rules).Clean(
            items ?? Analyze().OfType<FoundItem>(), exclusions ?? [], TestContext.Current.CancellationToken);
}
