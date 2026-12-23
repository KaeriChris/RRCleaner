using RRCleaner.Core.Windows;
using Xunit;

namespace RRCleaner.Core.Tests.Windows;

public class RestartListTests
{
    [Fact]
    public void Knows_everything_in_a_listed_folder_and_every_folder_above()
    {
        var list = RestartList.Parse([@"\??\C:\Missing\a\", "", @"\??\D:\x.txt", @"!\??\D:\Missing\\y.txt", "", ""])!;

        Assert.True(list.Covers(@"c:\missing\A"));
        Assert.True(list.Covers(@"C:\Missing\a\b\c.txt"));
        Assert.True(list.Covers(@"D:\Missing\y.txt"));
        Assert.False(list.Covers(@"C:\Missing\ab"));
        Assert.False(list.Covers(@"C:\Missing"));
        Assert.True(list.NeedsFolder(@"C:\Missing"));
        Assert.False(list.NeedsFolder(@"C:\Miss"));

        var part = list.For(@"C:\Missing");
        Assert.True(part.Covers(@"C:\Missing\a\b"));
        Assert.False(part.Covers(@"D:\x.txt"));
        Assert.True(list.For(@"C:\Missing\a\b").Covers(@"C:\Missing\a\b\c"));
    }

    [Theory]
    [InlineData(@"C:\file.txt")]
    [InlineData(@"\??\C:")]
    [InlineData(@"\??\C:file.txt")]
    [InlineData(@"\??\C:\a\..\b")]
    [InlineData(@"\??\C:\a/b")]
    [InlineData(@"\??\C:\a.txt:stream")]
    [InlineData(@"\??\UNC\server\share\file.txt")]
    [InlineData(@"\??\Volume{00000000-0000-0000-0000-000000000000}\file.txt")]
    [InlineData(@"\Device\HarddiskVolume1\file.txt")]
    [InlineData(@"x\??\C:\file.txt")]
    [InlineData(" ")]
    public void Does_not_guess(string entry) => Assert.Null(RestartList.Parse([@"\??\C:\a.txt", "", entry, ""]));

    // Only reads. What is on the list of this computer does not matter.
    [Fact]
    public void Reads_the_real_list_without_an_error() => RestartList.Read();
}
