namespace CleanerChan.Core.Browsers;

/// <summary>One profile of an installed browser.</summary>
/// <param name="Name">The name the user sees in the browser, or the folder name if there is none.</param>
/// <param name="DataFolder">Holds cookies, logins and other databases of the profile.</param>
/// <param name="CacheFolders">Folders that only hold cached data. Some may not exist.</param>
public sealed record BrowserProfile(
    Browser Browser, string Name, string DataFolder, IReadOnlyList<string> CacheFolders);
