using RRCleaner.Core.Windows;
using Xunit;

namespace RRCleaner.Core.Tests.Windows;

public class KnownFolderTests
{
    [Fact]
    public void Knows_the_path_of_a_missing_folder()
    {
        // The folder for files that wait to be burned to a disc. It only exists once it has been used.
        var path = KnownFolder.GetPath(new Guid("9E52AB10-F80D-49DF-ACB8-4330F5687855"));

        Assert.StartsWith(KnownFolder.GetPath(KnownFolder.LocalAppData), path, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Fails_if_Windows_does_not_know_the_folder()
    {
        Assert.Throws<IOException>(() => KnownFolder.GetPath(Guid.NewGuid()));
    }
}
