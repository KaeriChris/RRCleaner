using System.Diagnostics;
using CleanerChan.Core.Analysis;
using CleanerChan.Core.Recycling;
using Xunit;

namespace CleanerChan.Core.Tests.Recycling;

/// <summary>Checks the look at the disk in a test folder instead of the real recycle bin.</summary>
public sealed class StoredItemTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    // T40
    [Theory]
    [InlineData("$R1", "$R1")]
    [InlineData("$R2", @"$R2\deep\inner.txt")]
    public void Finds_open_files(string item, string file)
    {
        _folder.AddFile(@"$R2\other.txt");
        var path = _folder.AddFile(file, "a");
        Assert.Null(Find(item));

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            Assert.Equal(SkipReason.InUse, Find(item));
        }

        Assert.Null(Find(item));
        Assert.Equal("a", File.ReadAllText(path));
    }

    // T40: a running program can be moved to the recycle bin, but not deleted there.
    [Fact]
    public void Finds_running_programs()
    {
        var program = _folder.AddFile(@"$R1\program.exe");
        File.Copy(Path.Join(Environment.SystemDirectory, "cmd.exe"), program, overwrite: true);
        using var process = Process.Start(new ProcessStartInfo(program, ["/c", "pause"])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        })!;
        process.StandardOutput.Read();

        Assert.Equal(SkipReason.InUse, Find("$R1"));

        process.Kill();
        process.WaitForExit();
    }

    [Fact]
    public void Read_only_files_are_no_obstacle()
    {
        var file = _folder.AddFile(@"$R1\file.txt");
        File.SetAttributes(file, FileAttributes.ReadOnly);

        Assert.Null(Find("$R1"));
        Assert.True(File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly));
    }

    [Fact]
    public void Does_not_look_behind_redirections()
    {
        var outside = _folder.AddFile(@"Outside\open.txt");
        _folder.AddFolder("$R1");
        _folder.AddJunction(@"$R1\link", _folder.PathOf("Outside"));

        using (new FileStream(outside, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(Find("$R1"));
        }
    }

    [Fact]
    public void What_cannot_be_checked_counts_as_an_obstacle() => Assert.Equal(SkipReason.Refused, Find("$R9"));

    [Fact]
    public void Can_be_cancelled()
    {
        _folder.AddFile(@"$R1\file.txt");
        Assert.Throws<OperationCanceledException>(
            () => StoredItem.FindObstacle(_folder.PathOf("$R1"), new CancellationToken(canceled: true)));
    }

    // T42
    [Fact]
    public void Knows_what_is_still_on_the_disk()
    {
        Assert.True(StoredItem.Exists(_folder.AddFile("$R1")));
        Assert.True(StoredItem.Exists(_folder.AddFolder("$R2")));
        Assert.False(StoredItem.Exists(_folder.PathOf("$R3")));
        Assert.False(StoredItem.Exists(_folder.PathOf(@"$R4\file.txt")));
    }

    private SkipReason? Find(string item) =>
        StoredItem.FindObstacle(_folder.PathOf(item), TestContext.Current.CancellationToken);
}
