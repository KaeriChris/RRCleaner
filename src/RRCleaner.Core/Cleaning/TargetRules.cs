using RRCleaner.Core.Analysis;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Cleaning;

/// <summary>What must never be deleted, as listed in part A of docs/loeschregeln.md.</summary>
internal sealed class TargetRules
{
    private static readonly string[] WindowsFolders =
        ["System32", "SysWOW64", "WinSxS", "servicing", "Installer", "assembly", "Fonts", "Boot"];

    private static readonly HashSet<string> NamesInDriveRoot = new(StringComparer.OrdinalIgnoreCase)
    {
        "Config.Msi", "System Volume Information", "Recovery", "Boot", "EFI",
        "bootmgr", "pagefile.sys", "swapfile.sys", "hiberfil.sys",
    };

    // Protected wherever they are, for example in a browser profile that a test tool created in the temp folder.
    private static readonly HashSet<string> FolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ssh", ".gnupg",

        // Data of browser extensions
        "Extensions", "Extension Rules", "Extension Scripts", "Extension State", "Local Extension Settings",
        "Sync Extension Settings", "Managed Extension Settings", "browser-extension-data", "extension-store",
        "extension-store-menus",
    };

    private static readonly string[] FileNames =
    [
        "bootmgr", "pagefile.sys", "swapfile.sys", "hiberfil.sys",
        "Local State", "key3.db", "Preferences", "Secure Preferences", "prefs.js",
    ];

    private static readonly string[] FileNameStarts =
    [
        "NTUSER.DAT", "UsrClass.dat", "Login Data", "logins", "signons.sqlite", "key4.db", "Bookmarks", "places.sqlite",
    ];

    private static readonly string[] FileNameEnds = [".pst", ".ost"];

    // Data that Firefox extensions store in their own folders, such as "moz-extension+++1234".
    private const string FirefoxExtensionFolderStart = "moz-extension+++";

    private static readonly Guid[] PersonalFolders =
    [
        KnownFolder.Desktop, KnownFolder.Documents, KnownFolder.Downloads, KnownFolder.Pictures, KnownFolder.Music,
        KnownFolder.Videos, KnownFolder.SavedGames, KnownFolder.OneDrive,
    ];

    private readonly string _users;
    private readonly string _profile;
    private readonly HashSet<string> _protectedFolders = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _noTargets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, bool> _isSupportedDrive;
    private readonly Func<RestartList?> _readRestartList;

    /// <param name="programFolder">Only tests set it.</param>
    /// <param name="isSupportedDrive">Only tests set it. Gets a root such as "C:\".</param>
    /// <param name="readRestartList">Only tests set it.</param>
    public TargetRules(
        string? programFolder = null,
        Func<string, bool>? isSupportedDrive = null,
        Func<RestartList?>? readRestartList = null)
    {
        _readRestartList = readRestartList ?? RestartList.Read;
        _isSupportedDrive = isSupportedDrive ?? IsLocalNtfs;
        _users = KnownFolder.GetPath(KnownFolder.UserProfiles);
        _profile = KnownFolder.GetPath(KnownFolder.Profile);
        var windows = KnownFolder.GetPath(KnownFolder.Windows);
        string[] appData =
        [
            KnownFolder.GetPath(KnownFolder.LocalAppData),
            KnownFolder.GetPath(KnownFolder.LocalAppDataLow),
            KnownFolder.GetPath(KnownFolder.RoamingAppData),
        ];

        foreach (var name in WindowsFolders)
        {
            Protect(Path.Join(windows, name));
        }

        foreach (var folder in PersonalFolders.Select(KnownFolder.FindPath).OfType<string>())
        {
            Protect(folder);
        }

        foreach (var folder in appData)
        {
            foreach (var name in new[] { "Protect", "Crypto", "Credentials", "Vault" })
            {
                Protect(Path.Join(folder, "Microsoft", name));
            }
        }

        Protect(Path.TrimEndingDirectorySeparator(programFolder ?? AppContext.BaseDirectory));

        _noTargets.UnionWith(
        [
            windows,
            KnownFolder.GetPath(KnownFolder.ProgramFiles),
            KnownFolder.GetPath(KnownFolder.ProgramData),
            _profile,
            .. appData,
        ]);
        if (KnownFolder.FindPath(KnownFolder.ProgramFilesX86) is { } programFilesX86)
        {
            _noTargets.Add(programFilesX86);
        }
    }

    /// <summary>
    /// Checks the location of a target (rules A2 to A4), but not whether it is behind a redirection.
    /// </summary>
    /// <returns>Null if the target is allowed.</returns>
    public SkipReason? CheckTarget(TargetPlace place)
    {
        var path = place.Folder;
        var root = Path.GetPathRoot(path);
        if (root is not [>= 'A' and <= 'Z' or >= 'a' and <= 'z', ':', '\\'])
        {
            return SkipReason.UnsupportedDrive;
        }

        var parts = path[root.Length..].Split('\\');
        if (!parts.All(OpenItem.IsValidName)
            || IsProtectedFolder(path)
            || (place.OnlyFile is { } file
                ? !OpenItem.IsValidName(file) || IsProtectedFile(place.Path)
                : _noTargets.Contains(path) || _protectedFolders.Any(folder => IsWithin(folder, path)))
            || (IsWithin(path, _users) && !IsWithin(path, _profile)))
        {
            return SkipReason.Protected;
        }

        return IsSupportedDrive(root) ? null : SkipReason.UnsupportedDrive;
    }

    /// <summary>Checks a file or folder in a target.</summary>
    /// <param name="minimumAge">Zero turns the check off.</param>
    /// <param name="now">As a raw Windows file time.</param>
    /// <returns>Null if nothing speaks against the deletion.</returns>
    public SkipReason? CheckItem(string path, DirectoryEntry entry, TimeSpan minimumAge, long now)
    {
        if (entry.IsRedirection)
        {
            return SkipReason.Redirected;
        }

        if (entry.IsDirectory ? IsProtectedFolder(path) : IsProtectedFile(path))
        {
            return SkipReason.Protected;
        }

        if (entry.IsReadOnly)
        {
            return SkipReason.ReadOnly;
        }

        // The write time alone is not enough, because unpacked files often keep their old date.
        var youngest = Math.Max(entry.CreationTime, Math.Max(entry.Version.LastWriteTime, entry.Version.ChangeTime));
        return minimumAge > TimeSpan.Zero && now - youngest < minimumAge.Ticks ? SkipReason.TooRecent : null;
    }

    /// <summary>True for the folder itself and everything in it.</summary>
    public bool IsProtectedFolder(string path)
    {
        var parts = path.Split('\\');
        return (parts.Length > 1 && NamesInDriveRoot.Contains(parts[1]))
            || parts.Any(IsProtectedFolderName)
            || _protectedFolders.Any(folder => IsWithin(path, folder));
    }

    public bool IsProtectedFile(string path)
    {
        var name = Path.GetFileName(path);
        return FileNames.Contains(name, StringComparer.OrdinalIgnoreCase)
            || FileNameStarts.Any(start => name.StartsWith(start, StringComparison.OrdinalIgnoreCase))
            || FileNameEnds.Any(end => name.EndsWith(end, StringComparison.OrdinalIgnoreCase))
            || IsProtectedFolder(Path.GetDirectoryName(path) ?? path);
    }

    /// <summary>Always reads it anew, because an installer can run at any time (rule B14).</summary>
    /// <returns>Null if the list cannot be read. Then nothing may be deleted.</returns>
    public RestartList? ReadRestartList() => _readRestartList();

    /// <param name="root">Such as "C:\".</param>
    public bool IsSupportedDrive(string root) => _isSupportedDrive(root);

    /// <summary>
    /// Compares only the text, but at folder borders: "C:\Temp2" is not within "C:\Temp".
    /// A folder is within itself.
    /// </summary>
    public static bool IsWithin(string path, string folder) =>
        path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
        && (path.Length == folder.Length || folder.EndsWith('\\') || path[folder.Length] == '\\');

    private static bool IsProtectedFolderName(string name) =>
        FolderNames.Contains(name) || name.StartsWith(FirefoxExtensionFolderStart, StringComparison.OrdinalIgnoreCase);

    private static bool IsLocalNtfs(string root)
    {
        try
        {
            var drive = new DriveInfo(root);
            return drive.DriveType == DriveType.Fixed && drive.DriveFormat == "NTFS";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // The path may contain short names such as "LONGNA~1" or lead through a redirection. The real one counts too.
    private void Protect(string folder)
    {
        _protectedFolders.Add(folder);
        if (OpenItem.FindFinalPath(folder) is { } finalPath)
        {
            _protectedFolders.Add(finalPath);
        }
    }
}
