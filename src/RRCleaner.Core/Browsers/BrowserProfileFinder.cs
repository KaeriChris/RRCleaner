using System.Text.Json;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Browsers;

/// <summary>Finds the profiles of the regular (stable) versions of the supported browsers.</summary>
public sealed class BrowserProfileFinder(UserFolders folders)
{
    private const string OperaPath = "Opera Software";
    private const string FirefoxPath = @"Mozilla\Firefox";

    /// <summary>
    /// The folder with everything that the browser keeps for the user, for all profiles together. Large caches may be
    /// elsewhere. The folder may not exist.
    /// </summary>
    internal string GetRoot(Browser browser) => browser switch
    {
        Browser.Chrome => Path.Join(folders.LocalAppData, @"Google\Chrome\User Data"),
        Browser.Edge => Path.Join(folders.LocalAppData, @"Microsoft\Edge\User Data"),
        Browser.Brave => Path.Join(folders.LocalAppData, @"BraveSoftware\Brave-Browser\User Data"),
        Browser.Firefox => Path.Join(folders.RoamingAppData, FirefoxPath),
        Browser.Vivaldi => Path.Join(folders.LocalAppData, @"Vivaldi\User Data"),
        Browser.Opera => Path.Join(folders.RoamingAppData, OperaPath, "Opera Stable"),
        Browser.OperaGx => Path.Join(folders.RoamingAppData, OperaPath, "Opera GX Stable"),
        _ => throw new ArgumentOutOfRangeException(nameof(browser)),
    };

    /// <summary>Returns no profiles if the browser has never been used or its folder cannot be read.</summary>
    public IReadOnlyList<BrowserProfile> Find(Browser browser) => browser switch
    {
        Browser.Firefox => FindFirefox(),
        Browser.Opera or Browser.OperaGx => FindOpera(browser),
        _ => FindChromium(
            browser,
            GetRoot(browser),
            folder => [Path.Join(folder, "Cache"), Path.Join(folder, "Code Cache"), Path.Join(folder, "GPUCache")]),
    };

    // Opera keeps the large caches apart from the profile data, in a folder of the same name under Local.
    private List<BrowserProfile> FindOpera(Browser browser)
    {
        var root = GetRoot(browser);
        var localRoot = Path.Join(folders.LocalAppData, OperaPath, Path.GetFileName(root));
        return FindChromium(browser, root, folder =>
        {
            var local = Path.Join(localRoot, Path.GetFileName(folder));
            return
            [
                Path.Join(local, "Cache"),
                Path.Join(local, "System Cache"),
                Path.Join(folder, "Code Cache"),
                Path.Join(folder, "GPUCache"),
            ];
        });
    }

    /// <param name="getCacheFolders">Gets the folder of a profile.</param>
    private static List<BrowserProfile> FindChromium(
        Browser browser, string userData, Func<string, IReadOnlyList<string>> getCacheFolders)
    {
        // Folders are taken from the disk and not from "Local State", so that a manipulated file cannot
        // point to a folder elsewhere.
        var names = ReadChromiumProfileNames(Path.Join(userData, "Local State"));
        return
        [
            .. from folder in ListFolders(userData)
               let folderName = Path.GetFileName(folder)
               where folderName is not ("System Profile" or "Guest Profile")
                   && File.Exists(Path.Join(folder, "Preferences"))
               select new BrowserProfile(
                   browser,
                   names.GetValueOrDefault(folderName, folderName),
                   folder,
                   getCacheFolders(folder)),
        ];
    }

    private static string[] ListFolders(string path)
    {
        try
        {
            return Directory.GetDirectories(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static Dictionary<string, string> ReadChromiumProfileNames(string localState)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var stream = new FileStream(
                localState, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var json = JsonDocument.Parse(stream);
            if (TryGetObject(json.RootElement, "profile", out var profile)
                && TryGetObject(profile, "info_cache", out var profiles))
            {
                foreach (var entry in profiles.EnumerateObject())
                {
                    if (entry.Value.ValueKind == JsonValueKind.Object
                        && entry.Value.TryGetProperty("name", out var name)
                        && name.ValueKind == JsonValueKind.String
                        && name.GetString() is { Length: > 0 } text)
                    {
                        names[entry.Name] = text;
                    }
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // The names are only for display. The folder names serve as a fallback.
        }

        return names;

        static bool TryGetObject(JsonElement parent, string name, out JsonElement value)
        {
            value = default;
            return parent.ValueKind == JsonValueKind.Object
                && parent.TryGetProperty(name, out value)
                && value.ValueKind == JsonValueKind.Object;
        }
    }

    private List<BrowserProfile> FindFirefox()
    {
        const string RelativePath = FirefoxPath + @"\Profiles";
        var profiles = Path.Join(folders.RoamingAppData, RelativePath);
        // Firefox keeps the cache apart from the profile data, in a folder of the same name under Local.
        return
        [
            .. from folder in ListFolders(profiles)
               where File.Exists(Path.Join(folder, "prefs.js"))
               let folderName = Path.GetFileName(folder)
               select new BrowserProfile(
                   Browser.Firefox,
                   GetFirefoxProfileName(folderName),
                   folder,
                   [Path.Join(folders.LocalAppData, RelativePath, folderName, "cache2")]),
        ];
    }

    // Folder names look like "a1b2c3d4.default-release": a random part, then the profile name.
    private static string GetFirefoxProfileName(string folderName)
    {
        var name = folderName[(folderName.IndexOf('.', StringComparison.Ordinal) + 1)..];
        return name.Length > 0 ? name : folderName;
    }
}
