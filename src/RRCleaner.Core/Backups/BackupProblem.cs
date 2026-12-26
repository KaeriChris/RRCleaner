namespace RRCleaner.Core.Backups;

/// <summary>Why a backup could not be made, restored, taken back or removed.</summary>
public enum BackupProblem
{
    /// <summary>The user stopped it. Nothing has changed.</summary>
    Cancelled,

    /// <summary>The browser must be closed completely.</summary>
    BrowserRunning,

    /// <summary>The browser has no data here, or its folder does not exist yet.</summary>
    Missing,

    /// <summary>The data is behind a junction or link, or contains one.</summary>
    Redirected,

    /// <summary>The data is in a protected place, in a synchronized folder or not on a local NTFS drive.</summary>
    UnsupportedPlace,

    /// <summary>Windows plans changes to the data for the next restart, or does not tell.</summary>
    NeededForRestart,

    /// <summary>Another program has something open.</summary>
    InUse,

    /// <summary>Windows does not allow reading or changing something.</summary>
    Refused,

    /// <summary>The data changed while it was read, for example because the browser ran for a moment.</summary>
    Changed,

    /// <summary>Windows cannot encrypt for this user.</summary>
    CannotEncrypt,

    DiskFull,

    /// <summary>The chosen place for the backup does not work.</summary>
    CannotWrite,

    /// <summary>The backup file cannot be opened.</summary>
    CannotRead,

    /// <summary>The file is not the backup any more that the user has confirmed.</summary>
    OtherBackup,

    /// <summary>The file is no backup, or one of a newer version of this program.</summary>
    UnknownFormat,

    /// <summary>Made on another computer or by another user, so Windows does not decrypt it.</summary>
    OtherUser,

    /// <summary>The backup is incomplete or was changed.</summary>
    Damaged,

    /// <summary>The browser is older than the one that made the data, and could damage it.</summary>
    OlderBrowser,

    /// <summary>The state from before the last restoration is still there. It has to be removed first.</summary>
    PreviousExists,

    /// <summary>The user has excluded the folder.</summary>
    Excluded,

    /// <summary>Stopped between two steps. All data is still there, but the previous state is not in its place.</summary>
    Interrupted,

    /// <summary>Not everything could be removed.</summary>
    Incomplete,
}

internal sealed class BackupException(BackupProblem problem, Exception? inner = null)
    : Exception(problem.ToString(), inner)
{
    public BackupProblem Problem => problem;
}
