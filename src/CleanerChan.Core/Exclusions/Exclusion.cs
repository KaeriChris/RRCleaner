using System.Globalization;
using System.Runtime.InteropServices;
using CleanerChan.Core.Cookies;

namespace CleanerChan.Core.Exclusions;

public enum ExclusionKind
{
    /// <summary>A folder with everything in it.</summary>
    Folder,

    File,

    /// <summary>A site as in <see cref="CookieSite.Name"/>.</summary>
    Site,
}

/// <summary>Something that must never be cleaned.</summary>
public sealed partial record Exclusion
{
    private Exclusion(ExclusionKind kind, string value)
    {
        Kind = kind;
        Value = value;
    }

    public ExclusionKind Kind { get; }

    /// <summary>A full path, or the main domain of a site.</summary>
    public string Value { get; }

    /// <summary>Accepts what a user may type, or returns null if it is no full local path or no site.</summary>
    public static Exclusion? TryCreate(ExclusionKind kind, string? text)
    {
        var trimmed = (text ?? "").Trim().Trim('"');
        var value = kind == ExclusionKind.Site ? ToSite(trimmed) : ToPath(trimmed);
        return value is null ? null : new Exclusion(kind, value);
    }

    /// <param name="name">Exactly as in <see cref="CookieSite.Name"/>, which may also be empty or no valid host.</param>
    public static Exclusion ForSite(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return new Exclusion(ExclusionKind.Site, name);
    }

    /// <param name="location">Exactly as an analyzer found it.</param>
    public static Exclusion ForFile(string location)
    {
        ArgumentException.ThrowIfNullOrEmpty(location);
        return new Exclusion(ExclusionKind.File, location);
    }

    public bool CoversPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (Kind == ExclusionKind.Site || !path.StartsWith(Value, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // "C:\Temp" covers "C:\Temp\a", but not "C:\Temp2". Only a drive already ends with a separator.
        return path.Length == Value.Length
            || (Kind == ExclusionKind.Folder && (Value.EndsWith('\\') || path[Value.Length] == '\\'));
    }

    public bool CoversSite(string site) =>
        Kind == ExclusionKind.Site && string.Equals(Value, site, StringComparison.OrdinalIgnoreCase);

    private static string? ToPath(string text)
    {
        // Only local drives are ever cleaned, so a network path would be a mistake.
        if (text.Length < 3 || !char.IsAsciiLetter(text[0]) || text[1] != ':' || text[2] is not ('\\' or '/'))
        {
            return null;
        }

        try
        {
            return Path.TrimEndingDirectorySeparator(ToLongPath(Path.GetFullPath(text)));
        }
        catch (Exception error) when (error is ArgumentException or IOException)
        {
            return null;
        }
    }

    // Windows itself uses short names such as "C:\Users\LONGNA~1" in %TEMP%. Analyzers only report the long ones.
    private static unsafe string ToLongPath(string path)
    {
        if (!path.Contains('~', StringComparison.Ordinal))
        {
            return path;
        }

        Span<char> buffer = stackalloc char[1024];
        fixed (char* start = buffer)
        {
            var length = GetLongPathNameW(path, start, (uint)buffer.Length);
            return length > 0 && length < buffer.Length ? new string(buffer[..(int)length]) : path;
        }
    }

    private static string? ToSite(string text)
    {
        // Accepts a copied address too.
        var start = text.IndexOf("://", StringComparison.Ordinal);
        var address = start < 0 ? text : text[(start + 3)..];
        var host = address.Split('/', '?', '#')[0].Split(':')[0].Trim('.');
        try
        {
            host = new IdnMapping().GetAscii(host);
        }
        catch (ArgumentException)
        {
            return null;
        }

        var isSite = Uri.CheckHostName(host) != UriHostNameType.Unknown
            && (host.Contains('.', StringComparison.Ordinal) || host == "localhost");
        return isSite ? PublicSuffixList.Default.GetSite(host) : null;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static unsafe partial uint GetLongPathNameW(string shortPath, char* longPath, uint length);
}
