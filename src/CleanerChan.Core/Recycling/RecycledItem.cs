using CleanerChan.Core.Analysis;
using CleanerChan.Core.Exclusions;

namespace CleanerChan.Core.Recycling;

/// <summary>A file or folder in the recycle bin.</summary>
/// <param name="Location">Where it was before the user deleted it.</param>
/// <param name="SizeInBytes">For a folder, the size of everything in it. 0 if unknown.</param>
/// <param name="StoredAt">Where Windows keeps it now. Unique as long as it is in the recycle bin.</param>
/// <param name="DeletionTime">As a raw Windows file time.</param>
public sealed record RecycledItem(string Location, long SizeInBytes, string StoredAt, long DeletionTime)
    : FoundItem(Location, SizeInBytes, IsDirectory: false, default)
{
    /// <summary>True for a folder, which goes with everything in it.</summary>
    public bool IsFolder { get; init; }

    public bool IsSizeKnown { get; init; } = true;

    /// <summary>The recycle bin of each drive is separate. Such as "C:\".</summary>
    public string Drive => StoredAt is [_, ':', '\\', ..] ? StoredAt[..3] : "";

    /// <summary>True if the item, or something in it, was in a place that the user wants to keep.</summary>
    public bool IsCoveredBy(Exclusion exclusion)
    {
        ArgumentNullException.ThrowIfNull(exclusion);
        return exclusion.CoversPath(Location)
            || (exclusion.Kind != ExclusionKind.Site
                && exclusion.Value.StartsWith(Location + '\\', StringComparison.OrdinalIgnoreCase));
    }
}
