using RRCleaner.Core.Windows;
using Xunit;

namespace RRCleaner.Core.Tests.Windows;

public sealed class OpenItemTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Lists_a_folder_each_time_anew()
    {
        _folder.AddFile("a");
        var way = new List<OpenItem> { OpenItem.OpenDrive(Path.GetPathRoot(_folder.Root)!) };
        foreach (var name in _folder.Root[3..].Split('\\'))
        {
            way.Add(way[^1].OpenFolder(name, forDeletion: false));
        }

        Assert.Equal("a", Assert.Single(way[^1].List()).Name);
        _folder.AddFile("b");
        Assert.Equal(["a", "b"], way[^1].List().Select(entry => entry.Name).Order());

        way.ForEach(item => item.Dispose());
    }
}
