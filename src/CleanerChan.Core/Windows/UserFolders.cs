namespace CleanerChan.Core.Windows;

/// <summary>
/// The current user's AppData folders. They come from Windows and not from environment variables,
/// which any program of the user can change.
/// </summary>
public sealed class UserFolders
{
    // Only for tests, so that nothing outside this assembly can choose the folders.
    internal UserFolders(string localAppData, string roamingAppData)
    {
        LocalAppData = localAppData;
        RoamingAppData = roamingAppData;
    }

    public string LocalAppData { get; }

    public string RoamingAppData { get; }

    public static UserFolders OfCurrentUser() =>
        new(KnownFolder.GetPath(KnownFolder.LocalAppData), KnownFolder.GetPath(KnownFolder.RoamingAppData));
}
