using System.Runtime.InteropServices;
using CleanerChan.Core.Exclusions;
using CleanerChan.Core.Windows;
using Xunit;

namespace CleanerChan.Core.Tests.Exclusions;

public sealed partial class ExclusionTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(ExclusionKind.Folder, @"C:\Temp", @"C:\Temp", true)]
    [InlineData(ExclusionKind.Folder, @"C:\Temp", @"c:\temp\A\b.txt", true)]
    [InlineData(ExclusionKind.Folder, @" ""C:/Temp/"" ", @"C:\Temp\a.txt", true)]
    [InlineData(ExclusionKind.Folder, @"C:\Temp\x\..", @"C:\Temp\a.txt", true)]
    [InlineData(ExclusionKind.Folder, @"C:\", @"C:\Temp\a.txt", true)]
    [InlineData(ExclusionKind.Folder, @"C:\Temp", @"C:\Temp2\a.txt", false)]
    [InlineData(ExclusionKind.Folder, @"C:\Temp", @"D:\Temp\a.txt", false)]
    [InlineData(ExclusionKind.File, @"C:\Temp\a.txt", @"C:\TEMP\a.txt", true)]
    [InlineData(ExclusionKind.File, @"C:\Temp\a", @"C:\Temp\a\b.txt", false)]
    public void Path_covers_only_itself_and_the_content_of_a_folder(
        ExclusionKind kind, string typed, string path, bool isCovered) =>
        Assert.Equal(isCovered, Exclusion.TryCreate(kind, typed)!.CoversPath(path));

    [Theory]
    [InlineData("")]
    [InlineData("Temp")]
    [InlineData(@"\Temp")]
    [InlineData("C:")]
    [InlineData("C:Temp")]
    [InlineData(@"\\server\share\a")]
    [InlineData(@"\\?\C:\Temp")]
    public void Incomplete_paths_are_refused(string typed) =>
        Assert.Null(Exclusion.TryCreate(ExclusionKind.Folder, typed));

    [Fact]
    public void Short_path_covers_the_long_one()
    {
        var file = _folder.AddFile(@"A folder with a long name\a.txt");
        var buffer = new char[1024];
        var length = GetShortPathNameW(Path.GetDirectoryName(file)!, buffer, (uint)buffer.Length);
        var shortPath = new string(buffer, 0, (int)length);
        Assert.SkipUnless(shortPath.Contains('~', StringComparison.Ordinal), "This drive has no short names.");

        Assert.True(Exclusion.TryCreate(ExclusionKind.Folder, shortPath)!.CoversPath(file));
    }

    [Theory]
    [InlineData("bahn.de", "bahn.de")]
    [InlineData("https://www.Bahn.de:443/reise?a=b#c", "bahn.de")]
    [InlineData(".www.münchen.de", "xn--mnchen-3ya.de")]
    [InlineData("alice.github.io", "alice.github.io")]
    [InlineData("192.168.0.1", "192.168.0.1")]
    public void Site_is_the_same_as_in_the_cookie_list(string typed, string site)
    {
        var exclusion = Exclusion.TryCreate(ExclusionKind.Site, typed);

        Assert.Equal(site, exclusion?.Value);
        Assert.True(exclusion!.CoversSite(site));
        Assert.False(exclusion.CoversSite("x" + site));
        Assert.False(exclusion.CoversPath(@"C:\" + site));
    }

    [Theory]
    [InlineData("")]
    [InlineData("bahn")]
    [InlineData("kein ort.de")]
    public void Invalid_sites_are_refused(string typed) => Assert.Null(Exclusion.TryCreate(ExclusionKind.Site, typed));

    [Fact]
    public void Saved_exclusions_are_loaded_unchanged()
    {
        var store = new ExclusionStore(new UserFolders(_folder.Root, _folder.Root));
        Assert.Empty(store.Load());
        List<Exclusion> exclusions =
        [
            Exclusion.TryCreate(ExclusionKind.Folder, @"D:\Projekte")!,
            Exclusion.ForFile(@"C:\Temp\ends with a dot."),
            Exclusion.ForSite("bahn.de"),
            Exclusion.ForSite(""),
        ];

        store.Save([Exclusion.ForSite("alt.de")]);
        store.Save(exclusions);

        Assert.Equal(exclusions, store.Load());
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("""[{ "Kind": "Folder" }]""")]
    [InlineData("""[{ "Kind": "Folder", "Value": "Temp" }]""")]
    [InlineData("""[{ "Kind": "Unknown", "Value": "C:\\Temp" }]""")]
    public void Damaged_file_is_reported_and_not_taken_for_an_empty_list(string content)
    {
        _folder.AddFile(@"CleanerChan\exclusions.json", content);

        Assert.Throws<IOException>(() => new ExclusionStore(new UserFolders(_folder.Root, _folder.Root)).Load());
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetShortPathNameW(string longPath, [Out] char[] shortPath, uint length);
}
