using System.Globalization;
using CleanerChan.Core.Analysis;
using CleanerChan.Core.Browsers;

namespace CleanerChan.App.ViewModels;

/// <summary>Formats numbers and names for display.</summary>
internal static class Texts
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private static readonly string SupportedBrowsers =
        $"{string.Join(", ", Enum.GetValues<Browser>().SkipLast(1).Select(Name))} und {Name(Enum.GetValues<Browser>()[^1])}";

    public static string NoBrowsers { get; } =
        $"In deinem Benutzerkonto wurde kein passender Browser gefunden. CleanerChan kennt {SupportedBrowsers}.";

    public static string Scope { get; } =
        "CleanerChan prüft nur deinen Ordner für temporäre Dateien, deinen Papierkorb sowie Caches und Cookies von "
        + $"{SupportedBrowsers}. In deinen Dokumenten, Bildern oder Downloads sucht es nicht.";

    public static string Name(Browser browser) => browser == Browser.OperaGx ? "Opera GX" : browser.ToString();

    /// <summary>In the units of the Windows Explorer, where 1 KB is 1024 bytes.</summary>
    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => Number(bytes, 30, "0.0", "GB"),
        >= 1L << 20 => Number(bytes, 20, "0", "MB"),
        >= 1L << 10 => Number(bytes, 10, "0", "KB"),
        _ => Count(bytes, "Byte", "Byte"),
    };

    /// <param name="isComplete">False if the size of something is unknown.</param>
    public static string Size(long bytes, bool isComplete) =>
        isComplete ? Size(bytes) : bytes == 0 ? "Größe unbekannt" : $"mindestens {Size(bytes)}";

    public static string Count(long count, string one, string many) =>
        $"{count.ToString("N0", German)} {(count == 1 ? one : many)}";

    /// <summary>Says how many items stay and why.</summary>
    public static string Describe(SkipReason reason, int count)
    {
        var items = Count(count, "Eintrag", "Einträge");
        return reason switch
        {
            SkipReason.TooRecent => $"{items}, noch keine 24 Stunden alt",
            SkipReason.Redirected => $"{items} mit Verweis auf einen anderen Ordner, dem CleanerChan nicht folgt",
            SkipReason.Protected => $"{items}, grundsätzlich geschützt",
            SkipReason.UnsupportedDrive => $"{items} auf einem Laufwerk, auf dem CleanerChan nichts löscht",
            SkipReason.ReadOnly => $"{items}, schreibgeschützt",
            SkipReason.Excluded => $"{items}, durch deine Ausnahmen geschützt",
            SkipReason.Changed => $"{items}, seit der Vorschau verändert",
            SkipReason.Missing => $"{items}, schon nicht mehr da",
            SkipReason.InUse => $"{items}, von einem anderen Programm geöffnet",
            SkipReason.BrowserRunning => $"{items}, weil der Browser läuft",
            SkipReason.PartOfDatabase => $"{items}, gehört zu einer Datenbank, von der ein anderer Teil bleibt",
            SkipReason.NotEmpty => $"{Count(count, "Ordner", "Ordner")}, noch nicht leer",
            SkipReason.Refused => $"{items}, von Windows nicht freigegeben",
            SkipReason.Unknown => $"{items}, Ergebnis unbekannt",
            _ => $"{items}, nicht lesbar",
        };
    }

    /// <summary>Says why the recycle bin of a drive stays as a whole.</summary>
    /// <param name="drive">Such as "C:\".</param>
    public static string DescribeRecycleBin(string drive, SkipReason reason)
    {
        var name = $"Papierkorb auf {drive.TrimEnd('\\')}";
        return reason switch
        {
            SkipReason.Unknown => $"{name}: Ergebnis unbekannt. Ein Teil kann schon gelöscht sein.",
            SkipReason.InUse => $"{name} bleibt ganz stehen, weil ein Programm darin etwas geöffnet hat",
            SkipReason.Changed => $"{name} bleibt ganz stehen, weil er sich seit der Vorschau verändert hat",
            SkipReason.Excluded => $"{name} bleibt ganz stehen, weil darin etwas zu deinen Ausnahmen gehört",
            SkipReason.UnsupportedDrive => $"{name} bleibt stehen, weil CleanerChan auf diesem Laufwerk nichts löscht",
            SkipReason.Unreadable => $"{name} bleibt stehen, weil sich nicht alles darin anzeigen lässt",
            _ => $"{name} bleibt ganz stehen, weil Windows etwas darin nicht freigibt",
        };
    }

    /// <summary>Adds the readable form to an international name. The ASCII form stays, because letters can look alike.</summary>
    public static string Site(string name)
    {
        if (name.Length == 0)
        {
            return "Ohne Website";
        }

        try
        {
            var readable = new IdnMapping().GetUnicode(name);
            return readable == name ? name : $"{readable} ({name})";
        }
        catch (ArgumentException)
        {
            return name;
        }
    }

    private static string Number(long bytes, int shift, string format, string unit) =>
        $"{((double)bytes / (1L << shift)).ToString(format, German)} {unit}";
}
