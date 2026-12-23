using RRCleaner.Core.Browsers;
using RRCleaner.Core.Windows;
using Xunit;

namespace RRCleaner.Core.Tests.Browsers;

public sealed class BrowserProfileFinderTests : IDisposable
{
    private const string UserData = @"Local\Google\Chrome\User Data";

    private readonly TestFolder _folder = new();
    private readonly BrowserProfileFinder _finder;

    public BrowserProfileFinderTests()
    {
        _finder = new BrowserProfileFinder(new UserFolders(_folder.PathOf("Local"), _folder.PathOf("Roaming")));
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Finds_nothing_without_browsers()
    {
        Assert.All(Enum.GetValues<Browser>(), browser => Assert.Empty(_finder.Find(browser)));
    }

    [Fact]
    public void Finds_nothing_in_unreadable_folders()
    {
        _folder.AddFile($@"{UserData}\Default\Preferences");
        _folder.AddFile(@"Roaming\Mozilla\Firefox\Profiles\a.default\prefs.js");
        using (_folder.Lock(UserData))
        using (_folder.Lock(@"Roaming\Mozilla\Firefox\Profiles"))
        {
            Assert.Empty(_finder.Find(Browser.Chrome));
            Assert.Empty(_finder.Find(Browser.Firefox));
        }

        Assert.Single(_finder.Find(Browser.Chrome));
    }

    [Fact]
    public void Finds_chromium_profiles_with_their_names()
    {
        _folder.AddFile($@"{UserData}\Default\Preferences");
        _folder.AddFile($@"{UserData}\Profile 2\Preferences");
        _folder.AddFile($@"{UserData}\System Profile\Preferences");
        _folder.AddFile($@"{UserData}\Guest Profile\Preferences");
        _folder.AddFolder($@"{UserData}\ShaderCache");
        _folder.AddFile(
            $@"{UserData}\Local State",
            """{"profile":{"info_cache":{"Default":{"name":"Arbeit"},"..\\..":{"name":"Fremd"}}}}""");

        var profiles = _finder.Find(Browser.Chrome);

        Assert.Equal(["Arbeit", "Profile 2"], profiles.Select(profile => profile.Name).Order(StringComparer.Ordinal));
        Assert.Contains(profiles, profile => profile.DataFolder == _folder.PathOf($@"{UserData}\Default"));
        Assert.Empty(_finder.Find(Browser.Edge));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"profile":{"info_cache":{"Default":{"name":5}}}}""")]
    public void Falls_back_to_the_folder_name(string localState)
    {
        _folder.AddFile($@"{UserData}\Default\Preferences");
        _folder.AddFile($@"{UserData}\Local State", localState);

        Assert.Equal("Default", Assert.Single(_finder.Find(Browser.Chrome)).Name);
    }

    [Fact]
    public void Finds_firefox_profiles_with_the_cache_in_a_separate_folder()
    {
        var data = _folder.AddFolder(@"Roaming\Mozilla\Firefox\Profiles\a1b2.default-release");
        _folder.AddFile(@"Roaming\Mozilla\Firefox\Profiles\a1b2.default-release\prefs.js");
        _folder.AddFolder(@"Roaming\Mozilla\Firefox\Profiles\never-used");

        var profile = Assert.Single(_finder.Find(Browser.Firefox));

        Assert.Equal("default-release", profile.Name);
        Assert.Equal(data, profile.DataFolder);
        Assert.Equal(
            [_folder.PathOf(@"Local\Mozilla\Firefox\Profiles\a1b2.default-release\cache2")], profile.CacheFolders);
    }
}
