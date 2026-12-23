using CleanerChan.Core.Analysis;

namespace CleanerChan.Core.Recycling;

/// <summary>The recycle bin of the current user. All methods throw an <see cref="IOException"/> on failure.</summary>
internal interface IRecycleBin
{
    /// <summary>Lists the content on all drives.</summary>
    IReadOnlyList<RecycledItem> List();

    /// <summary>Asks Windows how many items it counts on a drive.</summary>
    /// <param name="drive">Such as "C:\".</param>
    long Count(string drive);

    /// <summary>Lets Windows delete everything in the recycle bin of a drive for good.</summary>
    void Empty(string drive);

    /// <summary>Finds out why Windows could not delete an item, for example because a file in it is open.</summary>
    /// <returns>Null if nothing is in the way.</returns>
    SkipReason? FindObstacle(RecycledItem item, CancellationToken cancellationToken);

    /// <summary>True if the item is still on the disk, even if <see cref="List"/> no longer names it.</summary>
    bool IsOnDisk(RecycledItem item);
}
