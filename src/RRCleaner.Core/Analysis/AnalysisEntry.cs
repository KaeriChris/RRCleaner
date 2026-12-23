namespace RRCleaner.Core.Analysis;

/// <summary>Something an analyzer came across: a <see cref="FoundItem"/> or a <see cref="SkippedItem"/>.</summary>
/// <param name="Location">Full path.</param>
public abstract record AnalysisEntry(string Location);

/// <summary>A file or folder that could be cleaned.</summary>
/// <param name="Location">Full path.</param>
/// <param name="SizeInBytes">Size of the file, or 0 for a folder.</param>
/// <param name="IsDirectory">True for a folder. All of its content is found too and comes before it.</param>
/// <param name="Version">Lets a later deletion check that the item is still the same.</param>
public record FoundItem(string Location, long SizeInBytes, bool IsDirectory, ItemVersion Version)
    : AnalysisEntry(Location);

/// <summary>A file or folder that must stay.</summary>
public sealed record SkippedItem(string Location, SkipReason Reason) : AnalysisEntry(Location);

/// <summary>Identifies an item in the state in which it was found. Times are raw Windows file times.</summary>
public readonly record struct ItemVersion(long FileId, long LastWriteTime, long ChangeTime);

public enum SkipReason
{
    /// <summary>A junction, symbolic link, mount point or cloud placeholder. It is never followed.</summary>
    Redirected,

    /// <summary>Younger than the minimum age of the target, or dated in the future.</summary>
    TooRecent,

    /// <summary>The folder could not be read.</summary>
    Unreadable,

    /// <summary>On the list of what is never deleted (rule A2), or in a place that must not be a target (A3, A4).</summary>
    Protected,

    /// <summary>Not on a local NTFS drive.</summary>
    UnsupportedDrive,

    ReadOnly,

    /// <summary>Covered by an exclusion of the user.</summary>
    Excluded,

    /// <summary>Different from what the analysis found.</summary>
    Changed,

    /// <summary>No longer there.</summary>
    Missing,

    /// <summary>Open in another program.</summary>
    InUse,

    /// <summary>In a subfolder of a temp folder in which something is in use or cannot be checked (rule B7).</summary>
    PartOfUsedFolder,

    /// <summary>The browser that owns the item is running.</summary>
    BrowserRunning,

    /// <summary>Belongs to a database of which another file has to stay.</summary>
    PartOfDatabase,

    /// <summary>A folder that still has content.</summary>
    NotEmpty,

    /// <summary>Windows refuses the deletion, for example because of missing rights.</summary>
    Refused,

    /// <summary>A database whose structure this version does not know.</summary>
    UnknownFormat,

    /// <summary>Windows still needs it for the next restart (rule B14).</summary>
    NeededForRestart,

    /// <summary>What Windows still needs for the next restart cannot be determined (rule B14).</summary>
    UnknownRestart,

    /// <summary>An update waits for its installation or is being installed (rule C8).</summary>
    UpdatePending,

    /// <summary>An update waits for a restart (rule C8).</summary>
    UpdateNeedsRestart,

    /// <summary>Windows Update is turned off, so it cannot tell what it still needs (rule C8).</summary>
    UpdatesDisabled,

    /// <summary>What Windows Update still needs cannot be determined (rule C8).</summary>
    UnknownUpdates,

    /// <summary>Belongs to an update of which something else has to stay (rule C8).</summary>
    PartOfUpdate,

    /// <summary>Windows did not tell what became of it. It may be deleted.</summary>
    Unknown,
}
