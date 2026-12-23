using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Exclusions;
using RRCleaner.Core.Windows;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace RRCleaner.Core.Tests.Cleaning;

/// <summary>The mandatory tests from part F of docs/loeschregeln.md. The numbers are in the comments.</summary>
public sealed class FolderCleanerTests : IDisposable
{
    private static readonly TimeSpan Day = TimeSpan.FromHours(24);
    private static readonly TimeSpan Later = TimeSpan.FromDays(2);

    private readonly TestFolder _folder = new();
    private readonly string _target;

    public FolderCleanerTests() => _target = _folder.AddFolder("Temp");

    public void Dispose() => _folder.Dispose();

    // T7, T18
    [Fact]
    public void Empties_the_target_but_keeps_it_and_its_neighbours()
    {
        _folder.AddFile(@"Temp\top.txt", "12345");
        _folder.AddFile(@"Temp\sub\deep\inner.txt", "123");
        _folder.AddFolder(@"Temp\empty");
        _folder.AddFile(@"Temp2\neighbour.txt");

        var result = Clean(Analyze());

        Assert.Empty(result.Skipped);
        Assert.Equal((2, 3, 8L, false), (result.DeletedFiles, result.DeletedFolders, result.FreedBytes, result.WasCancelled));
        Assert.Equal(["Temp", "Temp2", @"Temp2\neighbour.txt"], _folder.List());
    }

    // T7
    [Fact]
    public void Never_touches_items_outside_of_the_target()
    {
        var neighbour = _folder.AddFile(@"Temp2\neighbour.txt");
        var item = Assert.Single(Analyze(_folder.PathOf("Temp2")));

        var result = Clean([item, item with { Location = _target }]);

        Assert.Equal(0, result.DeletedFiles);
        Assert.Equal(2, result.Skipped.Count);
        Assert.True(File.Exists(neighbour));
    }

    // T2
    [Theory]
    [InlineData("NTUSER.DAT.LOG1")]
    [InlineData("ntuser.dat")]
    [InlineData("Post.PST")]
    [InlineData("post.ost")]
    [InlineData("LOGIN DATA-journal")]
    [InlineData("Local State")]
    [InlineData("logins-backup.json")]
    [InlineData("logins.db-wal")]
    [InlineData("key4.db")]
    [InlineData("KEY3.DB")]
    [InlineData("signons.sqlite")]
    [InlineData("Bookmarks.bak")]
    [InlineData("places.sqlite-wal")]
    [InlineData("Preferences")]
    [InlineData("secure preferences")]
    [InlineData("prefs.js")]
    [InlineData(@".SSH\known_hosts")]
    [InlineData(@".gnupg\deep\ring")]
    [InlineData(@"Local Extension Settings\abc\000003.log")]
    [InlineData(@"moz-extension+++12\idb\1.sqlite")]
    public void Keeps_protected_files_even_in_an_allowed_target(string name)
    {
        var file = _folder.AddFile($@"Temp\profile\{name}");
        _folder.AddFile(@"Temp\profile\other.txt");

        // The analysis already leaves them out, so the items are made up from another place.
        Assert.Equal(["other.txt"], Analyze().Select(item => Path.GetFileName(item.Location)));
        var result = Clean(ReadItems(_target));

        Assert.Equal(1, result.DeletedFiles);
        Assert.True(File.Exists(file));
        Assert.Contains(new SkippedItem(file, SkipReason.Protected), result.Skipped);
    }

    // T3
    [Fact]
    public void Never_follows_or_deletes_redirections()
    {
        var outside = _folder.AddFile(@"Outside\precious.txt");
        _folder.AddFile(@"Temp\sub\link\precious.txt");
        _folder.AddFile(@"Temp\sub\symbolic\precious.txt");
        _folder.AddFile(@"Temp\sub\file.txt");
        var items = Analyze();
        foreach (var name in new[] { "link", "symbolic" })
        {
            Directory.Delete(_folder.PathOf($@"Temp\sub\{name}"), recursive: true);
        }

        File.Delete(_folder.PathOf(@"Temp\sub\file.txt"));
        var junction = _folder.AddJunction(@"Temp\sub\link", _folder.PathOf("Outside"));
        var symbolic = _folder.PathOf(@"Temp\sub\symbolic");
        Directory.CreateSymbolicLink(symbolic, _folder.PathOf("Outside"));
        File.CreateSymbolicLink(_folder.PathOf(@"Temp\sub\file.txt"), outside);

        // Shown as items, although the analysis would never do that.
        var result = Clean([.. items, .. ReadItems(_target)]);

        Assert.Equal(0, result.DeletedFiles + result.DeletedFolders);
        Assert.True(File.Exists(outside));
        Assert.True(Directory.Exists(junction));
        Assert.True(Directory.Exists(symbolic));
        Assert.True(File.Exists(_folder.PathOf(@"Temp\sub\file.txt")));
        Assert.Contains(result.Skipped, item => item == new SkippedItem(junction, SkipReason.Redirected));
        Assert.Contains(result.Skipped, item => item == new SkippedItem(symbolic, SkipReason.Redirected));
        Directory.Delete(symbolic);
    }

    // T4
    [Fact]
    public void Skips_the_whole_target_if_the_way_to_it_is_redirected()
    {
        var outside = _folder.AddFile(@"Outside\Temp\precious.txt");
        _folder.AddJunction("way", _folder.PathOf("Outside"));
        var target = _folder.PathOf(@"way\Temp");

        var result = Clean(ReadItems(target), Create(target));

        Assert.Equal(SkipReason.Redirected, Assert.Single(result.Skipped).Reason);
        Assert.True(File.Exists(outside));
    }

    // T5
    [Fact]
    public void Folders_cannot_be_swapped_during_the_deletion()
    {
        var outside = _folder.AddFile(@"Outside\file.txt");
        _folder.AddFile(@"Temp\sub\file.txt");
        var attempts = 0;
        var cleaner = Create(_target, beforeDeletion: path =>
        {
            if (path.EndsWith("file.txt", StringComparison.Ordinal))
            {
                attempts++;
                Assert.ThrowsAny<IOException>(() => Directory.Move(_folder.PathOf(@"Temp\sub"), _folder.PathOf("moved")));
                Assert.ThrowsAny<IOException>(() => Directory.Move(_target, _folder.PathOf("moved")));
                Assert.ThrowsAny<IOException>(() => File.Move(path, _folder.PathOf("moved.txt")));
            }
        });

        var result = Clean(Analyze(), cleaner);

        Assert.Equal((1, 1, 1), (attempts, result.DeletedFiles, result.DeletedFolders));
        Assert.True(File.Exists(outside));
    }

    // T6
    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(@"a\b")]
    [InlineData("a/b")]
    [InlineData("Config.Msi::$INDEX_ALLOCATION")]
    [InlineData("file.txt:stream")]
    public void Rejects_everything_that_is_not_a_single_name(string name)
    {
        _folder.AddFile("precious.txt");
        using var drive = OpenItem.OpenDrive(Path.GetPathRoot(_target)!);
        Assert.Throws<ArgumentException>(() => drive.OpenFile(name));
        Assert.Throws<ArgumentException>(() => drive.OpenFolder(name, forDeletion: true));

        var result = Clean([new FoundItem($@"{_target}\{name}\precious.txt", 0, IsDirectory: false, default)]);

        Assert.Equal(0, result.DeletedFiles);
        Assert.Single(result.Skipped);
        Assert.True(File.Exists(_folder.PathOf("precious.txt")));
    }

    // T8
    [Fact]
    public void Keeps_what_is_new_or_changed_since_the_preview()
    {
        _folder.AddFile(@"Temp\sub\same.txt", "a");
        var written = _folder.AddFile(@"Temp\sub\written.txt", "a");
        var replaced = _folder.AddFile(@"Temp\sub\replaced.txt", "a");
        var gone = _folder.AddFile(@"Temp\sub\gone.txt", "a");
        var items = Analyze();

        WaitForNextWriteTime(written);
        File.WriteAllText(written, "b");
        var times = (File.GetCreationTimeUtc(replaced), File.GetLastWriteTimeUtc(replaced));
        File.Move(_folder.AddFile("other.txt", "b"), replaced, overwrite: true);
        File.SetCreationTimeUtc(replaced, times.Item1);
        File.SetLastWriteTimeUtc(replaced, times.Item2);
        File.Delete(gone);
        var added = _folder.AddFile(@"Temp\sub\added.txt");

        var result = Clean(items);

        Assert.Equal(1, result.DeletedFiles);
        Assert.Equal(
            [
                new SkippedItem(gone, SkipReason.Missing),
                new SkippedItem(replaced, SkipReason.Changed),
                new SkippedItem(_folder.PathOf(@"Temp\sub"), SkipReason.Changed),
                new SkippedItem(written, SkipReason.Changed),
            ],
            result.Skipped.OrderBy(item => Path.GetFileName(item.Location), StringComparer.Ordinal));
        Assert.Equal("b", File.ReadAllText(written));
        Assert.Equal("b", File.ReadAllText(replaced));
        Assert.True(File.Exists(added));
    }

    // T9
    [Fact]
    public void Checks_the_minimum_age_again()
    {
        var unpacked = _folder.AddFile(@"Temp\unpacked.txt");
        File.SetLastWriteTimeUtc(unpacked, DateTime.UtcNow.AddYears(-1));
        File.SetCreationTimeUtc(unpacked, DateTime.UtcNow.AddYears(-1));
        var future = _folder.AddFile(@"Temp\future.txt");
        File.SetLastWriteTimeUtc(future, DateTime.UtcNow.AddYears(1));

        var now = Clean(Analyze(), Create(_target, minimumAge: Day));
        Assert.Equal([SkipReason.TooRecent, SkipReason.TooRecent], now.Skipped.Select(item => item.Reason));

        var later = Clean(Analyze(), Create(_target, minimumAge: Day, offset: Later));
        Assert.Equal([new SkippedItem(future, SkipReason.TooRecent)], later.Skipped);
        Assert.Equal([future], Directory.GetFiles(_target));
    }

    // T10
    [Fact]
    public void Keeps_files_that_are_open_or_read_only()
    {
        var open = _folder.AddFile(@"Temp\sub\open.txt", "a");
        var readOnly = _folder.AddFile(@"Temp\sub\readonly.txt", "a");
        _folder.AddFile(@"Temp\sub\other.txt");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        var items = ReadItems(_target);

        // Even this friendly way to open a file counts as in use.
        CleaningResult result;
        using (new FileStream(open, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            result = Clean(items);
        }

        Assert.Equal(1, result.DeletedFiles);
        Assert.Equal(
            [
                new SkippedItem(open, SkipReason.InUse),
                new SkippedItem(readOnly, SkipReason.ReadOnly),
                new SkippedItem(_folder.PathOf(@"Temp\sub"), SkipReason.NotEmpty),
            ],
            result.Skipped.OrderBy(item => Path.GetFileName(item.Location), StringComparer.Ordinal));
        Assert.Equal("a", File.ReadAllText(open));
        Assert.Equal("a", File.ReadAllText(readOnly));
        Assert.True(File.GetAttributes(readOnly).HasFlag(FileAttributes.ReadOnly));
    }

    [Fact]
    public void Empties_a_folder_that_another_program_works_in()
    {
        _folder.AddFile(@"Temp\sub\file.txt");
        var items = Analyze();
        using var other = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "pause"])
        {
            WorkingDirectory = _folder.PathOf(@"Temp\sub"),
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        })!;
        other.StandardOutput.Read();

        var result = Clean(items);
        other.Kill();
        other.WaitForExit();

        Assert.Equal((1, 0), (result.DeletedFiles, result.DeletedFolders));
        Assert.Equal([new SkippedItem(_folder.PathOf(@"Temp\sub"), SkipReason.InUse)], result.Skipped);
    }

    // T11
    [Fact]
    public void Deletes_only_the_link_to_a_file_outside()
    {
        var outside = _folder.AddFile("precious.txt", "a");
        using (var process = Process.Start(new ProcessStartInfo(
            "cmd.exe", ["/c", "mklink", "/H", _folder.PathOf(@"Temp\link.txt"), outside])
        { RedirectStandardOutput = true })!)
        {
            process.WaitForExit();
        }

        var result = Clean(Analyze());

        Assert.Equal((1, 0L), (result.DeletedFiles, result.FreedBytes));
        Assert.Empty(Directory.GetFiles(_target));
        Assert.Equal("a", File.ReadAllText(outside));
    }

    // T12
    [Theory]
    [InlineData("data.db")]
    [InlineData("data.db-wal")]
    [InlineData("data.db-shm")]
    [InlineData("data.db-journal")]
    public void Keeps_all_parts_of_a_database_if_one_is_locked(string locked)
    {
        AddDatabase();
        _folder.AddFile(@"Temp\other.txt");
        var items = Analyze();

        CleaningResult result;
        using (new FileStream(_folder.PathOf($@"Temp\{locked}"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            result = Clean(items);
        }

        Assert.Equal(1, result.DeletedFiles);
        Assert.Equal(["Temp", @"Temp\data.db", @"Temp\data.db-journal", @"Temp\data.db-shm", @"Temp\data.db-wal"], _folder.List());
        Assert.Equal(4, result.Skipped.Count);
        Assert.Contains(new SkippedItem(_folder.PathOf($@"Temp\{locked}"), SkipReason.InUse), result.Skipped);
    }

    // B11
    [Fact]
    public void Keeps_all_parts_of_a_database_if_one_is_not_selected()
    {
        AddDatabase();
        var items = Analyze();

        var result = Clean(items.Where(item => !item.Location.EndsWith("-wal", StringComparison.Ordinal)));
        Assert.Equal(3, result.Skipped.Count(item => item.Reason == SkipReason.PartOfDatabase));

        Assert.Equal(4, Clean(items).DeletedFiles);
    }

    // T13
    [Fact]
    public void Stops_before_the_next_item_and_counts_correctly()
    {
        for (var i = 0; i < 10; i++)
        {
            _folder.AddFile($@"Temp\sub\{i}.txt", "a");
        }

        using var cancellation = new CancellationTokenSource();
        var deletions = 0;
        var cleaner = Create(_target, beforeDeletion: _ =>
        {
            if (++deletions == 3)
            {
                cancellation.Cancel();
            }
        });

        var result = cleaner.Clean(Analyze(), [], cancellation.Token);

        Assert.True(result.WasCancelled);
        Assert.Equal((3, 0, 3L), (result.DeletedFiles, result.DeletedFolders, result.FreedBytes));
        Assert.Equal(7, Directory.GetFiles(_folder.PathOf(@"Temp\sub")).Length);
    }

    // B7
    [Fact]
    public void Keeps_everything_while_the_browser_is_running()
    {
        _folder.AddFile(@"Temp\sub\file.txt");
        var isRunning = true;
        var cleaner = new FolderCleaner(
            new FolderTarget("test", () => [_target], Browser: Browser.Firefox), Rules(), _ => isRunning);

        var result = Clean(Analyze(), cleaner);
        Assert.Equal([SkipReason.BrowserRunning, SkipReason.BrowserRunning], result.Skipped.Select(item => item.Reason));

        isRunning = false;
        Assert.Equal(1, Clean(Analyze(), cleaner).DeletedFiles);
    }

    [Fact]
    public void Stops_deleting_when_the_browser_is_started()
    {
        for (var i = 0; i < 10; i++)
        {
            _folder.AddFile($@"Temp\{i}.txt");
        }

        var isRunning = false;
        var cleaner = new FolderCleaner(
            new FolderTarget("test", () => [_target], Browser: Browser.Firefox), Rules(), _ => isRunning)
        {
            BeforeDeletion = _ =>
            {
                isRunning = true;
                Thread.Sleep(600);
            },
        };

        var result = Clean(Analyze(), cleaner);

        Assert.Equal(1, result.DeletedFiles);
        Assert.Equal(9, result.Skipped.Count(item => item.Reason == SkipReason.BrowserRunning));
        Assert.Equal(9, Directory.GetFiles(_target).Length);
    }

    [Fact]
    public void Checks_the_exclusions_again()
    {
        var file = _folder.AddFile(@"Temp\sub\file.txt");
        var kept = _folder.AddFolder(@"Temp\kept");
        _folder.AddFile(@"Temp\other.txt");

        var result = Create(_target).Clean(
            Analyze(),
            [Exclusion.ForFile(file), Exclusion.TryCreate(ExclusionKind.Folder, kept)!],
            TestContext.Current.CancellationToken);

        Assert.Equal((1, 0), (result.DeletedFiles, result.DeletedFolders));
        Assert.True(File.Exists(file));
        Assert.True(Directory.Exists(kept));
    }

    [Fact]
    public void Works_with_long_paths_and_unusual_names()
    {
        var path = @"\\?\" + _target;
        for (var i = 0; i < 12; i++)
        {
            path = Path.Join(path, new string('ü', 40) + i);
            Directory.CreateDirectory(path);
        }

        File.WriteAllText(path + @"\trailing. ", "a");
        File.WriteAllText(path + @"\nul", "a");

        var result = Clean(Analyze());

        Assert.Empty(result.Skipped);
        Assert.Equal((2, 12), (result.DeletedFiles, result.DeletedFolders));
        Assert.Empty(Directory.GetFileSystemEntries(_target));
    }

    // A1, B4
    [Fact]
    public void Deletes_a_single_file_and_nothing_else_in_its_folder()
    {
        var file = _folder.AddFile(@"Temp\memory.dmp", "123");
        var neighbour = _folder.AddFile(@"Temp\memory.dmp2");
        _folder.AddFile(@"Temp\sub\MEMORY.DMP");
        var target = new FolderTarget("test", () => [], Day, Files: [_folder.PathOf(@"Temp\MEMORY.DMP"), _folder.PathOf("missing.dmp")]);

        Assert.Equal(
            [new SkippedItem(_folder.PathOf(@"Temp\MEMORY.DMP"), SkipReason.TooRecent)],
            new FolderAnalyzer(target, Rules()).Analyze(TestContext.Current.CancellationToken));
        var found = new FolderAnalyzer(target, Rules(), new ShiftedTime(Later))
            .Analyze(TestContext.Current.CancellationToken).Cast<FoundItem>();
        Assert.Equal(3, Assert.Single(found).SizeInBytes);
        var result = Clean(
            [.. found, .. ReadItems(_target).Where(item => item.Location != file)],
            new FolderCleaner(target, Rules(), _ => false, new ShiftedTime(Later)));

        Assert.Equal((1, 0, 3L), (result.DeletedFiles, result.DeletedFolders, result.FreedBytes));
        Assert.False(File.Exists(file));
        Assert.True(File.Exists(neighbour));
        Assert.True(File.Exists(_folder.PathOf(@"Temp\sub\MEMORY.DMP")));
    }

    // T3
    [Fact]
    public void Never_follows_a_link_in_place_of_a_single_file()
    {
        var outside = _folder.AddFile("precious.txt");
        var link = _folder.PathOf(@"Temp\MEMORY.DMP");
        File.CreateSymbolicLink(link, outside);
        var target = new FolderTarget("test", () => [], Files: [link]);

        Assert.Equal(
            [new SkippedItem(link, SkipReason.Redirected)],
            new FolderAnalyzer(target, Rules()).Analyze(TestContext.Current.CancellationToken));
        var result = Clean(ReadItems(_target), new FolderCleaner(target, Rules(), _ => false));

        Assert.Equal([new SkippedItem(link, SkipReason.Redirected)], result.Skipped);
        Assert.True(File.Exists(outside));
        Assert.True(File.Exists(link));
    }

    // T1, A4
    [Fact]
    public void Refuses_a_target_with_the_program_in_it_or_on_a_foreign_drive()
    {
        var file = _folder.AddFile(@"Temp\program\RRCleaner.exe");
        var withProgram = new Lazy<TargetRules>(() => new TargetRules(programFolder: Path.GetDirectoryName(file)));
        var otherDrive = new Lazy<TargetRules>(() => new TargetRules(isSupportedDrive: _ => false));
        var target = new FolderTarget("test", () => [_target]);
        var items = Analyze();

        Assert.All(
            Clean(items, new FolderCleaner(target, withProgram, _ => false)).Skipped,
            item => Assert.Equal(SkipReason.Protected, item.Reason));
        Assert.All(
            Clean(items, new FolderCleaner(target, otherDrive, _ => false)).Skipped,
            item => Assert.Equal(SkipReason.UnsupportedDrive, item.Reason));
        Assert.True(File.Exists(file));
    }

    // T10: with such a lock, opening the file would normally wait until the other program lets go.
    [Fact]
    public async Task Does_not_wait_for_a_program_that_holds_a_file()
    {
        const uint RequestBatchOplock = 0x90008;
        const int Pending = 997;
        var held = _folder.AddFile(@"Temp\held.txt");
        var other = _folder.AddFile(@"Temp\other.txt");
        var items = Analyze();

        // Not opened by .NET, which would take the end of the lock for its own request.
        const int GenericRead = unchecked((int)0x80000000);
        const int Overlapped = 0x40000000;
        using var handle = CreateFileW(
            held, (FileAccess)GenericRead, FileShare.ReadWrite | FileShare.Delete, 0, FileMode.Open, Overlapped, 0);
        var overlapped = Marshal.AllocHGlobal(64);
        for (var i = 0; i < 64; i++)
        {
            Marshal.WriteByte(overlapped, i, 0);
        }

        // The memory must outlive the lock, so it is not released.
        Assert.False(DeviceIoControl(handle, RequestBatchOplock, 0, 0, 0, 0, 0, overlapped));
        Assert.Equal(Pending, Marshal.GetLastPInvokeError());

        var result = await Task.Run(() => Clean(items), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        Assert.Equal([new SkippedItem(held, SkipReason.InUse)], result.Skipped);
        Assert.True(File.Exists(held));
        Assert.False(File.Exists(other));
    }

    // T43
    [Fact]
    public void Keeps_what_Windows_needs_for_the_next_restart()
    {
        var source = _folder.AddFile(@"Temp\setup\new version.dll");
        var destination = _folder.AddFile(@"Temp\setup\old version.dll");
        var deleted = _folder.AddFile(@"Temp\deleted.tmp");
        var folder = _folder.AddFolder(@"Temp\whole folder");
        var inner = _folder.AddFile(@"Temp\whole folder\sub\inner.txt");
        var future = _folder.AddFolder(@"Temp\future");
        var other = _folder.AddFile(@"Temp\setup\other.txt");
        var similar = _folder.AddFile(@"Temp\whole folder 2\file.txt");
        string[] entries =
        [
            @"\??\" + deleted, "",
            @"\??\" + source, @"!\??\" + destination.ToUpperInvariant(),
            @"*1\??\" + folder, "",
            @"\??\C:\Missing\file.txt", @"\??\" + future + @"\not there yet.dll",
        ];
        var rules = Rules(() => RestartList.Parse(entries));
        var target = new FolderTarget("test", () => [_target]);

        var analysis = new FolderAnalyzer(target, rules).Analyze(TestContext.Current.CancellationToken);

        Assert.Equal(
            new[] { deleted, destination, folder, future, source }.Order(StringComparer.Ordinal),
            analysis.OfType<SkippedItem>().Where(item => item.Reason == SkipReason.NeededForRestart)
                .Select(item => item.Location).Order(StringComparer.Ordinal));
        Assert.Equal(
            new[] { other, similar, Path.GetDirectoryName(similar)! }.Order(StringComparer.Ordinal),
            analysis.OfType<FoundItem>().Select(item => item.Location).Order(StringComparer.Ordinal));

        // Even if the preview had offered everything.
        var result = Clean(Analyze(), new FolderCleaner(target, rules, _ => false));

        Assert.Equal((2, 1), (result.DeletedFiles, result.DeletedFolders));
        Assert.All([source, destination, deleted, inner], file => Assert.True(File.Exists(file)));
        Assert.True(Directory.Exists(future));
        Assert.Contains(new SkippedItem(inner, SkipReason.NeededForRestart), result.Skipped);
    }

    // T43
    [Fact]
    public void Recognises_short_names_on_the_list_for_the_restart()
    {
        var file = _folder.AddFile(@"Temp\a rather long folder\a rather long name.txt");
        var shortName = GetShortPath(file);
        Assert.SkipWhen(shortName == file, "This drive has no short names.");
        var future = GetShortPath(Path.GetDirectoryName(file)!) + @"\not there yet.txt";

        var list = RestartList.Parse([@"\??\" + shortName, "", @"\??\C:\x", @"!\??\" + future])!;

        Assert.True(list.Covers(file));
        Assert.True(list.Covers(_folder.PathOf(@"Temp\a rather long folder\not there yet.txt")));
    }

    // T44
    [Fact]
    public void Keeps_what_an_installer_has_added_since_the_preview()
    {
        var added = _folder.AddFile(@"Temp\added.txt");
        var other = _folder.AddFile(@"Temp\other.txt");
        string[] entries = [];
        var rules = Rules(() => RestartList.Parse(entries));
        var target = new FolderTarget("test", () => [_target]);
        var items = new FolderAnalyzer(target, rules).Analyze(TestContext.Current.CancellationToken).OfType<FoundItem>().ToList();
        Assert.Equal(2, items.Count);

        entries = [@"\??\" + added, ""];
        var result = Clean(items, new FolderCleaner(target, rules, _ => false));

        Assert.Equal([new SkippedItem(added, SkipReason.NeededForRestart)], result.Skipped);
        Assert.True(File.Exists(added));
        Assert.False(File.Exists(other));
    }

    // T44
    [Theory]
    [InlineData(false, SkipReason.UnknownRestart)]
    [InlineData(true, SkipReason.NeededForRestart)]
    public void Keeps_the_whole_target_if_the_list_is_unreadable_or_names_the_target(bool isReadable, SkipReason reason)
    {
        var file = _folder.AddFile(@"Temp\file.txt");
        var items = Analyze();
        var rules = Rules(() => isReadable ? RestartList.Parse([@"\??\" + _folder.Root + @"\", ""]) : null);
        var target = new FolderTarget("test", () => [_target]);

        Assert.Equal(
            [new SkippedItem(_target, reason)],
            new FolderAnalyzer(target, rules).Analyze(TestContext.Current.CancellationToken));
        Assert.Equal([new SkippedItem(file, reason)], Clean(items, new FolderCleaner(target, rules, _ => false)).Skipped);
        Assert.True(File.Exists(file));
    }

    // T43, T44
    [Fact]
    public void Keeps_a_single_file_that_Windows_needs_for_the_next_restart()
    {
        var file = _folder.AddFile(@"Temp\MEMORY.DMP");
        var target = new FolderTarget("test", () => [], Files: [file]);
        var rules = Rules(() => RestartList.Parse([@"\??\" + file, ""]));

        Assert.Equal(
            [new SkippedItem(file, SkipReason.NeededForRestart)],
            new FolderAnalyzer(target, rules).Analyze(TestContext.Current.CancellationToken));
        Clean(Analyze(), new FolderCleaner(target, rules, _ => false));

        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Reports_what_Windows_says_about_open_files()
    {
        var file = _folder.AddFile(@"Temp\file.txt");
        using var target = TargetFolder.Open(new TargetPlace(_target), Rules().Value, out _);
        using var first = target!.Folder.OpenFile("file.txt");

        Assert.Equal(32, Assert.Throws<Win32Exception>(() => target.Folder.OpenFile("file.txt")).NativeErrorCode);
        Assert.Equal(file, first.ReadFinalPath());
        Assert.False(target.Folder.IsSynced());
    }

    private static unsafe string GetShortPath(string path)
    {
        var buffer = stackalloc char[1024];
        var length = GetShortPathNameW(path, buffer, 1024);
        return new string(buffer, 0, (int)length);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern unsafe uint GetShortPathNameW(string path, char* shortPath, uint length);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(
        string path, FileAccess access, FileShare share, nint security, FileMode mode, int flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle file, uint code, nint input, int inputSize, nint output, int outputSize, nint returned, nint overlapped);

    private void AddDatabase()
    {
        _folder.AddFile(@"Temp\data.db");
        _folder.AddFile(@"Temp\data.db-wal");
        _folder.AddFile(@"Temp\data.db-shm");
        _folder.AddFile(@"Temp\data.db-journal");
    }

    /// <summary>Two writes in quick succession can get the same time. A user is never that fast.</summary>
    private void WaitForNextWriteTime(string file)
    {
        var clock = _folder.PathOf("clock.txt");
        do
        {
            File.WriteAllText(clock, "");
        }
        while (File.GetLastWriteTimeUtc(clock) <= File.GetLastWriteTimeUtc(file));
    }

    // Never with the real list for the restart, because nobody knows what is on it.
    private static Lazy<TargetRules> Rules(Func<RestartList?>? restartList = null) =>
        new(() => new TargetRules(readRestartList: restartList ?? (() => RestartList.Empty)));

    private static FolderCleaner Create(
        string target, Action<string>? beforeDeletion = null, TimeSpan minimumAge = default, TimeSpan offset = default) =>
        new(new FolderTarget("test", () => [target], minimumAge), Rules(), _ => false, new ShiftedTime(offset))
        {
            BeforeDeletion = beforeDeletion,
        };

    private List<FoundItem> Analyze(string? target = null) =>
    [
        .. new FolderAnalyzer(new FolderTarget("test", () => [target ?? _target]), Rules())
            .Analyze(TestContext.Current.CancellationToken).OfType<FoundItem>(),
    ];

    private CleaningResult Clean(IEnumerable<FoundItem> items, FolderCleaner? cleaner = null) =>
        (cleaner ?? Create(_target)).Clean(items, [], TestContext.Current.CancellationToken);

    /// <summary>Makes items of everything, even of what the analysis leaves out.</summary>
    private static List<FoundItem> ReadItems(string folder)
    {
        var items = new List<FoundItem>();

        // The reader itself refuses to follow a junction on the way.
        foreach (var entry in DirectoryReader.Read(OpenItem.FindFinalPath(folder)!, out _))
        {
            var path = Path.Join(folder, entry.Name);
            var version = entry.Version;
            if (entry.IsDirectory && !entry.IsRedirection)
            {
                items.AddRange(ReadItems(path));
                DirectoryReader.Read(path, out var current);
                version = current.Version;
            }

            items.Add(new FoundItem(path, entry.IsDirectory ? 0 : entry.Size, entry.IsDirectory, version));
        }

        return items;
    }
}
