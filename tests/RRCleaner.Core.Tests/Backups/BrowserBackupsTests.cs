using System.Security.Cryptography;
using RRCleaner.Core.Backups;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Exclusions;
using RRCleaner.Core.Windows;
using Xunit;

namespace RRCleaner.Core.Tests.Backups;

/// <summary>Covers T53 to T61 in docs/loeschregeln.md.</summary>
public sealed class BrowserBackupsTests : IDisposable
{
    private const string Secret = "geheimer-wert";
    private const string Root = @"Local\Google\Chrome\User Data";
    private const string Previous = Root + BrowserFolder.PreviousEnding;
    private const string Remnant = Root + BrowserFolder.RemnantEnding;

    private readonly TestFolder _folder = new();
    private readonly HashSet<Browser> _running = [];

    public BrowserBackupsTests() => _folder.AddFolder("Backups");

    public static TheoryData<Browser> Browsers => [.. Enum.GetValues<Browser>()];

    public void Dispose() => _folder.Dispose();

    // T53
    [Theory]
    [MemberData(nameof(Browsers))]
    public void Brings_everything_back(Browser browser)
    {
        var root = Path.GetRelativePath(_folder.Root, new BrowserProfileFinder(Folders).GetRoot(browser));
        _folder.AddFile($@"{root}\Local State", "key");
        _folder.AddFile($@"{root}\Default\Network\Cookies", Secret);
        _folder.AddFile($@"{root}\Default\empty");
        _folder.AddFile($@"{root}\Default\ä ü.txt", new string('x', 3 << 20));
        _folder.AddFolder($@"{root}\Default\Empty folder");
        var time = new DateTime(2020, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(_folder.PathOf($@"{root}\Local State"), time);
        var before = Read(root);
        var backup = Create(browser);

        File.WriteAllText(_folder.PathOf($@"{root}\Local State"), "other");
        File.Delete(_folder.PathOf($@"{root}\Default\Network\Cookies"));
        _folder.AddFile($@"{root}\Default\new", "new");
        var changed = Read(root);
        Assert.Null(Restore(backup));

        Assert.Equal(before, Read(root));
        Assert.Equal(time, File.GetLastWriteTimeUtc(_folder.PathOf($@"{root}\Local State")));
        Assert.Equal(changed, Read(root + BrowserFolder.PreviousEnding));
        Assert.Equal(new BackupRemains(true, false, true), CreateBackups().FindRemains(browser));
    }

    [Fact]
    public void Leaves_out_only_what_the_browser_can_rebuild()
    {
        AddProfile();
        _folder.AddFile($@"{Root}\Default\Cache\Cache_Data\f_1", "x");
        _folder.AddFile($@"{Root}\GrShaderCache\f_1", "x");
        _folder.AddFile($@"{Root}\Default\Extensions\abc\Cache\data", "x");
        _folder.AddFile($@"{Root}\Default\Something new", "x");
        var backup = Create();

        Assert.Null(Restore(backup));

        Assert.Equal(
            [
                @"Default", @"Default\Extensions", @"Default\Extensions\abc", @"Default\Extensions\abc\Cache",
                @"Default\Extensions\abc\Cache\data=x", @"Default\Network", $@"Default\Network\Cookies={Secret}",
                @"Default\Preferences={}", "Default\\Something new=x", "Last Version=140.0.1.2",
            ],
            Read(Root));
    }

    [Fact]
    public void Tells_what_is_in_a_backup()
    {
        AddProfile();

        var info = BrowserBackups.ReadInfo(Create(), out var problem);

        Assert.Null(problem);
        Assert.NotNull(info);
        Assert.Equal((Browser.Chrome, 3), (info.Browser, info.FileCount));
        Assert.Equal(new Version(140, 0, 1, 2), info.BrowserVersion);
        Assert.InRange(info.CreatedAt, DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow);
    }

    // T54
    [Fact]
    public void Backup_reveals_nothing()
    {
        AddProfile();

        var content = File.ReadAllBytes(Create());

        foreach (var text in new[] { Secret, "Cookies", "Default", "Chrome" })
        {
            Assert.True(content.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(text)) < 0, text);
        }
    }

    // T55
    [Fact]
    public void Changed_or_shortened_backups_change_nothing()
    {
        AddProfile();
        _folder.AddFile($@"{Root}\Default\large", Convert.ToBase64String(new Random(1).GetItems<byte>([.. Enumerable.Range(0, 256).Select(i => (byte)i)], 3 << 20)));
        var original = File.ReadAllBytes(Create());
        var before = _folder.List().Where(IsInLocal).ToList();
        var info = BrowserBackups.ReadInfo(Directory.GetFiles(_folder.PathOf("Backups"))[0], out _)!;
        var damaged = _folder.PathOf("damaged.rrbackup");

        AssertDamaged(original[..^1]);
        AssertDamaged(original[..^20]);
        AssertDamaged([.. original, 0]);
        AssertDamaged(original[..((2 << 20) + 500)]);
        foreach (var position in new[] { original.Length - 1, original.Length / 2, original.Length - 100 })
        {
            var content = original.ToArray();
            content[position] ^= 1;
            AssertDamaged(content);
        }

        void AssertDamaged(byte[] content)
        {
            File.WriteAllBytes(damaged, content);
            Assert.Equal(BackupProblem.Damaged, CreateBackups().Restore(damaged, info, null, Token));
            Assert.Equal(before, _folder.List().Where(IsInLocal));
        }
    }

    [Fact]
    public void Other_files_are_no_backups()
    {
        var other = _folder.AddFile("other.zip", new string('x', 1000));
        Assert.Null(BrowserBackups.ReadInfo(other, out var problem));
        Assert.Equal(BackupProblem.UnknownFormat, problem);

        Assert.Null(BrowserBackups.ReadInfo(_folder.AddFile("empty.zip"), out problem));
        Assert.Equal(BackupProblem.UnknownFormat, problem);

        Assert.Null(BrowserBackups.ReadInfo(_folder.PathOf("missing"), out problem));
        Assert.Equal(BackupProblem.CannotRead, problem);
    }

    [Fact]
    public void A_foreign_key_is_reported()
    {
        AddProfile();
        var backup = Create();
        var content = File.ReadAllBytes(backup);
        content[BackupWriter.Start.Length + 2 + 100] ^= 1;
        File.WriteAllBytes(backup, content);

        Assert.Null(BrowserBackups.ReadInfo(backup, out var problem));
        Assert.Equal(BackupProblem.OtherUser, problem);
    }

    // T56
    [Fact]
    public void Running_browser_is_not_touched()
    {
        AddProfile();
        var backup = Create();
        var info = BrowserBackups.ReadInfo(backup, out _)!;
        var before = _folder.List().ToList();
        _running.Add(Browser.Chrome);

        Assert.Equal(
            BackupProblem.BrowserRunning,
            CreateBackups().Create(Browser.Chrome, _folder.PathOf("Backups"), null, Token).Problem);
        Assert.Equal(BackupProblem.BrowserRunning, CreateBackups().Restore(backup, info, null, Token));
        Assert.Equal(BackupProblem.BrowserRunning, CreateBackups().Undo(Browser.Chrome));
        Assert.Equal(before, _folder.List());
    }

    [Fact]
    public void Browser_that_starts_meanwhile_spoils_the_backup()
    {
        AddProfile();
        var progress = new ActionProgress(_ => _running.Add(Browser.Chrome));

        var result = CreateBackups().Create(Browser.Chrome, _folder.PathOf("Backups"), progress, Token);

        Assert.Equal(new BackupResult(null, BackupProblem.BrowserRunning), result);
        Assert.Empty(Directory.GetFiles(_folder.PathOf("Backups")));
    }

    [Theory]
    [InlineData("content")]
    [InlineData("new file")]
    [InlineData("gone")]
    public void Browser_that_ran_for_a_moment_spoils_the_backup(string change)
    {
        AddProfile();
        var cookies = _folder.PathOf($@"{Root}\Default\Network\Cookies");
        var reports = 0;
        var progress = new ActionProgress(_ =>
        {
            // The first file, the cookies, is copied and closed by now.
            if (++reports != 2)
            {
                return;
            }

            switch (change)
            {
                case "content":
                    // The same size
                    File.WriteAllText(cookies, Secret.ToUpperInvariant());
                    break;
                case "new file":
                    _folder.AddFile($@"{Root}\Default\a", "x");
                    break;
                default:
                    File.Delete(_folder.PathOf($@"{Root}\Last Version"));
                    break;
            }
        });

        var result = CreateBackups().Create(Browser.Chrome, _folder.PathOf("Backups"), progress, Token);

        Assert.Equal(new BackupResult(null, BackupProblem.Changed), result);
        Assert.Empty(Directory.GetFiles(_folder.PathOf("Backups")));
    }

    [Fact]
    public void Failed_encryption_is_reported() => Assert.Equal(
        BackupProblem.CannotEncrypt, BrowserBackups.Run(() => throw new CryptographicException()));

    [Fact]
    public void Another_backup_than_the_confirmed_one_is_refused()
    {
        AddProfile();
        var backup = Create();
        var info = BrowserBackups.ReadInfo(backup, out _)!;

        Assert.Equal(
            BackupProblem.OtherBackup, CreateBackups().Restore(backup, info with { FileCount = 1 }, null, Token));
    }

    [Fact]
    public void Browser_that_starts_while_unpacking_keeps_its_data()
    {
        AddProfile();
        var backup = Create();
        var before = _folder.List().ToList();
        var progress = new ActionProgress(_ => _running.Add(Browser.Chrome));

        Assert.Equal(BackupProblem.BrowserRunning, CreateBackups().Restore(
            backup, BrowserBackups.ReadInfo(backup, out _)!, progress, Token));

        Assert.Equal(before, _folder.List());
    }

    [Fact]
    public void Open_file_stops_backup_and_restoration()
    {
        AddProfile();
        var backup = Create();
        var before = _folder.List().ToList();
        using (new FileStream(_folder.PathOf($@"{Root}\Default\Preferences"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            Assert.Equal(
                BackupProblem.InUse, CreateBackups().Create(Browser.Chrome, _folder.PathOf("Backups"), null, Token).Problem);
            Assert.Equal(BackupProblem.InUse, Restore(backup));
        }

        Assert.Equal(before, _folder.List());
    }

    // T57
    [Theory]
    [InlineData("User Data")]
    [InlineData("User Data" + BrowserFolder.PreviousEnding)]
    public void Failure_between_the_steps_brings_the_data_back(string blocked)
    {
        AddProfile();
        var backup = Create();
        File.WriteAllText(_folder.PathOf($@"{Root}\Default\Preferences"), "current");
        var before = Read(Root);
        var isFirst = true;
        var backups = CreateBackups(name =>
        {
            if (name == blocked && isFirst)
            {
                isFirst = false;
                throw new BackupException(BackupProblem.InUse);
            }
        });

        Assert.Equal(
            BackupProblem.InUse, backups.Restore(backup, BrowserBackups.ReadInfo(backup, out _)!, null, Token));

        Assert.Equal(before, Read(Root));
        Assert.Equal(new BackupRemains(false, false, true), backups.FindRemains(Browser.Chrome));
    }

    [Fact]
    public void Browser_that_creates_a_new_folder_between_the_steps_loses_nothing()
    {
        AddProfile();
        var backup = Create();
        File.WriteAllText(_folder.PathOf($@"{Root}\Default\Preferences"), "current");
        var before = Read(Root);
        var backups = CreateBackups(name =>
        {
            if (name == "User Data")
            {
                _folder.AddFile($@"{Root}\Local State", "new");
            }
        });

        Assert.Equal(
            BackupProblem.Interrupted, backups.Restore(backup, BrowserBackups.ReadInfo(backup, out _)!, null, Token));
        AssertOnlyWayBack(before);
    }

    [Fact]
    public void Interrupted_undo_can_be_repeated()
    {
        AddProfile();
        var backup = Create();
        File.WriteAllText(_folder.PathOf($@"{Root}\Default\Preferences"), "current");
        var before = Read(Root);
        Assert.Null(Restore(backup));
        var backups = CreateBackups(name =>
        {
            if (name == "User Data")
            {
                _folder.AddFile($@"{Root}\Local State", "new");
            }
        });

        Assert.Equal(BackupProblem.Interrupted, backups.Undo(Browser.Chrome));
        AssertOnlyWayBack(before);
    }

    [Fact]
    public void Browser_that_starts_after_an_interruption_does_not_endanger_the_only_copy()
    {
        AddProfile();
        var before = Read(Root);
        Directory.Move(_folder.PathOf(Root), _folder.PathOf(Previous));
        _folder.AddFile($@"{Remnant}\Local State", "unpacked");
        _folder.AddFile($@"{Root}\Local State", "new");

        AssertOnlyWayBack(before);
    }

    [Fact]
    public void Interrupted_restoration_can_be_taken_back_but_not_removed()
    {
        AddProfile();
        var before = Read(Root);
        Directory.Move(_folder.PathOf(Root), _folder.PathOf(Previous));
        _folder.AddFile($@"{Remnant}\Local State", "half");

        Assert.Equal(new BackupRemains(true, true, false), CreateBackups().FindRemains(Browser.Chrome));
        Assert.Equal(BackupProblem.Interrupted, CreateBackups().RemoveRemains(Browser.Chrome, []));
        Assert.Equal(before, Read(Previous));

        Assert.Null(CreateBackups().Undo(Browser.Chrome));
        Assert.Equal(before, Read(Root));
        Assert.Equal(new BackupRemains(false, false, true), CreateBackups().FindRemains(Browser.Chrome));
    }

    [Theory]
    [InlineData(true, true, "User Data" + BrowserFolder.RemnantEnding)]
    [InlineData(true, true, "User Data")]
    [InlineData(false, true, "User Data")]
    [InlineData(false, false, "User Data")]
    public void Failed_undo_after_an_interruption_does_not_endanger_the_only_copy(
        bool hasRoot, bool hasRemnant, string blocked)
    {
        AddProfile();
        var before = Read(Root);
        Directory.Move(_folder.PathOf(Root), _folder.PathOf(Previous));
        if (hasRemnant)
        {
            _folder.AddFile($@"{Remnant}\Local State", "unpacked");
        }

        if (hasRoot)
        {
            _folder.AddFile($@"{Root}\Local State", "new");
        }

        var isFirst = true;
        var backups = CreateBackups(name =>
        {
            if (name == blocked && isFirst)
            {
                isFirst = false;
                throw new BackupException(BackupProblem.InUse);
            }
        });

        Assert.Equal(BackupProblem.InUse, backups.Undo(Browser.Chrome));

        Assert.Equal(new BackupRemains(true, true, hasRoot), backups.FindRemains(Browser.Chrome));
        if (!hasRoot)
        {
            // The browser starts before the next attempt.
            _folder.AddFile($@"{Root}\Local State", "new");
        }

        Assert.Equal(["Local State"], Directory.EnumerateFileSystemEntries(_folder.PathOf(Root)).Select(Path.GetFileName));
        AssertOnlyWayBack(before);
    }

    // T58
    [Fact]
    public void Undo_brings_the_former_state_back()
    {
        AddProfile();
        var backup = Create();
        File.WriteAllText(_folder.PathOf($@"{Root}\Default\Preferences"), "current");
        var before = Read(Root);
        Assert.Null(Restore(backup));

        Assert.Null(CreateBackups().Undo(Browser.Chrome));

        Assert.Equal(before, Read(Root));
        Assert.Equal(new BackupRemains(false, false, true), CreateBackups().FindRemains(Browser.Chrome));
        Assert.Equal(BackupProblem.Missing, CreateBackups().Undo(Browser.Chrome));
    }

    [Fact]
    public void Former_state_is_never_replaced_silently()
    {
        AddProfile();
        var backup = Create();
        Assert.Null(Restore(backup));
        var before = _folder.List().ToList();

        Assert.Equal(BackupProblem.PreviousExists, Restore(backup));
        Assert.Equal(before, _folder.List());

        Assert.Null(CreateBackups().RemoveRemains(Browser.Chrome, []));
        Assert.False(Directory.Exists(_folder.PathOf(Previous)));
        Assert.Null(Restore(backup));
    }

    // T59
    [Fact]
    public void Removing_follows_no_links_and_keeps_exclusions()
    {
        AddProfile();
        var backup = Create();
        Assert.Null(Restore(backup));
        var outside = _folder.AddFile(@"outside\file", "x");
        _folder.AddJunction($@"{Previous}\Default\link", _folder.PathOf("outside"));

        var exclusion = Exclusion.TryCreate(ExclusionKind.Folder, _folder.PathOf($@"{Previous}\Default"))!;
        Assert.Equal(BackupProblem.Excluded, CreateBackups().RemoveRemains(Browser.Chrome, [exclusion]));
        Assert.True(File.Exists(_folder.PathOf($@"{Previous}\Default\Preferences")));

        AssertRestIsUseless();
        Assert.True(File.Exists(outside));

        // It has moved with its folder, so the test folder does not know it any more.
        Directory.Delete(_folder.PathOf($@"{Remnant}\Default\link"));
    }

    [Fact]
    public void Write_protected_files_stay_but_cannot_be_brought_back()
    {
        AddProfile();
        Assert.Null(Restore(Create()));
        File.SetAttributes(_folder.PathOf($@"{Previous}\Default\Preferences"), FileAttributes.ReadOnly);

        AssertRestIsUseless();
        Assert.Equal([@"Default", @"Default\Preferences={}"], Read(Remnant));
    }

    [Fact]
    public void Nothing_is_removed_while_something_is_open()
    {
        AddProfile();
        Assert.Null(Restore(Create()));
        var before = _folder.List().ToList();
        using (File.OpenRead(_folder.PathOf($@"{Previous}\Default\Preferences")))
        {
            Assert.Equal(BackupProblem.InUse, CreateBackups().RemoveRemains(Browser.Chrome, []));
        }

        Assert.Equal(before, _folder.List());
    }

    [Theory]
    [InlineData(@"Local\Google\Chrome")]
    [InlineData(Root)]
    [InlineData(Root + @"\Default\Network")]
    public void Data_behind_a_link_is_refused(string link)
    {
        AddProfile();
        var elsewhere = _folder.PathOf("elsewhere");
        Directory.Move(_folder.PathOf(link), elsewhere);
        _folder.AddJunction(link, elsewhere);

        var result = CreateBackups().Create(Browser.Chrome, _folder.PathOf("Backups"), null, Token);

        Assert.Equal(new BackupResult(null, BackupProblem.Redirected), result);
        Assert.Empty(Directory.GetFiles(_folder.PathOf("Backups")));
    }

    // T60
    [Theory]
    [InlineData("139.0.9.9", BackupProblem.OlderBrowser)]
    [InlineData("140.0.1.2", null)]
    [InlineData("141.0.0.0", null)]
    [InlineData("?", null)]
    public void Older_browser_gets_no_newer_data(string version, BackupProblem? problem)
    {
        AddProfile();
        var backup = Create();
        File.WriteAllText(_folder.PathOf($@"{Root}\Last Version"), version);

        Assert.Equal(problem, Restore(backup));
        Assert.Equal(problem is null ? "140.0.1.2" : version, File.ReadAllText(_folder.PathOf($@"{Root}\Last Version")));
    }

    [Fact]
    public void Reads_the_version_of_Firefox_and_notices_profiles_elsewhere()
    {
        const string Firefox = @"Roaming\Mozilla\Firefox";
        _folder.AddFile($@"{Firefox}\Profiles\a.default\compatibility.ini", "[Compatibility]\r\nLastVersion=146.0.1_2025/2025\r\n");
        _folder.AddFile($@"{Firefox}\Profiles\b.old\compatibility.ini", "[Compatibility]\nLastVersion=99.0_2022/2022\n");
        _folder.AddFile($@"{Firefox}\profiles.ini", "[Profile0]\r\nIsRelative=1\r\n[Profile1]\r\nIsRelative=0\r\n");

        var result = CreateBackups().Create(Browser.Firefox, _folder.PathOf("Backups"), null, Token);

        Assert.True(result.MayMissProfiles);
        Assert.Equal(new Version(146, 0, 1), BrowserBackups.ReadInfo(result.Path!, out _)!.BrowserVersion);
    }

    [Theory]
    [InlineData("""{"extensions":{"last_opera_version":"159.0.1.2"},"other":1}""", "159.0.1.2")]
    [InlineData("""{"last_opera_version":1}""", null)]
    [InlineData("[]", null)]
    [InlineData("{", null)]
    public void Reads_the_version_of_Opera(string preferences, string? version)
    {
        const string Opera = @"Roaming\Opera Software\Opera Stable";
        _folder.AddFile($@"{Opera}\Default\Preferences", preferences);
        _folder.AddFile($@"{Opera}\Crash Reports\x", "x");

        var info = BrowserBackups.ReadInfo(Create(Browser.Opera), out _)!;

        Assert.Equal(version, info.BrowserVersion?.ToString());
    }

    // T61
    [Fact]
    public void Cancelling_leaves_nothing_behind()
    {
        AddProfile();
        var backup = Create();
        var info = BrowserBackups.ReadInfo(backup, out _)!;
        var before = _folder.List().ToList();

        using (var cancellation = new CancellationTokenSource())
        {
            var progress = new ActionProgress(_ => cancellation.Cancel());
            Assert.Equal(
                new BackupResult(null, BackupProblem.Cancelled),
                CreateBackups().Create(Browser.Chrome, _folder.PathOf("Backups"), progress, cancellation.Token));
        }

        using (var cancellation = new CancellationTokenSource())
        {
            var progress = new ActionProgress(_ => cancellation.Cancel());
            Assert.Equal(BackupProblem.Cancelled, CreateBackups().Restore(backup, info, progress, cancellation.Token));
        }

        Assert.Equal(before, _folder.List());
    }

    [Fact]
    public void Bad_places_for_the_backup_are_refused()
    {
        AddProfile();
        var before = _folder.List().ToList();

        foreach (var folder in new[] { _folder.PathOf(Root), _folder.PathOf($@"{Root}\Default"), _folder.PathOf("missing") })
        {
            Assert.Equal(
                new BackupResult(null, BackupProblem.CannotWrite),
                CreateBackups().Create(Browser.Chrome, folder, null, Token));
        }

        Assert.Equal(before, _folder.List());
    }

    [Fact]
    public void Browser_without_data_is_reported()
    {
        AddProfile();
        var backup = Create();
        Assert.Equal(
            BackupProblem.Missing, CreateBackups().Create(Browser.Edge, _folder.PathOf("Backups"), null, Token).Problem);

        // A browser that has never been started on this account has no folder for it either.
        Directory.Delete(_folder.PathOf(@"Local\Google"), recursive: true);
        Assert.Equal(BackupProblem.Missing, Restore(backup));

        // But after its data was deleted, the backup can be used.
        _folder.AddFolder(@"Local\Google\Chrome");
        Assert.Null(Restore(backup));
        Assert.Equal(new BackupRemains(false, false, true), CreateBackups().FindRemains(Browser.Chrome));
    }

    [Fact]
    public void Changes_nothing_if_Windows_needs_the_data_for_the_next_restart()
    {
        AddProfile();
        var backup = Create();
        var list = RestartList.Parse([@"\??\" + _folder.PathOf($@"{Root}\Default\Preferences"), ""]);
        var before = _folder.List().ToList();

        Assert.Equal(BackupProblem.NeededForRestart, CreateBackups(restartList: () => list).Restore(
            backup, BrowserBackups.ReadInfo(backup, out _)!, null, Token));
        Assert.Equal(BackupProblem.NeededForRestart, CreateBackups(restartList: () => null).Restore(
            backup, BrowserBackups.ReadInfo(backup, out _)!, null, Token));

        Assert.Equal(before, _folder.List());
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private UserFolders Folders => new(_folder.PathOf("Local"), _folder.PathOf("Roaming"));

    /// <summary>After an interruption, the previous state can only be brought back.</summary>
    private void AssertOnlyWayBack(List<string> previous)
    {
        Assert.True(CreateBackups().FindRemains(Browser.Chrome).IsInterrupted);
        Assert.Equal(BackupProblem.Interrupted, CreateBackups().RemoveRemains(Browser.Chrome, []));
        Assert.Equal(previous, Read(Previous));

        Assert.Null(CreateBackups().Undo(Browser.Chrome));
        Assert.Equal(previous, Read(Root));
        Assert.Equal(new BackupRemains(false, false, true), CreateBackups().FindRemains(Browser.Chrome));
    }

    /// <summary>Removes the previous state, of which something stays.</summary>
    private void AssertRestIsUseless()
    {
        var current = Read(Root);
        Assert.Equal(BackupProblem.Incomplete, CreateBackups().RemoveRemains(Browser.Chrome, []));

        Assert.Equal(new BackupRemains(false, true, true), CreateBackups().FindRemains(Browser.Chrome));
        Assert.Equal(BackupProblem.Missing, CreateBackups().Undo(Browser.Chrome));
        Assert.Equal(current, Read(Root));
    }

    private static bool IsInLocal(string path) => path.StartsWith("Local", StringComparison.Ordinal);

    private void AddProfile()
    {
        _folder.AddFile($@"{Root}\Last Version", "140.0.1.2");
        _folder.AddFile($@"{Root}\Default\Preferences", "{}");
        _folder.AddFile($@"{Root}\Default\Network\Cookies", Secret);
    }

    private BrowserBackups CreateBackups(Action<string>? beforeRename = null, Func<RestartList?>? restartList = null) => new(
        Folders,
        new Lazy<TargetRules>(() => new TargetRules(readRestartList: restartList ?? (() => RestartList.Empty))),
        _running.Contains)
    {
        BeforeRename = beforeRename,
    };

    private string Create(Browser browser = Browser.Chrome)
    {
        var result = CreateBackups().Create(browser, _folder.PathOf("Backups"), null, Token);
        Assert.Null(result.Problem);
        return result.Path!;
    }

    private BackupProblem? Restore(string path) =>
        CreateBackups().Restore(path, BrowserBackups.ReadInfo(path, out _)!, null, Token);

    /// <summary>All folders and all files with their content.</summary>
    private List<string> Read(string folder)
    {
        var root = _folder.PathOf(folder);
        return
        [
            .. Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(root, path)
                    + (File.Exists(path) ? $"={File.ReadAllText(path)}" : ""))
                .Order(StringComparer.Ordinal),
        ];
    }

    private sealed class ActionProgress(Action<double> action) : IProgress<double>
    {
        public void Report(double value) => action(value);
    }
}
