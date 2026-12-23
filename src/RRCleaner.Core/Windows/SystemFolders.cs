namespace RRCleaner.Core.Windows;

/// <summary>
/// The folders that all users of the computer share. They come from Windows and not from environment variables,
/// which any program of the user can change.
/// </summary>
internal sealed record SystemFolders(string Windows, string ProgramData)
{
    public static SystemFolders OfThisComputer() =>
        new(KnownFolder.GetPath(KnownFolder.Windows), KnownFolder.GetPath(KnownFolder.ProgramData));
}
