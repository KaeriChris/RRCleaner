using System.Diagnostics;
using System.Runtime.InteropServices;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Windows;
using Xunit;

namespace RRCleaner.Core.Tests.Cleaning;

/// <summary>The part of rule B7 about folders in a temp folder.</summary>
public sealed class UsedFolderTests : IDisposable
{
    private readonly TestFolder _folder = new();
    private readonly FolderTarget _target;

    public UsedFolderTests() => _target =
        new FolderTarget("test", () => [_folder.PathOf("Temp")], TimeSpan.FromHours(24), KeepsUsedFolders: true);

    public void Dispose() => _folder.Dispose();

    // T51
    [Theory]
    [InlineData("program", false)]
    [InlineData("program", true)]
    [InlineData("dll", false)]
    [InlineData("dll", true)]
    [InlineData("read-only dll", false)]
    [InlineData("read-only dll", true)]
    [InlineData("file", false)]
    [InlineData("file", true)]
    [InlineData("working folder", false)]
    [InlineData("working folder", true)]
    [InlineData("unreadable folder", false)]
    [InlineData("unreadable folder", true)]
    public void Keeps_the_whole_folder_if_something_in_it_is_in_use(string kind, bool isTooRecent)
    {
        _folder.AddFile(@"Temp\app\data.zip");
        _folder.AddFile(@"Temp\app\lang\de.json");
        _folder.AddFolder(@"Temp\app\used");
        _folder.AddFile(@"Temp\other\file.txt");
        _folder.AddFile(@"Temp\loose.txt");
        TimeProvider time;
        if (isTooRecent)
        {
            Thread.Sleep(2000);
            var before = DateTimeOffset.UtcNow;
            Create(kind);
            time = new ShiftedTime(before + TimeSpan.FromHours(24) - TimeSpan.FromSeconds(1) - DateTimeOffset.UtcNow);
        }
        else
        {
            Create(kind);
            time = new ShiftedTime(TimeSpan.FromDays(2));
        }

        List<string> content = [.. _folder.List().Where(path => path.StartsWith(@"Temp\app", StringComparison.Ordinal))];
        CleaningResult result;
        using (Use(kind))
        {
            var found = Analyze(time);
            Assert.Contains(found, item => item.Location == _folder.PathOf(@"Temp\app\data.zip"));
            result = Clean(found, time);
        }

        Assert.Equal(["Temp", .. content], _folder.List());
        Assert.Equal((2, 1), (result.DeletedFiles, result.DeletedFolders));
        Assert.Contains(
            new SkippedItem(_folder.PathOf(@"Temp\app\data.zip"), SkipReason.PartOfUsedFolder), result.Skipped);
        Assert.Single(result.Skipped, item => item.Reason is SkipReason.InUse or SkipReason.Refused);
    }

    // T51
    [Fact]
    public void A_new_file_in_use_counts_too()
    {
        _folder.AddFile(@"Temp\app\data.zip");
        var time = new ShiftedTime(TimeSpan.FromDays(2));
        var found = Analyze(time);
        var file = _folder.AddFile(@"Temp\app\new.log");

        CleaningResult result;
        using (File.OpenRead(file))
        {
            result = Clean(found, time);
        }

        Assert.Equal(0, result.DeletedFiles);
        Assert.Contains(new SkippedItem(file, SkipReason.InUse), result.Skipped);
    }

    // T52
    [Fact]
    public void Leaves_the_rest_of_the_folder_if_something_is_opened_meanwhile()
    {
        _folder.AddFile(@"Temp\app\a.txt");
        _folder.AddFile(@"Temp\app\b\1.txt");
        _folder.AddFile(@"Temp\app\b\2.txt");
        _folder.AddFile(@"Temp\app\c\3.txt");
        _folder.AddFile(@"Temp\other\file.txt");
        var time = new ShiftedTime(TimeSpan.FromDays(2));
        List<FileStream> open = [];
        var cleaner = new FolderCleaner(_target, Rules(), _ => false, time)
        {
            BeforeDeletion = path =>
            {
                if (path == _folder.PathOf(@"Temp\app\a.txt"))
                {
                    open.Add(File.OpenRead(_folder.PathOf(@"Temp\app\b\1.txt")));
                    open.Add(File.OpenRead(_folder.PathOf(@"Temp\app\c\3.txt")));
                }
            },
        };

        var result = cleaner.Clean(Analyze(time), [], TestContext.Current.CancellationToken);
        open.ForEach(file => file.Dispose());

        Assert.Equal((2, 1), (result.DeletedFiles, result.DeletedFolders));
        Assert.True(File.Exists(_folder.PathOf(@"Temp\app\b\2.txt")));
        Assert.False(Directory.Exists(_folder.PathOf(@"Temp\other")));
        Assert.Single(result.Skipped, item => item.Reason == SkipReason.InUse);
        Assert.Contains(result.Skipped, item => item.Reason == SkipReason.PartOfUsedFolder);
    }

    [Fact]
    public void Folders_without_something_to_delete_are_left_alone()
    {
        _folder.AddFile(@"Temp\app\data.zip");
        _folder.AddFile(@"Temp\other\file.txt");
        var time = new ShiftedTime(TimeSpan.FromDays(2));
        var found = Analyze(time).FindAll(item => item.Location.Contains("other", StringComparison.Ordinal));

        using (File.OpenRead(_folder.PathOf(@"Temp\app\data.zip")))
        {
            Assert.Empty(Clean(found, time).Skipped);
        }
    }

    [Fact]
    public void A_folder_that_is_gone_is_reported_as_such()
    {
        var file = _folder.AddFile(@"Temp\app\data.zip");
        var time = new ShiftedTime(TimeSpan.FromDays(2));
        var found = Analyze(time);
        Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);

        Assert.All(Clean(found, time).Skipped, item => Assert.Equal(SkipReason.Missing, item.Reason));
    }

    [Fact]
    public void Applies_to_both_temp_folders_and_nothing_else()
    {
        var targets = FolderTarget.OfUser(UserFolders.OfCurrentUser())
            .Concat(FolderTarget.OfSystem(SystemFolders.OfThisComputer()));

        Assert.Equal(["user.temp", "windows.temp"], targets.Where(target => target.KeepsUsedFolders).Select(target => target.Id));
    }

    private string Used => _folder.PathOf(@"Temp\app\used");

    private void Create(string kind)
    {
        switch (kind)
        {
            case "program":
                File.Copy(Path.Join(Environment.SystemDirectory, "PING.EXE"), Path.Join(Used, "program.exe"));
                break;
            case "dll":
            case "read-only dll":
                File.Copy(Path.Join(Environment.SystemDirectory, "version.dll"), Path.Join(Used, "loaded.dll"));
                File.SetAttributes(
                    Path.Join(Used, "loaded.dll"), kind == "dll" ? FileAttributes.Normal : FileAttributes.ReadOnly);
                break;
            default:
                _folder.AddFile(@"Temp\app\used\file.log");
                break;
        }
    }

    private IDisposable Use(string kind)
    {
        switch (kind)
        {
            case "program":
                return Run(Path.Join(Used, "program.exe"), "");
            case "working folder":
                return Run(Path.Join(Environment.SystemDirectory, "PING.EXE"), Used);
            case "file":
                return new FileStream(
                    Path.Join(Used, "file.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            case "unreadable folder":
                return _folder.Lock(@"Temp\app\used");
            default:
                var library = NativeLibrary.Load(Path.Join(Used, "loaded.dll"));
                return new Restorer(() => NativeLibrary.Free(library));
        }
    }

    private static Restorer Run(string program, string folder)
    {
        var process = Process.Start(new ProcessStartInfo(program, ["-n", "100", "127.0.0.1"])
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
        })!;

        if (folder.Length > 0)
        {
            // Before its first output, the program may not have opened its working folder yet.
            Assert.NotNull(process.StandardOutput.ReadLine());
        }

        return new Restorer(() =>
        {
            process.Kill();
            process.WaitForExit();
            process.Dispose();
        });
    }

    private List<FoundItem> Analyze(TimeProvider time) =>
        [.. new FolderAnalyzer(_target, Rules(), time).Analyze(TestContext.Current.CancellationToken).OfType<FoundItem>()];

    private CleaningResult Clean(List<FoundItem> items, TimeProvider time) =>
        new FolderCleaner(_target, Rules(), _ => false, time).Clean(items, [], TestContext.Current.CancellationToken);

    private static Lazy<TargetRules> Rules() => new(() => new TargetRules(readRestartList: () => RestartList.Empty));
}
