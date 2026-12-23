using CleanerChan.Core.Analysis;
using CleanerChan.Core.Recycling;

namespace CleanerChan.Core.Tests.Recycling;

internal sealed class FakeRecycleBin(params RecycledItem[] items) : IRecycleBin
{
    public List<RecycledItem> Items { get; } = [.. items];

    /// <summary>Items that Windows counts but does not list.</summary>
    public int Hidden { get; set; }

    public Action<string>? OnEmpty { get; set; }

    public RecycledItem? OpenItem { get; set; }

    public HashSet<RecycledItem> LeftOnDisk { get; } = [];

    public bool CannotBeListed { get; set; }

    public IReadOnlyList<RecycledItem> List() => CannotBeListed ? throw new IOException() : [.. Items];

    public SkipReason? FindObstacle(RecycledItem item, CancellationToken cancellationToken) =>
        item == OpenItem ? SkipReason.InUse : null;

    public bool IsOnDisk(RecycledItem item) => LeftOnDisk.Contains(item);

    public long Count(string drive) => Items.Count(item => item.Drive == drive) + Hidden;

    public void Empty(string drive)
    {
        if (OnEmpty is not null)
        {
            OnEmpty(drive);
        }
        else
        {
            Items.RemoveAll(item => item.Drive == drive);
        }
    }
}
