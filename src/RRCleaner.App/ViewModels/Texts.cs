using System.Globalization;
using System.Reflection;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Backups;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Drivers;

namespace RRCleaner.App.ViewModels;

/// <summary>Formats numbers and names for display.</summary>
internal static class Texts
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private static readonly string SupportedBrowsers =
        $"{string.Join(", ", Enum.GetValues<Browser>().SkipLast(1).Select(Name))} und {Name(Enum.GetValues<Browser>()[^1])}";

    public static string NoBrowsers { get; } =
        $"In deinem Benutzerkonto wurde kein passender Browser gefunden. RRCleaner kennt {SupportedBrowsers}.";

    public static string Scope { get; } =
        "RRCleaner prüft nur deinen Ordner für temporäre Dateien, deinen Papierkorb, Absturzberichte, den Temp-Ordner und "
        + $"alte Update-Dateien von Windows sowie Caches und Cookies von {SupportedBrowsers}. In deinen Dokumenten, Bildern oder Downloads sucht es nicht. "
        + "„Treiber prüfen“ liest nur die Geräteliste und das Ereignisprotokoll von Windows.";

    public static string ProgramVersion { get; } = Version(
        typeof(Texts).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion,
        DateOnly.FromDateTime(DateTime.Now));

    public static string Name(Browser browser) => browser == Browser.OperaGx ? "Opera GX" : browser.ToString();

    /// <summary>The version of the program and its age, which is the only hint at an outdated version.</summary>
    /// <param name="version">Such as "1.0+2026-12-23". The date is missing if the program was not built for a release.</param>
    public static string Version(string version, DateOnly today)
    {
        var parts = version.Split('+');
        var text = $"Version {parts[0]}";
        return parts.Length == 2
            && DateOnly.TryParseExact(parts[1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            // The date is in UTC, so it can be ahead by a day.
            && date <= today.AddDays(1)
                ? $"{text}, {Age(date, today)}"
                : text;
    }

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

    public static string Date(DateOnly date) => date.ToString("d. MMMM yyyy", German);

    /// <summary>In local time.</summary>
    /// <param name="time">In UTC.</param>
    public static string Time(DateTime time) => time.ToLocalTime().ToString("d. MMMM yyyy 'um' HH:mm 'Uhr'", German);

    /// <summary>Says why something with a backup did not work, and what helps.</summary>
    public static string Describe(BackupProblem problem) => problem switch
    {
        BackupProblem.Cancelled => "Du hast abgebrochen. Es hat sich nichts geändert.",
        BackupProblem.BrowserRunning =>
            "Der Browser läuft noch. Schließe ihn ganz, auch im Hintergrund, und versuche es noch einmal.",
        BackupProblem.Missing =>
            "Es gibt keinen Datenordner des Browsers. Installiere ihn, starte ihn einmal und schließe ihn wieder.",
        BackupProblem.Redirected =>
            "In den Browserdaten liegt eine Umleitung in einen anderen Ordner. Der folgt RRCleaner aus Sicherheitsgründen nicht.",
        BackupProblem.UnsupportedPlace => "Die Browserdaten liegen an einem Ort, an dem RRCleaner nichts ändert.",
        BackupProblem.NeededForRestart =>
            "Windows hat für den nächsten Neustart etwas vorgemerkt. Starte den PC neu und versuche es noch einmal.",
        BackupProblem.InUse =>
            "Ein anderes Programm benutzt gerade Browserdaten. Warte kurz und versuche es noch einmal.",
        BackupProblem.OtherBackup => "Die Sicherungsdatei hat sich inzwischen verändert. Öffne sie noch einmal.",
        BackupProblem.Changed =>
            "Die Browserdaten haben sich währenddessen verändert. Lass den Browser geschlossen und versuche es noch einmal.",
        BackupProblem.CannotEncrypt =>
            "Windows kann die Sicherung gerade nicht verschlüsseln. Melde dich bei Windows ab und wieder an und versuche es noch einmal.",
        BackupProblem.DiskFull => "Der Speicherplatz reicht nicht.",
        BackupProblem.CannotWrite =>
            "In diesen Ordner lässt sich die Datei nicht schreiben. Wähle einen anderen. Auf USB-Sticks mit FAT32 passen nur Dateien bis 4 GB.",
        BackupProblem.CannotRead => "Die Datei lässt sich nicht öffnen.",
        BackupProblem.UnknownFormat => "Das ist keine Sicherung, oder sie stammt aus einer neueren Version von RRCleaner.",
        BackupProblem.OtherUser =>
            "Windows kann die Sicherung nicht entschlüsseln. Sie stammt von einem anderen PC, einem anderen Windows-Konto oder aus der Zeit vor einer Neuinstallation, dein Windows-Kennwort wurde von außen zurückgesetzt, oder die Datei ist beschädigt.",
        BackupProblem.Damaged => "Die Sicherung ist beschädigt oder unvollständig. Der Browser ist unverändert.",
        BackupProblem.OlderBrowser =>
            "Die Sicherung stammt aus einer neueren Version des Browsers. Aktualisiere ihn, starte ihn einmal und schließe ihn wieder.",
        BackupProblem.PreviousExists =>
            "Vom letzten Mal liegt noch ein vorheriger Stand da. Hole ihn zurück oder lösche ihn, bevor du wieder etwas wiederherstellst.",
        BackupProblem.Excluded => "Der Ordner steht in deinen Ausnahmen.",
        BackupProblem.Interrupted =>
            "Es wurde mittendrin unterbrochen, vielleicht weil der Browser gestartet ist. Es ist nichts verloren: Schließe den Browser und hole unten den vorherigen Stand zurück.",
        BackupProblem.Incomplete =>
            "Ein Teil ist schreibgeschützt, wird benutzt oder ist eine Umleitung. Er liegt im Ordner neben den Browserdaten mit „.rrcleaner“ im Namen.",
        _ => "Windows gibt etwas davon nicht frei.",
    };

    /// <summary>Says what is wrong with a device.</summary>
    /// <param name="code">From the device manager.</param>
    public static string DescribeProblem(int code) => code switch
    {
        1 or 18 or 28 or 56 => "Der Treiber fehlt oder ist nicht fertig eingerichtet",
        3 or 19 or 31 or 32 or 37 or 39 or 40 or 41 => "Der Treiber lässt sich nicht laden",
        48 or 52 => "Windows blockiert den Treiber",
        9 => "Das Gerät meldet keine gültige Kennung, deshalb kann Windows es nicht zuordnen",
        10 or 42 or 43 or 44 or 54 => "Das Gerät startet nicht oder hat einen Fehler gemeldet",
        12 or 16 or 29 or 33 or 34 or 35 or 36 => "Dem Gerät fehlt etwas, das BIOS oder Windows ihm zuteilen müsste",
        14 or 21 or 38 => "Das Gerät wartet auf einen Neustart",
        22 => "Das Gerät ist abgeschaltet",
        47 => "Das Gerät ist zum Entfernen vorbereitet",
        _ => "Windows meldet ein Problem",
    } + $" (Code {code}).";

    /// <summary>Says what helps against the problem of a device.</summary>
    /// <param name="code">From the device manager.</param>
    public static string Advise(int code) => code switch
    {
        14 or 21 or 38 => "Starte den PC neu.",
        22 => "Das hast meistens du oder ein Programm so eingestellt. Im Geräte-Manager lässt es sich wieder einschalten.",
        47 => "Ziehe es ab und stecke es neu an, wenn du es weiter benutzen willst.",
        10 or 42 or 43 or 44 or 54 =>
            "Starte den PC neu. Kommt die Meldung wieder, installiere den Treiber vom Hersteller neu. Hilft auch das nicht, kann das Gerät defekt sein.",
        12 or 16 or 29 or 33 or 34 or 35 or 36 =>
            "Starte den PC neu. Kommt die Meldung wieder, ist das Gerät vielleicht im BIOS abgeschaltet oder braucht eine andere Einstellung.",
        _ => "Den passenden Treiber gibt es beim Hersteller des PCs, des Mainboards oder des Geräts.",
    };

    /// <summary>Says how many items stay and why.</summary>
    /// <param name="id">The ID of the analyzer.</param>
    public static string Describe(string id, SkipReason reason, int count)
    {
        var items = Count(count, "Eintrag", "Einträge");
        var belong = count == 1 ? "gehört" : "gehören";
        return reason switch
        {
            SkipReason.TooRecent => $"{items}, noch keine {(id == SystemTargets.Updates ? "sieben Tage" : "24 Stunden")} alt",
            SkipReason.Redirected => $"{items} mit Verweis auf einen anderen Ordner, dem RRCleaner nicht folgt",
            SkipReason.Protected => $"{items}, grundsätzlich geschützt",
            SkipReason.UnsupportedDrive => $"{items} auf einem Laufwerk, auf dem RRCleaner nichts löscht",
            SkipReason.ReadOnly => $"{items}, schreibgeschützt",
            SkipReason.Excluded => $"{items}, durch deine Ausnahmen geschützt",
            SkipReason.Changed => $"{items}, seit der Vorschau verändert",
            SkipReason.Missing => $"{items}, schon nicht mehr da",
            SkipReason.InUse => $"{items}, von einem anderen Programm geöffnet",
            SkipReason.PartOfUsedFolder => $"{items}, {belong} zu einem Ordner, in dem etwas benutzt wird oder nicht prüfbar ist",
            SkipReason.BrowserRunning => $"{items}, weil der Browser läuft",
            SkipReason.PartOfDatabase => $"{items}, {belong} zu einer Datenbank, von der ein anderer Teil bleibt",
            SkipReason.NotEmpty => $"{Count(count, "Ordner", "Ordner")}, noch nicht leer",
            SkipReason.Refused => $"{items}, von Windows nicht freigegeben",
            SkipReason.UnknownFormat => $"{items} in einem unbekannten Format",
            SkipReason.NeededForRestart => $"{items}, von Windows für den nächsten Neustart vorgemerkt",
            SkipReason.UnknownRestart => $"{items}, weil unklar ist, was Windows für den nächsten Neustart braucht",
            SkipReason.UpdatePending => "bleiben stehen, weil Windows ein Update noch nicht fertig installiert hat",
            SkipReason.UpdateNeedsRestart => "bleiben stehen, weil Windows für ein Update noch einen Neustart braucht",
            SkipReason.UpdatesDisabled =>
                "bleiben stehen, weil Windows Update abgeschaltet ist und nicht sagen kann, was es noch braucht",
            SkipReason.UnknownUpdates => "bleiben stehen, weil unklar ist, was Windows Update noch braucht",
            SkipReason.PartOfUpdate => $"{items}, {belong} zu einem Update, von dem ein anderer Teil bleibt",
            SkipReason.Unknown => $"{items}, Ergebnis unbekannt",
            _ => $"{items}, nicht lesbar",
        };
    }

    /// <summary>Says why the cookies of a profile stay.</summary>
    public static string DescribeCookies(SkipReason reason) => reason switch
    {
        SkipReason.BrowserRunning => "Alle bleiben, weil der Browser läuft. Schließe ihn ganz und versuche es noch einmal.",
        SkipReason.InUse => "Alle bleiben, weil ein anderes Programm sie benutzt.",
        SkipReason.Changed => "Alle bleiben, weil sie sich seit der Vorschau verändert haben. Prüfe noch einmal neu.",
        SkipReason.Missing => "Die Cookies sind schon nicht mehr da.",
        SkipReason.UnknownFormat => "Alle bleiben, weil RRCleaner die Cookie-Datei dieser Browserversion nicht kennt.",
        SkipReason.Redirected => "Alle bleiben, weil sie hinter einer Umleitung liegen, der RRCleaner nicht folgt.",
        SkipReason.ReadOnly => "Alle bleiben, weil die Cookie-Datei schreibgeschützt ist.",
        SkipReason.Protected => "Alle bleiben, weil sie an einem geschützten Ort liegen.",
        SkipReason.UnsupportedDrive => "Alle bleiben, weil RRCleaner auf diesem Laufwerk nichts löscht.",
        SkipReason.NeededForRestart => "Alle bleiben, weil Windows die Cookie-Datei für den nächsten Neustart vorgemerkt hat.",
        SkipReason.UnknownRestart => "Alle bleiben, weil unklar ist, was Windows für den nächsten Neustart braucht.",
        SkipReason.Refused => "Alle bleiben, weil Windows sie nicht freigibt.",
        _ => "Alle bleiben, weil die Cookie-Datei beschädigt ist oder sich nicht bearbeiten lässt.",
    };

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
            SkipReason.UnsupportedDrive => $"{name} bleibt stehen, weil RRCleaner auf diesem Laufwerk nichts löscht",
            SkipReason.NeededForRestart =>
                $"{name} bleibt ganz stehen, weil Windows etwas darin für den nächsten Neustart vorgemerkt hat",
            SkipReason.UnknownRestart =>
                $"{name} bleibt stehen, weil unklar ist, was Windows für den nächsten Neustart braucht",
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

    private static string Age(DateOnly date, DateOnly today)
    {
        var months = ((today.Year - date.Year) * 12) + today.Month - date.Month - (today.Day < date.Day ? 1 : 0);
        return months switch
        {
            >= 24 => $"{Count(months / 12, "Jahr", "Jahre")} alt",
            > 0 => $"{Count(months, "Monat", "Monate")} alt",
            _ when date >= today => "von heute",
            _ => $"{Count(today.DayNumber - date.DayNumber, "Tag", "Tage")} alt",
        };
    }

    private static string Number(long bytes, int shift, string format, string unit) =>
        $"{((double)bytes / (1L << shift)).ToString(format, German)} {unit}";
}
