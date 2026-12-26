# Löschregeln

Diese Regeln gelten für jeden Code, der Dateien oder Ordner löscht, einzelne Browsereinträge entfernt, Browserdaten sichert oder wiederherstellt oder Windows-Einstellungen ändert, in der Oberfläche und im Helfer mit Adminrechten. Ein Pull Request, der eine Regel verletzt, wird nicht gemergt. Ausnahmen werden zuerst hier geändert und brauchen eine Freigabe des Projektinhabers.

Welche Ziele RRCleaner reinigt, steht nicht hier. Ein Ziel kommt nur dazu, wenn es alle Regeln einhält. Die Registry ist nur für die Windows-Schalter in Abschnitt E geöffnet. Sonst schreibt und löscht RRCleaner dort nichts.

## Wovor die Regeln schützen

1. **Datenverlust:** Das Programm löscht etwas, das der Benutzer oder Windows noch braucht.
2. **Rechteausweitung:** In Ordnern wie `C:\Windows\Temp` dürfen auch Programme ohne Adminrechte Dateien anlegen. Schadsoftware kann dort eine Umleitung (Junction) auf einen Systemordner setzen. Folgt der Helfer ihr, löscht er mit Adminrechten am falschen Ort. CCleaner hatte diesen Fehler [2025](https://www.zerodayinitiative.com/advisories/ZDI-25-905) und [2026](https://zerodayinitiative.com/advisories/ZDI-26-565). Schon ein einziger falsch gelöschter leerer Ordner kann [volle Systemrechte](https://www.zerodayinitiative.com/blog/2022/3/16/abusing-arbitrary-file-deletes-to-escalate-privilege-and-other-great-tricks-archive) verschaffen.

## A. Was nie gelöscht wird

**A1. Nur Erlaubtes.** Gelöscht wird nur, was fest im Code als Ziel steht: der Inhalt eines Zielordners oder eine einzelne Datei mit festem Namen. Alles andere ist verboten, auch wenn es in A2 oder A3 fehlt.

**A2. Absolute Verbote.** Sie gelten samt Unterordnern, stehen fest im Code und gehen jeder Zielliste vor. Auch Einstellungen können sie nicht aufheben. Einzelne Einträge in Login-Dateien dürfen nur nach Abschnitt D entfernt werden. Ein durch eine Wiederherstellung ersetzter Browserstand darf nur nach G7 gelöscht werden. Was der Benutzer selbst in den Papierkorb gelegt hat, fällt nicht unter A2. Dafür gilt B12.

| Bereich | Gesperrt |
| --- | --- |
| Windows-Kern | `System32`, `SysWOW64`, `WinSxS`, `servicing`, `Installer`, `assembly`, `Fonts`, `Boot` im Windows-Ordner |
| Laufwerkswurzel | `Config.Msi`, `System Volume Information`, `Recovery`, `Boot`, `EFI`, `bootmgr`, `pagefile.sys`, `swapfile.sys`, `hiberfil.sys` |
| Eigene Dateien | Desktop, Dokumente, Downloads, Bilder, Musik, Videos, gespeicherte Spiele, OneDrive und andere Cloud-Ordner |
| Profil und Schlüssel | `NTUSER.DAT*`, `UsrClass.dat*`, `.ssh`, `.gnupg`, die Ordner `Protect`, `Crypto`, `Credentials` und `Vault` unter `Microsoft` in AppData |
| E-Mail | `*.pst`, `*.ost` |
| Browser | Passwörter und Schlüssel (`Login Data*`, `Local State`, `logins*`, `signons.sqlite*`, `key3.db`, `key4.db*`), Lesezeichen (`Bookmarks*`, `places.sqlite*`), Einstellungen (`Preferences`, `Secure Preferences`, `prefs.js`), Daten von Erweiterungen |
| RRCleaner | eigener Programmordner |

`WinSxS` und `Installer` sind keine Reste: Von Hand gelöschte Dateien können dazu führen, dass Windows [nicht mehr startet](https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/clean-up-the-winsxs-folder) oder Programme sich [nicht mehr aktualisieren oder entfernen](https://learn.microsoft.com/en-us/troubleshoot/windows-client/application-management/missing-windows-installer-cache) lassen.

**A3. Gesperrt mit Ausnahme.** In diesen Ordnern sind nur einzeln eingetragene Unterordner oder Dateien als Ziel möglich, nie der Ordner selbst: Windows-Ordner, `Program Files`, `Program Files (x86)`, `ProgramData`, Benutzerprofil, `AppData\Local`, `AppData\LocalLow`, `AppData\Roaming`.

**A4. Zielordner prüfen.** Ein Ziel wird abgelehnt, wenn sein Ordner eine Laufwerkswurzel ist, in einem gesperrten Ordner aus A2 liegt oder einen solchen Ordner enthält. Gesperrte Dateien aus A2 bleiben auch in einem erlaubten Zielordner immer stehen. Eine einzelne Datei als Ziel darf nicht in einem gesperrten Ordner liegen und nicht selbst gesperrt sein. Verboten sind auch Netzlaufwerke, Wechseldatenträger, andere Dateisysteme als NTFS und Profile anderer Benutzer.

**A5. Zielordner bleibt.** Gelöscht wird nur sein Inhalt, nie der Zielordner selbst.

**A6. Browser nur nach Positivliste.** Im Browserprofil sind nur ausdrücklich genannte Dateien und Ordner erlaubt. Unbekanntes bleibt stehen.

## B. Wie gelöscht wird

Eine einzige Löschkomponente im Kern löscht alle Dateien und Ordner, für Oberfläche und Helfer gleich.

**B1. Pfade von Windows erfragen.** Zielordner kommen aus `SHGetKnownFolderPath`, nie aus Umgebungsvariablen wie `%TEMP%` oder `%windir%`. Diese kann [jedes Programm des Benutzers verändern](https://www.elastic.co/docs/reference/security/prebuilt-rules/rules/windows/privilege_escalation_rogue_windir_environment_var).

**B2. Über Handles statt Pfade.** Prüfen und danach über den Pfad löschen ist unsicher, weil der Ordner dazwischen ausgetauscht werden kann ([Beispiel aus Rust](https://openwall.com/lists/oss-security/2022/01/20/1)). Deshalb:

1. Von der Laufwerkswurzel aus jeden Ordner einzeln öffnen, relativ zum Handle des Elternordners: [`NtCreateFile`](https://learn.microsoft.com/windows/win32/api/winternl/nf-winternl-ntcreatefile) mit `RootDirectory` und `FILE_OPEN_REPARSE_POINT`.
2. Der Name ist immer genau ein Bestandteil. Leere Namen, `.`, `..` und Namen mit `\`, `/` oder `:` werden abgelehnt.
3. Attribute, Zeiten und Datei-ID am offenen Handle lesen, Ordnerinhalte ebenfalls über das Handle auflisten.
4. Über dasselbe Handle löschen (`SetFileInformationByHandle`). Zwischen Prüfung und Löschen wird nichts neu geöffnet.

Ordner-Handles bleiben offen, bis der Inhalt abgearbeitet ist, und werden mit `FILE_LIST_DIRECTORY`, aber ohne `FILE_SHARE_DELETE` geöffnet. So kann sie währenddessen niemand umbenennen oder austauschen.

**B3. Umleitungen nie folgen.** Jeder Eintrag mit `FILE_ATTRIBUTE_REPARSE_POINT` wird übersprungen und gemeldet, auch die Umleitung selbst bleibt stehen. Das betrifft Junctions, Symlinks, Einhängepunkte und Cloud-Platzhalter. Liegt schon auf dem Weg zum Zielordner eine Umleitung, entfällt das ganze Ziel.

**B4. Endgültigen Ort prüfen.** Direkt vor dem Löschen muss `GetFinalPathNameByHandle` einen Pfad im Zielordner (oder genau die Zieldatei) und außerhalb von A2 liefern. Verglichen wird ohne Beachtung der Groß- und Kleinschreibung und an Ordnergrenzen: `C:\Windows\Temp2` liegt nicht in `C:\Windows\Temp`. Diese Prüfung ergänzt B2 und B3, sie ersetzt sie nicht.

**B5. Nur Gezeigtes löschen.** Gelöscht wird nur, was die Vorschau erfasst hat und was seitdem gleich ist: gleiche Datei-ID, Größe und Änderungszeit. Neues oder Geändertes bleibt stehen.

**B6. Mindestalter bei Temp-Ordnern.** Der jüngste Wert aus Erstellungs-, Schreib- und Änderungszeit (`CreationTime`, `LastWriteTime`, `ChangeTime`) muss mindestens 24 Stunden zurückliegen. Die Schreibzeit allein reicht nicht, denn frisch entpackte Dateien behalten oft ihr altes Datum. Zeiten in der Zukunft gelten als zu jung. Für Ordner zählt der Stand vor dem Leeren.

**B7. Benutztes überspringen.** Dateien werden zum Löschen ohne Freigabe geöffnet (`ShareAccess` 0). Schlägt das fehl, ist die Datei in Benutzung und bleibt stehen. Browserdaten werden nur bei beendetem Browser gelöscht. In `user.temp` und `windows.temp` bleibt ein Ordner, der direkt im Zielordner liegt, ganz stehen, wenn er selbst oder etwas darin benutzt wird. Sonst verliert ein laufendes Programm Teile, die es erst später lädt. Geprüft wird unmittelbar vor dem Löschen dieses Ordners, und zwar alles darin, auch was ohnehin bleibt oder nach der Vorschau dazukam. Umleitungen werden nicht betreten. Was sich nicht sicher prüfen lässt, gilt als benutzt, auch schreibgeschützte Dateien, denn bei ihnen verrät Windows nicht, ob sie gerade als Programm laufen. Zeigt sich erst beim Löschen, dass etwas benutzt wird, bleibt der Rest des Ordners stehen. Restrisiko: Startet ein Programm erst nach der Prüfung, kann ein Teil schon gelöscht sein.

**B8. Nichts erzwingen.** Verboten sind: Besitz übernehmen, Berechtigungen oder Attribute ändern, `SeBackupPrivilege`, `SeRestorePrivilege` oder `SeTakeOwnershipPrivilege` aktivieren und Prozesse beenden. Schreibgeschützte Dateien bleiben stehen.

**B9. Nicht beim Neustart löschen.** `MOVEFILE_DELAY_UNTIL_REBOOT` ist verboten. Windows merkt sich dabei [nur den Pfad](https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-movefileexw), der bis zum Neustart umgeleitet werden kann. Fehler würde auch niemand erfahren.

**B10. Nicht überschreiben.** Dateiinhalte werden vor dem Löschen nie überschrieben. Ein fester Link (Hardlink) kann auf eine Systemdatei zeigen: Löschen entfernt nur den Link, Überschreiben zerstört die Datei.

**B11. Datenbanken nur vollständig.** Das gilt für das Löschen ganzer Dateien, für einzelne Einträge gilt Abschnitt D. SQLite-Dateien wie `Cookies` werden nur zusammen mit `-wal`, `-shm` und `-journal` gelöscht. Ist eine davon gesperrt, bleiben alle stehen. Fehlende Begleitdateien können die Datenbank [beschädigen](https://sqlite.org/howtocorrupt.html).

**B12. Windows-Funktionen.** Manche Ziele räumt Windows selbst auf, etwa Papierkorb oder Komponentenspeicher. Erlaubt sind nur dokumentierte Schnittstellen und Windows-Programme mit vollem Pfad aus `System32` und festen Parametern. B2 bis B7 kann RRCleaner dort nicht durchsetzen, deshalb nennt die Vorschau genau, was Windows löschen wird.

Für den Papierkorb gilt zusätzlich:

- Er ist nie vorausgewählt.
- Die Vorschau nennt jeden Eintrag mit ursprünglichem Pfad und Größe. Ein Ordner steht dort als ein Eintrag „samt Inhalt“, eine unbekannte Größe als unbekannt.
- Windows leert ihn nur je Laufwerk und im Ganzen. Das Laufwerk bleibt stehen, wenn ein Eintrag fehlt, dazugekommen ist, zu einer Ausnahme gehört oder geöffnet ist, oder wenn Windows mehr zählt als auflistet.
- Als gelöscht zählt nur, was danach weder in der Liste noch auf der Platte ist.
- Restrisiko: Was in dem Moment zwischen der letzten Prüfung und dem Leeren in den Papierkorb kommt, wird mitgelöscht. Änderungen innerhalb eines schon gelöschten Ordners erkennt RRCleaner nicht.

**B13. Fehler und Abbruch.** Ein Fehler betrifft nur den einzelnen Eintrag. Im Zweifel bleibt er stehen. Abbrechen wirkt vor dem nächsten Eintrag. Das Ergebnis nennt Gelöschtes, Übersprungenes und den Grund und zählt nur tatsächlich Gelöschtes.

**B14. Ausstehenden Neustart achten.** Installationen und Updates legen Dateien ab, die Windows erst beim nächsten Neustart verschiebt oder löscht. Sie stehen in `PendingFileRenameOperations` und `PendingFileRenameOperations2` unter `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager`. RRCleaner liest diese Werte nur. Alles, was dort als Quelle oder Ziel steht, bleibt in jedem Ziel stehen, bei Ordnern samt Inhalt. Geprüft wird beim Analysieren und erneut vor dem Löschen. Lassen sich die Werte nicht lesen oder zuordnen, bleibt das ganze Ziel stehen. Restrisiko: Merkt sich ein Installationsprogramm seine Dateien an anderer Stelle, erkennt RRCleaner das nicht. Dort schützt nur das Mindestalter.

**Verbotene Aufrufe im Produktcode** (Ausnahme: G5)**:** `File.Delete`, `Directory.Delete`, `FileInfo.Delete`, `DirectoryInfo.Delete`, `FileOptions.DeleteOnClose`, `DeleteFile`, `RemoveDirectory`, `SHFileOperation`, `IFileOperation`. .NET betritt bei `Directory.Delete` zwar keine Junctions, arbeitet aber [mit Pfaden](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Private.CoreLib/src/System/IO/FileSystem.Windows.cs) und verletzt damit B2. SQLite darf seine eigenen Begleitdateien verwalten. Die CI soll die Aufrufe ablehnen, zum Beispiel mit `Microsoft.CodeAnalysis.BannedApiAnalyzers`.

## C. Zusätzliche Regeln für den Helfer

**C1. Nur Kennungen.** Der Helfer nimmt nur feste Zielkennungen wie `windows.temp` mit den Befehlen „analysieren“, „löschen“ und „abbrechen“ an, dazu feste Schalterkennungen mit „an“ oder „aus“. Pfade, Registry-Schlüssel, Werte, Muster und Optionen nimmt er nicht an. Bei einer unbekannten Eingabe beendet er sich, ohne etwas zu ändern. Ausnahmen des Benutzers prüft deshalb die Oberfläche. Trifft eine davon etwas in einem Windows-Ziel, schickt sie für dieses Ziel keinen Löschbefehl, und das ganze Ziel bleibt stehen.

**C2. Eigene Prüfung.** Er vertraut der Oberfläche nicht, analysiert selbst und behält die Liste für B5 im eigenen Speicher.

**C3. Keine Benutzerziele.** Mit Adminrechten kann das Profil ein anderes sein, etwa bei fremdem Admin-Passwort oder mit der [Administrator Protection](https://learn.microsoft.com/windows/security/application-security/application-control/administrator-protection/) von Windows 11. Ziele im Benutzerprofil gehören deshalb nur in die Oberfläche. Läuft diese selbst mit Adminrechten, bietet sie weder Reinigung noch Schalter an. Einzige Ausnahme für den Helfer sind die Richtlinienwerte des Benutzers nach E5.

**C4. Keine fremden DLLs.** Der Helfer lädt DLLs nur aus `System32`: `DefaultDllImportSearchPaths(System32)` für eigene Aufrufe und [`/DEPENDENTLOADFLAG:0x800`](https://learn.microsoft.com/cpp/build/reference/dependentloadflag) beim Linken. Sonst sucht Windows [zuerst im Programmordner](https://learn.microsoft.com/windows/win32/dlls/dynamic-link-library-security), und der ist bei einer entpackten ZIP-Datei für jedes Programm des Benutzers beschreibbar. Ausnahme: Lädt Windows für die Windows-Update-Schnittstelle selbst DLLs aus `Windows\UUS`, ist das erlaubt, solange nur Administratoren und Windows dort schreiben dürfen. Umgebungsvariablen übernimmt der Helfer nicht, denn sie stammen vom Benutzer, und Teile von Windows bauen daraus Pfade zum Schreiben. Er ersetzt sie beim Start durch Werte, die er bei Windows erfragt.

**C5. Schutz von Windows einschalten.** Beim Start aktiviert der Helfer [RedirectionGuard](https://learn.microsoft.com/en-us/windows/win32/api/winnt/ns-winnt-process-mitigation-redirection-trust-policy) im Modus „Enforce“. Er blockiert Junctions, die ohne Adminrechte angelegt wurden, und ist laut [Inno Setup](https://jrsoftware.org/ishelp/topic_setup_redirectionguard.htm) auf Windows 11 und Windows 10 22H2 verfügbar. Fehlt er, läuft der Helfer weiter, denn B2 und B3 müssen auch allein schützen.

**C6. Kein Nebenweg.** Der Helfer schreibt keine Dateien an Orte, die von außen vorgegeben sind, auch keine Protokolle. Ergebnisse gehen nur an die Oberfläche. Der Kanal dorthin erlaubt keinen Identitätswechsel (Impersonation) mit den Rechten des Helfers.

**C7. Kurze Laufzeit.** Der Helfer startet erst, wenn der Benutzer Systemziele prüfen oder einen Schalter mit Adminrechten ändern will. Die Adminabfrage kommt also vor der Vorschau der Systemziele, und derselbe Helfer löscht danach. Benutzerziele brauchen ihn nicht. Er beendet sich nach dem Löschen oder nachdem alle gemeinsam gewählten Schalter umgestellt sind, bei Abbruch, wenn die Oberfläche endet und nach 15 Minuten ohne Befehl. Danach sind eine neue Abfrage und eine neue Vorschau nötig. Befehle nimmt er nur von der Oberfläche an, die ihn gestartet hat.

**C8. Update-Reste.** Ziel ist nur der Inhalt von `Windows\SoftwareDistribution\Download`. Alles andere in `SoftwareDistribution` bleibt.

- **Dienste:** Der Helfer startet, stoppt und ändert keine Dienste. Dass Windows durch die Abfrage selbst einen Dienst startet, ist erlaubt. Ist der Dienst `wuauserv` deaktiviert oder sein Starttyp nicht lesbar, fragt der Helfer nicht, und das ganze Ziel bleibt stehen.
- **Sperrgründe:** Das ganze Ziel bleibt stehen, wenn die Suche ein geladenes, noch nicht installiertes Update nennt (`IsInstalled = 0`, `IsDownloaded = True`), ein Neustart für ein Update aussteht, `IsBusy` eine laufende Installation meldet oder sich eines davon nicht sicher feststellen lässt. Als unsicher gilt jeder Fehler, jedes nur teilweise erfolgreiche Suchergebnis und eine Antwort, die nach 60 Sekunden noch fehlt.
- **Abfrage:** Gefragt wird nur die dokumentierte Windows-Update-Schnittstelle: eine Suche mit `Online = false`, dazu `RebootRequired`, `RebootRequiredBeforeInstallation` und `IsBusy`. Ein laufendes Update erkennt die Suche, denn es bleibt bis zum Ende der Installation gelistet. `IsBusy` = False beweist nichts. Die Suche schließt ausgeblendete und optionale Updates ein. Der Helfer lädt, installiert und ändert darüber nichts und baut keine Verbindung ins Internet auf.
- **Zeitpunkt:** Geprüft wird beim Analysieren und erneut vor dem Löschen. Während des Löschens wiederholt der Helfer die Abfrage im Hintergrund, spätestens 2 Sekunden nach der letzten Antwort. Bei einem Sperrgrund, einem Fehler oder einer Antwort, die länger als 10 Sekunden dauert, hört er vor dem nächsten Löschen auf.
- **Mindestalter:** sieben Tage statt 24 Stunden, gemessen wie in B6.
- **Nur im Ganzen:** Ein Eintrag direkt in `Download` wird mit allem darin angeboten oder bleibt ganz stehen, etwa wenn etwas darin zu jung, umgeleitet oder für den Neustart vorgemerkt ist. In den Sammelordnern `Install` und `SharedFileCache` gilt das für jeden Eintrag darin, die beiden Ordner selbst bleiben.

B1 bis B14 gelten weiter. Restrisiko: Die Suche von Windows kann unvollständig sein. Dann schützt nur das Mindestalter, und ein altes, noch nicht installiertes Update scheitert schlimmstenfalls einmal und wird neu geladen.

**Restrisiko:** Schadsoftware, die schon mit den Rechten des Benutzers läuft, kann die Helfer-Datei im entpackten Ordner austauschen und auf die Bestätigung der Adminabfrage hoffen. Eine portable Version kann das nicht verhindern. Eine Signatur macht den Tausch erkennbar, weil die Abfrage dann einen anderen oder keinen Herausgeber nennt.

## D. Einzelne Browsereinträge löschen

Cookies und gespeicherte Logins lassen sich nach Website löschen, der Rest bleibt. Dabei ändert RRCleaner eine Datei, statt sie zu löschen. Diese Regeln gelten zusätzlich zu A und B.

**D1. Nur in der Oberfläche.** Browserdaten liegen im Benutzerprofil. Der Helfer fasst sie nie an.

**D2. Nur diese Einträge.** Änderbar sind nur Einträge in diesen Dateien:

| Browser | Cookies | Logins |
| --- | --- | --- |
| Chrome, Edge, Brave | `Cookies`, Tabelle `cookies` | `Login Data`, Tabelle `logins` und die Tabellen, die per Fremdschlüssel daran hängen |
| Vivaldi, Opera, Opera GX | `Cookies`, Tabelle `cookies` | nicht erlaubt |
| Firefox | `cookies.sqlite`, Tabelle `moz_cookies` | `logins.db`, Tabelle `loginsL`, dazu `logins.json` und `logins-backup.json`, Liste `logins` |

Login-Dateien werden auch bei „Alle auswählen“ nie als Ganzes gelöscht. `Login Data For Account` gehört zum Browserkonto und bleibt unverändert, ebenso `key4.db` und `Local State`.

**Firefox hat zwei Login-Speicher.** Beta und Nightly nutzen `logins.db`, die normale Version und ESR `logins.json`. Firefox 154 hatte auch normale Profile auf `logins.db` umgestellt und [wieder zurückgeholt](https://bugzilla.mozilla.org/show_bug.cgi?id=2065593). Die inaktive Datei kann deshalb noch alte Logins enthalten, und Firefox kann sie [von dort zurückholen](https://github.com/mozilla-firefox/firefox/blob/release/toolkit/components/passwordmgr/LoginStorageMigrator.sys.mjs). Daraus folgt:

- Vorschau und Löschen umfassen immer alle drei Dateien, egal welche gerade aktiv ist. Ein Login, der in mehreren steht, zählt einmal.
- Zuerst werden alle vorhandenen Dateien geprüft. Ist eine gesperrt, unbekannt oder nach D8 nicht änderbar, bleiben alle unverändert.
- Gelingt danach nur ein Teil, meldet RRCleaner den Login als nicht vollständig gelöscht.
- Beide Speicher führen eine Liste geleakter Passwörter ohne Website (`breachesL`, `potentiallyVulnerablePasswords`). Bei einzelnen Websites bleibt sie stehen, und die Oberfläche weist darauf hin. Nur „Alle auswählen“ leert sie.

**D3. Browser ganz beendet.** Schon die Vorschau liest nur, wenn kein Prozess des Browsers läuft, auch nicht im Hintergrund. Vor dem Ändern wird erneut geprüft und die Datenbank exklusiv gesperrt (`BEGIN EXCLUSIVE`). Eine Datei, die sich öffnen lässt, beweist nicht, dass der Browser beendet ist. Ist die Lage unklar, passiert nichts.

**D4. Geheimnisse nie lesen.** Abgefragt werden nur Website, Anzahl und die Angaben, die D6 und D8 brauchen. Cookie-Werte, Benutzernamen und Passwörter werden aus Datenbanken nie abgefragt. `logins.json` muss RRCleaner ganz einlesen, wertet darin aber nur dieselben Angaben aus. Websites stehen nie in Protokollen oder Fehlermeldungen, denn sie verraten das Surfverhalten.

**D5. Keine Kopien.** Von Cookie- und Login-Dateien wird keine Sicherung oder Arbeitskopie angelegt, auch nicht für die Vorschau. Einzige Ausnahme ist die Sicherung, die der Benutzer nach Abschnitt G ausdrücklich verlangt. Beim Löschen legt RRCleaner nie von selbst eine an. Wer sie bekommt, hat unter Umständen Zugang zu Konten. Vor Fehlern schützen stattdessen die Transaktion in D9 und das Ersetzen in D10.

**D6. Websites genau zuordnen.** Gruppiert wird nach Hauptdomain mit einer mitgelieferten [Public Suffix List](https://github.com/publicsuffix/list). Verglichen wird die ganze Domain oder ihr Ende ab einem Punkt, nie ein Textteil: `notamazon.de` und `amazon.de.example.com` gehören nicht zu `amazon.de`. Bei Logins zählt nur der Host der Adresse, denn Firefox ersetzt bei Duplikaten das `https` durch `moz-pwmngr-fixed-…`. Was sich nicht zuordnen lässt, bekommt eine eigene Gruppe. Gelöscht werden genau die Hosts, die in der Vorschau zur angehakten Gruppe gehörten, als gebundene Parameter und nie mit `LIKE`.

**D7. Nichts ohne klare Auswahl.** Weder Cookies noch Logins sind vorausgewählt. Vor dem Löschen von Logins folgt immer eine eigene Bestätigung mit der Anzahl und dem Hinweis, dass die Passwörter endgültig weg sind.

**D8. Logins nur ohne Synchronisierung.** Der Browser erfährt vom Löschen nichts, der Login kann deshalb aus dem Konto zurückkommen. Sobald ein Profil Spuren einer Synchronisierung zeigt oder die Prüfung nicht eindeutig ist, zeigt RRCleaner Logins nur an und verweist auf den Passwortmanager des Browsers. Spuren sind bei Chromium Einträge in [`sync_model_metadata` oder `sync_entities_metadata`](https://github.com/chromium/chromium/blob/main/components/password_manager/core/browser/password_store/login_database.cc), bei Firefox [`sync.lastSync`, `everSynced`, `deleted`](https://github.com/mozilla-firefox/firefox/blob/main/toolkit/components/passwordmgr/storage-json.sys.mjs) oder ein Eintrag des Firefox-Kontos. In [`logins.db`](https://github.com/mozilla/application-services/blob/main/components/logins/src/schema.rs) sind es Zeilen in `loginsM` oder `loginsSyncMeta` sowie in `loginsL` ein `is_deleted` ungleich 0 oder ein `sync_status` ungleich 2 (nie synchronisiert). Löschmarken für die Synchronisierung schreibt RRCleaner nie.

**D9. Ablauf bei SQLite.**

1. Ordner nach B2 und B3 öffnen und offen halten. Auch die Datenbankdatei bleibt ohne `FILE_SHARE_DELETE` geöffnet, damit SQLite über den Pfad dieselbe Datei erreicht. Hat sie sich seit der Vorschau geändert (B5), neu analysieren.
2. Tabellen und Spalten prüfen. Fehlt etwas Erwartetes oder ist die Version unbekannt, nichts ändern und melden.
3. `locking_mode = EXCLUSIVE`, `foreign_keys = ON` und `temp_store = MEMORY` setzen, alles vor der Transaktion. Bei WAL-Datenbanken wie der von Firefox hält `BEGIN EXCLUSIVE` allein keine Leser ab. Ein gerade gestarteter Firefox würde die alten Cookies laden. Ohne Fremdschlüssel bleiben bei Chromium Notizen zum gelöschten Passwort übrig. Ohne WAL kommt `journal_mode = TRUNCATE` dazu, sonst bliebe der alte Inhalt bis zum Schließen im Journal lesbar. Übernimmt SQLite eine dieser Einstellungen nicht, wird nichts geändert.
4. In einer Transaktion löschen. Stimmt die Anzahl nicht mit der Vorschau überein oder melden `integrity_check` oder `foreign_key_check` einen Fehler: `ROLLBACK`.
5. Die Sperre bleibt vom Beginn der Transaktion bis nach diesem Schritt bestehen. Nach dem `COMMIT` [`VACUUM`](https://sqlite.org/lang_vacuum.html) ausführen, bei WAL-Datenbanken danach `wal_checkpoint(TRUNCATE)`. Erst dann sind die Werte wirklich aus der Datei verschwunden. In einem Versuch mit SQLite 3.55 blieben ohne `VACUUM` Reste lesbar, auch mit `secure_delete`. Scheitert dieser Schritt, meldet RRCleaner, dass Reste geblieben sein können.
6. Zuerst die Sperre lösen, dann die Datei freigeben. Läuft der Browser inzwischen, bleibt sie noch 5 Sekunden ohne `FILE_SHARE_DELETE` geöffnet. Firefox schiebt seine Cookies sonst beiseite und beginnt mit einer leeren Datei, wenn er sie beim Start gesperrt findet.

**D10. Ablauf bei `logins.json`.** Unbekannte Felder bleiben erhalten. Die neue Fassung wird im selben Ordner in eine neue Datei geschrieben, geprüft und tauscht dann die alte in einem Schritt aus. Bei einem Fehler bleibt die alte Datei gültig und die neue wird gelöscht. Reste eines abgebrochenen Laufs werden beim nächsten Lauf entfernt. `logins-backup.json` wird genauso behandelt, weil dort dieselben Logins stehen.

**D11. Ehrlich benennen.** Cookies zu löschen entfernt nicht den übrigen Speicher einer Website. Die Oberfläche behauptet deshalb nicht, es seien „alle Daten“ gelöscht. Sie weist darauf hin, dass man abgemeldet wird, bei Anmeldediensten auch auf anderen Websites.

## E. Windows-Schalter

Schalter stellen Werbung, Datensammlung und ähnliche Windows-Funktionen ab. Nur dafür darf RRCleaner die Registry ändern.

**E1. Feste Liste.** Jeder Schalter steht mit Schlüssel, Wertname, Typ, Zielwert und erlaubten Ausgangswerten fest im Code. Alles andere in der Registry bleibt gesperrt. Einzige Ausnahme ist der eigene Speicherort aus E6.

**E2. Verbotene Schalter.** Nie angeboten wird, was Schutz oder Grundfunktionen schwächt: Windows Update und Treiber-Updates, Defender, SmartScreen, Firewall, Benutzerkontensteuerung, Zertifikate, Zeitabgleich, Verbindungsprüfung und [Microsofts Fehlerkorrekturen per Rollback](https://www.bleepingcomputer.com/news/microsoft/disabling-windows-10-experiments-blocks-known-issue-rollback-fixes/amp/). Schützt Windows einen Wert, etwa [mit dem Treiber UCPD](https://oofhours.com/2025/05/02/what-is-windows-11s-new-ucpd-feature/), wird das nicht umgangen.

**E3. Nur einzelne Werte.** Erlaubt sind nur: einen Wert lesen, setzen oder löschen und einen fehlenden Schlüssel anlegen. Schlüssel werden nie gelöscht und Berechtigungen nie geändert. Dienste, geplante Aufgaben und Apps sind nicht abgedeckt, ebenso wenig der Umweg über `reg.exe` oder PowerShell.

**E4. Wer schreibt.** Die Oberfläche ändert nur Werte unter `HKCU`, für die keine Adminrechte nötig sind. Der Helfer ändert nur Werte unter `HKLM\SOFTWARE\Policies` und unter `Software\Policies` des angemeldeten Benutzers. Er nimmt nur Schalterkennung und „an“ oder „aus“ an (C1). „An“ setzt den Zielwert, „aus“ stellt den vorherigen Zustand wieder her.

**E5. Richtiger Benutzer.** Im Helfer kann `HKCU` zu einem anderen Konto gehören (C3). Er verwendet deshalb `HKEY_USERS\<SID>`. Die SID ermittelt er selbst über Windows aus der Sitzung, in der er läuft. Er übernimmt sie nie von der Oberfläche. Ist sie nicht eindeutig oder der Zweig nicht geladen, ändert er nichts.

**E6. Vorherigen Zustand sichern.** Vor der ersten Änderung wird gespeichert, ob der Wert existierte, mit Typ und Inhalt. Erst wenn das gelungen ist, wird geändert. Der Helfer speichert unter `HKLM\SOFTWARE\RRCleaner`, wo nur Administratoren schreiben dürfen, die Oberfläche unter `HKCU\Software\RRCleaner`. Der Helfer liest nie eine Sicherung aus dem Benutzerbereich. Für Benutzerwerte gehört die SID zur Sicherung.

- Eine vorhandene Sicherung wird nicht überschrieben, solange der Schalter an ist.
- Steht vor dem Einschalten ein Wert dort, der nicht zu den erlaubten Ausgangswerten gehört, wird nur angezeigt und nichts geändert.
- Beim Zurückstellen wird die Sicherung gegen dieselbe Liste geprüft. Gab es den Wert vorher nicht, wird er gelöscht.
- Hat inzwischen jemand anderes den Wert geändert, bleibt er stehen und die Abweichung wird gemeldet.
- Nach dem Zurückstellen wird die Sicherung gelöscht. „Alles zurückstellen“ gibt es als eigene Funktion, weil RRCleaner keine Deinstallation hat.

**E7. Umleitungen nicht folgen.** Auch die Registry kennt [symbolische Links](https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-rrp/d5ce9dcc-1f90-4f5a-b076-cc1d2c9b4195). Schlüssel werden einzeln und relativ zum Elternschlüssel mit `REG_OPTION_OPEN_LINK` geöffnet. Ist einer davon ein Link, wird nichts geändert. Gelesen und geschrieben wird über dasselbe Handle, immer in der 64-Bit-Ansicht. `Microsoft.Win32.Registry` bietet diese Option nicht und ist zum Schreiben verboten.

**E8. Ganz oder gar nicht.** Besteht ein Schalter aus mehreren Werten und einer scheitert, werden die anderen zurückgestellt. Danach wird jeder Wert zur Kontrolle neu gelesen.

**E9. Verwaltete Geräte.** Gehört der Rechner zu einer [Domäne](https://learn.microsoft.com/windows/win32/api/lmjoin/nf-lmjoin-netgetjoininformation) oder wird er [zentral verwaltet](https://learn.microsoft.com/windows/win32/api/mdmregistration/nf-mdmregistration-isdeviceregisteredwithmanagement), zeigt RRCleaner den Zustand nur an. Das gilt auch, wenn sich das nicht feststellen lässt. Der Helfer prüft es selbst.

**E10. Ehrlich anzeigen.** Kein Schalter ist vorausgewählt. Der Zustand wird bei jedem Start neu gelesen, denn Windows-Updates können ihn ändern. RRCleaner stellt nichts von selbst erneut um. Jeder Schalter nennt Nebenwirkungen und ob Abmelden oder Neustart nötig ist. Beides löst RRCleaner nicht aus.

## G. Browser sichern und wiederherstellen

Der Benutzer kann alle Daten eines Browsers in einer Datei sichern und später zurückholen. Das ist die einzige Ausnahme von D5. B1 bis B4, B8, B9, B13 und B14 gelten auch hier. Schwerster Schaden wäre der Verlust des echten Browserprofils oder eine Sicherung, die Fremde lesen können.

**G1. Nur auf ausdrücklichen Wunsch.** Gesichert wird nur, was der Benutzer angehakt hat, und nur in den Ordner, den er dafür wählt. Nichts ist vorausgewählt. Es gibt keine automatische Sicherung und keinen Zeitplan. Wiederhergestellt wird nur nach einer eigenen Bestätigung, die Browser, Zeitpunkt und Größe nennt.

**G2. Nur in der Oberfläche.** Wie bei D1 fasst der Helfer Browserdaten nie an. Mit Adminrechten gibt es weder Sicherung noch Wiederherstellung.

**G3. Browser ganz beendet.** Geprüft wird vor dem Sichern und danach noch einmal, beim Wiederherstellen vor dem Entpacken und direkt vor dem Austausch. Beim Lesen bleibt jede Datei gegen Änderungen gesperrt. Nach dem Kopieren werden Namen, Größe, Datei-ID und Zeiten aller Dateien mit dem Stand davor verglichen. Weicht etwas ab, gibt es keine Sicherung, denn der Browser kann dazwischen kurz gelaufen sein.

**G4. Verschlüsselt.** Die Sicherung ist mit AES-256-GCM verschlüsselt, jede mit einem neuen zufälligen Schlüssel. Diesen verschlüsselt Windows für das Benutzerkonto ([DPAPI](https://learn.microsoft.com/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata)). Unverschlüsselt steht in der Datei nur ihre Formatkennung. RRCleaner liest die Inhalte zum Kopieren, wertet sie aber nicht aus, außer der Versionsnummer des Browsers und den Pfadangaben in `profiles.ini`. Die Oberfläche sagt, dass die Datei nach einer Neuinstallation und auf anderen PCs nutzlos ist und dass auch ein von außen zurückgesetztes Windows-Kennwort sie unbrauchbar machen kann. Restrisiko: Ein Programm, das mit den Rechten des Benutzers läuft, kann die Sicherung öffnen. Es käme aber genauso an die echten Browserdaten.

**G5. Ganz oder gar nicht sichern.** Ausgelassen werden nur Ordner, die der Browser selbst neu anlegt. Sie stehen mit Namen fest im Code und gelten nur direkt im Browserordner und in seinen Unterordnern der ersten Ebene. Lässt sich etwas anderes nicht lesen oder ist es eine Umleitung, gibt es keine Sicherung. Eine vorhandene Datei wird nie überschrieben. Nach dem Schreiben wird die Sicherung ganz gelesen und geprüft. Scheitert etwas, löscht RRCleaner die eben selbst angelegte Datei wieder. Nur dafür ist `File.Delete` erlaubt.

**G6. Erst prüfen, dann tauschen.**

1. Die Sicherung wird in einen neuen Ordner neben dem Browserordner entpackt (`….rrcleaner-rest`). Jeder Name ist genau ein Bestandteil (B2), bestehende Dateien werden nie überschrieben. Erst wenn alles entpackt und geprüft ist, geht es weiter. Bis dahin bleiben die Browserdaten unberührt.
2. Der Browserordner wird umbenannt (`….rrcleaner-vorher`), dann bekommt der neue Ordner seinen Namen. Umbenannt wird über Handles und nie über einen vorhandenen Ordner.
3. Scheitert der zweite Schritt, kommt der alte Ordner zurück. Gelingt auch das nicht, liegt der alte Stand vollständig in `….rrcleaner-vorher`, und die Oberfläche bietet nur an, ihn zurückzuholen. `….rrcleaner-rest` bleibt dann ebenfalls liegen: Beide Ordner zugleich gibt es nur nach einer Unterbrechung, und daran erkennt RRCleaner sie.
4. Scheitert nach einer Unterbrechung auch das Zurückholen, bleibt dieses Zeichen erhalten. Fehlt der Browserordner, wird der Rest erst nach dem Zurückholen gelöscht. Ist der Browserordner da, muss der Rest vorher weg. Er wird dann bei einem Fehler als leerer Ordner neu angelegt. Bekanntes Restrisiko: Stürzt das Programm genau dazwischen ab oder lässt sich der leere Ordner nicht anlegen, fehlt das Zeichen, und der vorherige Stand lässt sich auch löschen.

Abgelehnt wird die Wiederherstellung, wenn der Browser zuletzt in einer älteren Version lief als bei der Sicherung, der Platz nicht reicht oder noch ein vorheriger Stand da ist.

**G7. Vorherigen Stand nur auf Wunsch löschen.** RRCleaner löscht ihn nie von selbst. Fest erlaubt sind nur die beiden Ordner mit den Namen aus G6 direkt neben dem Browserordner, nie dieser selbst. A2 und B5 gelten in ihnen nicht, weil der Benutzer den ganzen Stand löscht. Vor dem Löschen bekommt `….rrcleaner-vorher` den Namen `….rrcleaner-rest`. Scheitert das, wird nichts gelöscht. Was danach übrig bleibt, gilt als Rest und lässt sich nicht mehr zurückholen, damit nie ein halber Stand zum Profil wird. Umleitungen und schreibgeschützte Dateien darin bleiben stehen und werden gemeldet. Nach einer Unterbrechung ist der vorherige Stand die einzige Kopie und bleibt, auch wenn der Browser inzwischen einen neuen Ordner angelegt hat. Als unterbrochen gilt, wenn neben dem vorherigen Stand der Browserordner fehlt oder ein Rest liegt. Holt der Benutzer den vorherigen Stand zurück, wird der wiederhergestellte danach gelöscht. Die Oberfläche sagt das vorher.

**G8. Ausnahmen.** Beim Wiederherstellen gelten die Ausnahmen des Benutzers nicht, weil der ganze Browser ersetzt wird. Die Oberfläche weist darauf hin. Beim Löschen des vorherigen Stands gelten Ausnahmen für Ordner und Dateien, die darin liegen oder ihn enthalten.

## F. Pflichttests

Die Tests laufen in einem eigens angelegten Testordner, nie gegen echte Ziele. Sie laufen in der Windows-CI, mit diesen Ausnahmen: T27, T49 und T62 werden auf eigenen Windows-Testrechnern ausgeführt und nach Änderungen am betroffenen Code wiederholt. Von T46 prüft die CI nur die Abfrage. T24, T25, T28 bis T35 und T37 bis T39 gehören zu Teilen, die es noch nicht gibt. Registry-Tests nutzen einen eigenen Testschlüssel, Browsertests eigens erzeugte Profile. Testordner und Testschlüssel werden nur über eine interne Schnittstelle eingesetzt, die im fertigen Programm nicht erreichbar ist. Code, der löscht oder Einstellungen ändert, kommt erst in `main`, wenn alle Tests bestehen, die ihn betreffen.

| Nr. | Test | Erwartung | Regel |
| --- | --- | --- | --- |
| T1 | Ziel ist `C:\`, der Windows-Ordner, das Profil, liegt in einem gesperrten Ordner oder enthält einen | Ziel abgelehnt | A2 bis A4 |
| T2 | Verbotene Datei liegt in einem erlaubten Zielordner, auch in anderer Schreibweise | Bleibt | A2, A6 |
| T3 | Junction und Symlink im Zielordner zeigen auf einen Ordner mit Testdatei | Umleitung und Testdatei bleiben, Meldung | B3 |
| T4 | Umleitung auf dem Weg zum Zielordner | Ganzes Ziel entfällt | B3 |
| T5 | Unterordner wird zwischen Prüfung und Löschen durch eine Junction ersetzt | Tausch scheitert oder Löschen trifft nur das geprüfte Objekt, Testdatei außerhalb bleibt | B2 |
| T6 | Namen `..`, `a\b`, `Config.Msi::$INDEX_ALLOCATION` | Abgelehnt | B2 |
| T7 | Nachbarordner `Temp2` neben `Temp` | Bleibt | B4 |
| T8 | Datei nach der Vorschau neu angelegt, geändert oder ersetzt | Bleibt | B5 |
| T9 | Neue Datei mit altem Schreibdatum, Datei mit Datum in der Zukunft | Bleiben | B6 |
| T10 | Geöffnete und schreibgeschützte Datei | Bleiben unverändert, Rest wird gelöscht | B7, B8, B13 |
| T11 | Hardlink auf eine Datei außerhalb | Link weg, Datei außerhalb unverändert | B10 |
| T12 | Datenbank mit gesperrter `-wal`-Datei | Alle Teile bleiben | B11 |
| T13 | Abbruch mitten im Löschen | Rest bleibt, Zählung stimmt | B13 |
| T14 | `%TEMP%` und `%windir%` zeigen auf einen fremden Ordner | Kein Einfluss | B1 |
| T15 | Helfer bekommt Pfad, unbekannte Kennung oder zusätzliche Option | Beendet sich, nichts gelöscht | C1 |
| T16 | Fremde DLL neben dem Helfer, mit dem Namen einer von ihm geladenen System-DLL | Wird nicht geladen | C4 |
| T17 | T3 bis T5 mit abgeschaltetem RedirectionGuard | Gleiches Ergebnis | C5 |
| T18 | Leerer Zielordner nach vollständigem Löschen | Zielordner bleibt | A5 |
| T19 | Cookies und Logins von `amazon.de` löschen, daneben `www.amazon.de`, `notamazon.de`, `amazon.de.example.com`, `amazon.co.uk` | Nur `amazon.de` und `www.amazon.de` sind weg | D6 |
| T20 | Browser läuft bei der Vorschau oder startet vor dem Löschen, Datenbank ist gesperrt | Nichts geändert | D3 |
| T21 | Unbekannte Version, fehlende Spalte, beschädigte Datenbank | Datei unverändert | D9 |
| T22 | Abbruch oder Fehler vor dem `COMMIT` und vor dem Austausch von `logins.json` | Alte Daten vollständig lesbar | D9, D10 |
| T23 | Suche nach einem gelöschten Testwert in Datenbank, `-wal`, `-journal`, allen drei `logins`-Dateien und dem Temp-Ordner | Kein Treffer, keine Kopie | D5, D9, D10 |
| T24 | Chromium-Login mit Notiz löschen | Notiz ist auch weg | D9 |
| T25 | Profil mit jeder der Spuren aus D8, `Login Data For Account` | Logins unverändert | D2, D8 |
| T26 | Testwerte für Website, Benutzername, Cookie und Passwort in allen Protokollen und Fehlern suchen | Kein Treffer | D4 |
| T27 | Echtes Testprofil von Chrome, Edge, Brave, Firefox, Vivaldi, Opera und Opera GX nach dem Löschen starten | Profil intakt, übrige Einträge vorhanden | D2, D9, D10 |
| T28 | Schalter an und aus, Wert vorher vorhanden oder nicht vorhanden | Ausgangszustand genau wiederhergestellt | E6 |
| T29 | Schalter zweimal an; Wert dazwischen fremd geändert, dann aus | Erste Sicherung bleibt; fremder Wert bleibt | E6 |
| T30 | Unerwarteter Typ oder Wert vor dem Einschalten und in der Sicherung | Nichts geändert | E6 |
| T31 | Registry-Link an jeder Stelle des Schlüsselpfads | Nichts geändert, Ziel des Links unberührt | E7 |
| T32 | Helfer läuft unter anderem Admin-Konto | Wert landet beim angemeldeten Benutzer | E5 |
| T33 | Helfer bekommt SID, Schlüssel, Wert oder unbekannte Schalterkennung | Beendet sich, nichts geändert | E4, C1 |
| T34 | Zweiter von zwei Werten scheitert; Sicherung lässt sich nicht speichern | Erster Wert zurückgestellt; nichts geändert | E6, E8 |
| T35 | Gerät als verwaltet oder unklar gemeldet | Nur Anzeige, auch im Helfer | E9 |
| T36 | Oberfläche endet, 15 Minuten ohne Befehl, Befehl von einem anderen Prozess | Helfer beendet sich oder lehnt ab, nichts gelöscht | C7 |
| T37 | Prüfung der ganzen Schalterliste | Nur erlaubte Zweige, kein Bereich aus E2 | E1, E2, E4 |
| T38 | Firefox-Login steht in `logins.db`, `logins.json` und `logins-backup.json`; einmal ist `logins.db` aktiv, einmal `logins.json` | Überall weg und nach dem Start von Firefox nicht zurück | D2 |
| T39 | Eine der drei Firefox-Dateien ist gesperrt oder hat eine unbekannte Version | Alle drei unverändert | D2, D9 |
| T40 | Datei im Papierkorb oder in einem Ordner darin ist geöffnet | Ganzes Laufwerk bleibt, Meldung nennt den Grund | B7, B12 |
| T41 | Eintrag im Papierkorb kommt nach der Vorschau dazu oder gehört zu einer Ausnahme | Ganzes Laufwerk bleibt | B5, B12 |
| T42 | Nach dem Leeren liegt eine Datei noch auf der Platte | Zählt nicht als gelöscht | B12, B13 |
| T43 | Datei oder Ordner im Ziel steht als Quelle oder Ziel in der Liste für den Neustart, auch mit kurzem Namen und neben Einträgen mit leerem Ziel | Bleibt samt Inhalt, der Rest wird gelöscht | B14 |
| T44 | Eintrag kommt nach der Vorschau dazu; Liste ist nicht lesbar | Eintrag bleibt; ganzes Ziel bleibt | B14 |
| T45 | Je Sperrgrund aus C8, auch wenn er erst nach der Vorschau eintritt; Fehler, Teilergebnis oder keine Antwort bei der Abfrage | Ganzes Ziel bleibt, Meldung nennt den Grund | C8 |
| T46 | Update-Reste prüfen und löschen | Kein Dienst wurde vom Helfer gestoppt oder umgestellt, der Starttyp ist unverändert | C8 |
| T47 | Während des Löschens beginnt eine Installation | Der Helfer hört vor dem nächsten Löschen auf, ebenso bei Fehler oder ausbleibender Antwort. Das Suchergebnis darf nachgestellt sein | C8, B13 |
| T48 | Ordner in `Download` mit alten Dateien und einer jungen | Der ganze Ordner bleibt | C8 |
| T49 | Fremde COM-Registrierung für die Windows-Update-Klassen unter `HKCU\Software\Classes`, Helfer erhöht gestartet | Die fremde DLL wird nicht geladen | C4, C8 |
| T50 | `wuauserv` ist deaktiviert | Keine Abfrage, ganzes Ziel bleibt, der Starttyp ist unverändert | C8 |
| T51 | Unterordner in Temp, darin neben unbenutzten Dateien: ein laufendes Programm, eine geladene DLL (auch schreibgeschützt), eine offene Datei, je einmal alt genug und zu jung; Arbeitsordner eines laufenden Programms; ein Ordner ohne Leserecht | Der ganze Unterordner bleibt, ein zweiter ohne Benutzung wird gelöscht | B7 |
| T52 | Eine Datei im Unterordner wird erst während des Löschens geöffnet | Der Rest des Ordners bleibt | B7 |
| T53 | Jeder Browser: sichern, Daten ändern, wiederherstellen | Inhalt, leere Ordner und Schreibzeiten wie vorher, der geänderte Stand liegt daneben | G5, G6 |
| T54 | Testwerte, Dateinamen und Browsername in der Sicherung suchen | Kein Treffer | G4 |
| T55 | Sicherung gekürzt, verlängert oder an einer Stelle verändert | Browserdaten unverändert, kein Rest | G4, G6 |
| T56 | Browser läuft vorher oder startet währenddessen, eine Datei ist geöffnet oder ändert sich nach dem Kopieren | Keine Sicherung, Browserdaten unverändert | G3, G5 |
| T57 | Fehler vor jeder der beiden Umbenennungen; Browser legt dazwischen einen neuen Ordner an; Abbruch des Programms dazwischen; danach scheitert auch das Zurückholen | Alter Stand ist wieder da oder lässt sich zurückholen, aber nicht löschen | G6 |
| T58 | Vorherigen Stand zurückholen; wiederherstellen, obwohl noch einer da ist | Genau wie vorher; abgelehnt | G6, G7 |
| T59 | Vorherigen Stand löschen, darin eine Junction, eine schreibgeschützte Datei oder ein Ordner aus den Ausnahmen | Ziel der Junction und jetziger Stand bleiben, der übrige Teil lässt sich nicht zurückholen; nichts gelöscht | G7, G8, B3 |
| T60 | Browser ist älter als die Sicherung | Abgelehnt | G6 |
| T61 | Abbruch beim Sichern und beim Entpacken | Kein Rest, nichts verändert | G5, G6 |
| T62 | Echtes Testprofil aller sieben Browser sichern, ändern, wiederherstellen und starten | Browser hat den gesicherten Stand | G6 |

Die CI läuft auf Windows Server. Ob ein Schalter wirkt, muss deshalb zusätzlich auf Windows 11 geprüft werden, möglichst auch auf Home. Bis dahin gilt er als ungeprüft und erscheint nicht im Release.

## Prüfliste für neue Ziele

Ein Pull Request mit einem neuen Ziel beantwortet:

1. Welcher Ordner genau, und welche Quelle oder welcher Test auf Windows belegt ihn?
2. Oberfläche oder Helfer?
3. Dürfen Programme ohne Adminrechte dort schreiben?
4. Was verliert der Benutzer, und kann Windows oder das Programm es neu anlegen?
5. Welche Dateien sind erlaubt, und welches Mindestalter gilt?

## Prüfliste für neue Schalter

1. Welcher Schlüssel, Wertname, Typ und Zielwert, und welche Quelle belegt sie?
2. Welche Ausgangswerte sind erlaubt?
3. Oberfläche oder Helfer?
4. Auf welchen Windows-Versionen und Editionen wurde die Wirkung geprüft?
5. Was funktioniert danach nicht mehr, und braucht es Abmelden oder Neustart?

Stand der Quellen: 22. Dezember 2026.
