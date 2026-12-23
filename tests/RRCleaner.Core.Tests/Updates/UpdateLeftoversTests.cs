using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Windows;
using Xunit;

namespace RRCleaner.Core.Tests.Updates;

/// <summary>Rule C8 in a folder of its own that looks like the one of Windows Update.</summary>
public sealed class UpdateLeftoversTests : IDisposable
{
    private static readonly ShiftedTime InTenDays = new(TimeSpan.FromDays(10));

    private readonly TestFolder _folder = new();
    private readonly string _target;
    private SkipReason? _obstacle;
    private int _warnings;

    public UpdateLeftoversTests() => _target = _folder.AddFolder("Download");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Deletes_old_entries_but_keeps_the_collecting_folders()
    {
        AddUpdates();

        var entries = Analyze();
        var result = Clean(entries);

        Assert.DoesNotContain(entries, entry => entry is SkippedItem);
        Assert.Empty(result.Skipped);
        Assert.Equal((6, 3), (result.DeletedFiles, result.DeletedFolders));
        Assert.Equal(["Download", @"Download\Install", @"Download\SharedFileCache"], _folder.List());
    }

    [Fact]
    public void The_real_target_is_only_the_folder_for_downloads()
    {
        var target = FolderTarget.OfSystem(SystemFolders.OfThisComputer()).Single(target => target.Id == SystemTargets.Updates);

        Assert.Equal(
            [Path.Join(KnownFolder.GetPath(KnownFolder.Windows), @"SoftwareDistribution\Download")], target.GetFolders());
        Assert.Null(target.Files);
        Assert.NotNull(target.FindObstacle);
    }

    // T45
    [Theory]
    [InlineData(SkipReason.UpdatePending)]
    [InlineData(SkipReason.UpdateNeedsRestart)]
    [InlineData(SkipReason.UpdatesDisabled)]
    [InlineData(SkipReason.UnknownUpdates)]
    public void An_obstacle_keeps_everything(SkipReason reason)
    {
        AddUpdates();
        var before = _folder.List().ToList();
        var found = Analyze();

        _obstacle = reason;
        Assert.Equal([new SkippedItem(_target, reason)], Analyze());
        var result = Clean(found);

        Assert.Equal(before, _folder.List());
        Assert.Equal(found.Count, result.Skipped.Count);
        Assert.All(result.Skipped, item => Assert.Equal(reason, item.Reason));
    }

    // T45
    [Fact]
    public void An_error_keeps_everything()
    {
        AddUpdates();
        var target = Target() with { FindObstacle = () => throw new IOException() };

        Assert.Equal(
            [new SkippedItem(_target, SkipReason.UnknownUpdates)],
            new FolderAnalyzer(target, Rules(), InTenDays).Analyze(TestContext.Current.CancellationToken));
        var result = Clean(Analyze(), Cleaner(target));

        Assert.Equal(0, result.DeletedFiles + result.DeletedFolders);
        Assert.Contains(result.Skipped, item => item.Reason == SkipReason.UnknownUpdates);
    }

    // T47
    [Fact]
    public void Stops_as_soon_as_an_installation_begins()
    {
        AddUpdates();
        var isFirst = true;
        var cleaner = Cleaner(beforeDeletion: _ =>
        {
            if (isFirst)
            {
                isFirst = false;
                _obstacle = SkipReason.UpdatePending;

                // Until the cleaner must have heard of it. On a busy computer, the answer itself can take a while to
                // get there: 500 ms were once too short.
                Assert.True(SpinWait.SpinUntil(() => _warnings > 0, TimeSpan.FromSeconds(20)));
                Thread.Sleep(5000);
            }
        });

        var result = Clean(Analyze(), cleaner);

        Assert.Equal(1, result.DeletedFiles);
        Assert.Equal(0, result.DeletedFolders);
        Assert.NotEmpty(result.Skipped);
        Assert.All(result.Skipped, item => Assert.Equal(SkipReason.UpdatePending, item.Reason));
        Assert.True(File.Exists(_folder.PathOf(@"Download\extracted\deep\b.cab")));
    }

    // T47
    [Fact]
    public void Stops_if_the_questions_in_the_background_never_get_to_run()
    {
        AddUpdates();
        var found = Analyze();
        var time = new JumpingTime();
        var cleaner = new FolderCleaner(Target(), Rules(), _ => false, time)
        {
            WatchScheduler = new IdleScheduler(),
            BeforeDeletion = _ => time.Jump = TimeSpan.FromSeconds(12),
        };

        var result = Clean(found, cleaner);

        Assert.Equal((1, 0), (result.DeletedFiles, result.DeletedFolders));
        Assert.NotEmpty(result.Skipped);
        Assert.All(result.Skipped, item => Assert.Equal(SkipReason.UnknownUpdates, item.Reason));
    }

    [Fact]
    public void A_cancellation_while_Windows_does_not_answer_ends_the_work()
    {
        AddUpdates();
        var found = Analyze();
        using var never = new ManualResetEventSlim();
        var target = Target() with
        {
            FindObstacle = () =>
            {
                never.Wait(TestContext.Current.CancellationToken);
                return null;
            },
        };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var result = Cleaner(target).Clean(found.OfType<FoundItem>(), [], cancellation.Token);

        Assert.True(result.WasCancelled);
        Assert.Equal(0, result.DeletedFiles);
        never.Set();
    }

    // T48
    [Fact]
    public void Something_too_recent_keeps_its_whole_entry()
    {
        AddUpdates();
        Thread.Sleep(2000);
        var before = DateTimeOffset.UtcNow;
        _folder.AddFile(@"Download\extracted\deep\new.cab");
        _folder.AddFile(@"Download\Install\new.exe");

        // Seven days later, the new files are a moment too young.
        var now = new ShiftedTime(before + TimeSpan.FromDays(7) - TimeSpan.FromSeconds(1) - DateTimeOffset.UtcNow);
        var entries = new FolderAnalyzer(Target(), Rules(), now).Analyze(TestContext.Current.CancellationToken);

        Assert.Equal(
            [@"Install\old.exe", @"SharedFileCache\abc", @"SharedFileCache\abc\c.bin", "hash1", "hash2"],
            entries.OfType<FoundItem>().Select(Name).Order(StringComparer.Ordinal));
        Assert.Contains(
            new SkippedItem(_folder.PathOf(@"Download\extracted\a.cab"), SkipReason.PartOfUpdate), entries);
        Assert.Contains(
            new SkippedItem(_folder.PathOf(@"Download\Install\new.exe"), SkipReason.TooRecent), entries);
        Assert.DoesNotContain(entries, entry => Name(entry) is "Install" or "SharedFileCache");
    }

    // T48: whatever happens after the preview
    [Theory]
    [InlineData("new")]
    [InlineData("changed")]
    [InlineData("open")]
    [InlineData("restart")]
    [InlineData("junction")]
    public void A_change_after_the_preview_keeps_the_whole_entry(string change)
    {
        AddUpdates();
        var found = Analyze();
        var file = _folder.PathOf(@"Download\extracted\deep\b.cab");
        IDisposable? open = null;
        var list = RestartList.Empty;
        switch (change)
        {
            case "new":
                _folder.AddFile(@"Download\extracted\deep\new.cab");
                break;
            case "changed":
                File.AppendAllText(file, "more");
                break;
            case "open":
                open = File.OpenRead(file);
                break;
            case "restart":
                list = RestartList.Parse([@"\??\" + file, ""])!;
                break;
            case "junction":
                _folder.AddJunction(@"Download\extracted\deep\link", _folder.AddFolder("Outside"));
                break;
        }

        CleaningResult result;
        using (open)
        {
            result = Clean(found, new FolderCleaner(Target(), Rules(() => list), _ => false, InTenDays));
        }

        Assert.Equal((4, 1), (result.DeletedFiles, result.DeletedFolders));
        Assert.True(File.Exists(file));
        Assert.True(File.Exists(_folder.PathOf(@"Download\extracted\a.cab")));
        Assert.Equal(4, result.Skipped.Count);
        Assert.Equal(3, result.Skipped.Count(item => item.Reason == SkipReason.PartOfUpdate));
    }

    [Fact]
    public void Never_deletes_a_collecting_folder_even_if_told_so()
    {
        var install = _folder.AddFolder(@"Download\Install");
        DirectoryReader.Read(install, out var entry);

        var result = Clean([new FoundItem(install, 0, IsDirectory: true, entry.Version)]);

        Assert.Equal([new SkippedItem(install, SkipReason.Protected)], result.Skipped);
        Assert.True(Directory.Exists(install));
    }

    /// <summary>Looks like the folder on a real computer.</summary>
    private void AddUpdates()
    {
        _folder.AddFile(@"Download\hash1", "12345");
        _folder.AddFile(@"Download\hash2", "123");
        _folder.AddFile(@"Download\extracted\a.cab");
        _folder.AddFile(@"Download\extracted\deep\b.cab");
        _folder.AddFile(@"Download\Install\old.exe");
        _folder.AddFile(@"Download\SharedFileCache\abc\c.bin");
    }

    private string Name(AnalysisEntry entry) => Path.GetRelativePath(_target, entry.Location);

    private FolderTarget Target() => new(
        "test",
        () => [_target],
        TimeSpan.FromDays(7),
        FindObstacle: () =>
        {
            var answer = _obstacle;
            if (answer is not null)
            {
                Interlocked.Increment(ref _warnings);
            }

            return answer;
        },
        Collections: ["Install", "SharedFileCache"]);

    private static Lazy<TargetRules> Rules(Func<RestartList?>? restartList = null) =>
        new(() => new TargetRules(readRestartList: restartList ?? (() => RestartList.Empty)));

    private FolderCleaner Cleaner(FolderTarget? target = null, Action<string>? beforeDeletion = null) =>
        new(target ?? Target(), Rules(), _ => false, InTenDays) { BeforeDeletion = beforeDeletion };

    private IReadOnlyList<AnalysisEntry> Analyze() =>
        new FolderAnalyzer(Target(), Rules(), InTenDays).Analyze(TestContext.Current.CancellationToken);

    private CleaningResult Clean(IEnumerable<AnalysisEntry> items, FolderCleaner? cleaner = null) =>
        (cleaner ?? Cleaner()).Clean(items.OfType<FoundItem>(), [], TestContext.Current.CancellationToken);

    /// <summary>Ten days ahead, with a clock for durations that can jump.</summary>
    private sealed class JumpingTime : TimeProvider
    {
        public TimeSpan Jump { get; set; }

        public override DateTimeOffset GetUtcNow() => InTenDays.GetUtcNow();

        public override long GetTimestamp() => base.GetTimestamp() + (long)(Jump.TotalSeconds * TimestampFrequency);
    }

    private sealed class IdleScheduler : TaskScheduler
    {
        protected override IEnumerable<Task> GetScheduledTasks() => [];

        protected override void QueueTask(Task task)
        {
        }

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;
    }
}
