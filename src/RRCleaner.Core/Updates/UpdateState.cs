using RRCleaner.Core.Analysis;

namespace RRCleaner.Core.Updates;

/// <summary>What Windows Update says about itself (rule C8).</summary>
/// <param name="IsInstalling">False proves nothing, because Windows does not even set it during real installations.</param>
/// <param name="ResultCode">Tells whether the search was complete (OperationResultCode).</param>
/// <param name="HasDownload">
/// True if an update is downloaded but not installed. During an installation, that stays true until its end.
/// </param>
internal readonly record struct UpdateState(bool NeedsRestart, bool IsInstalling, int ResultCode, bool HasDownload)
{
    public const int Succeeded = 2; // orcSucceeded

    /// <summary>Why nothing may be deleted, or null.</summary>
    public SkipReason? Obstacle =>
        NeedsRestart ? SkipReason.UpdateNeedsRestart
        : IsInstalling || HasDownload ? SkipReason.UpdatePending
        : ResultCode != Succeeded ? SkipReason.UnknownUpdates
        : null;
}
