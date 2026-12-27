# RRCleaner

Ein Reinigungsprogramm für Windows 11: ohne Werbung, Spyware, Benutzerkonto und Online-Verbindung.

Du darfst RRCleaner kostenlos nutzen.

## Was es kann

- **Aufräumen:** löscht Temp-Dateien, Absturzberichte, Browser-Caches und auf Wunsch den Inhalt des Papierkorbs.
- **Windows:** löscht auch Temp-Dateien, Absturzberichte und alte Update-Dateien von Windows. Dafür fragt Windows nach Adminrechten. Sie gehen nur an ein kleines Hilfsprogramm, das sich danach beendet. Lehnst du ab, bleibt nur dieser Teil stehen.
- **Browserdaten:** zeigt, welche Websites Cookies gespeichert haben, und löscht die Cookies der angehakten. Alle anderen bleiben.
- **Browser sichern:** speichert einen ganzen Browser mit allen Profilen verschlüsselt in einer Datei und stellt diesen Stand später wieder her. Das geht nur auf demselben PC mit demselben Windows-Konto. Nach einer Neuinstallation von Windows ist die Datei nutzlos, und nach einem von außen zurückgesetzten Windows-Kennwort unter Umständen auch.
- **Treiber prüfen:** zeigt, ob Windows bei Grafikkarte, Mainboard oder angeschlossenen Geräten Fehler meldet und ob der Grafiktreiber zuletzt ausgefallen ist. RRCleaner liest dabei nur und installiert keine Treiber.
- **Vorschau:** Gelöscht wird nur, was du vorher gesehen und bestätigt hast. Danach steht dort, was stehen blieb und warum.
- **Ausnahmen:** Ordner, Dateien und Websites, die immer bleiben sollen.

Unterstützt werden Chrome, Edge, Brave, Firefox, Vivaldi, Opera und Opera GX.

## Herunterladen und prüfen

Lade unter [Releases](https://github.com/KaeriChris/RRCleaner/releases) die neueste Datei `RRCleaner-….zip` herunter, und zwar nur dort. Die Dateien „Source code“ enthalten kein fertiges Programm.

Ob die Datei unverändert bei dir angekommen ist, zeigt ihre Prüfsumme:

1. Öffne den Ordner mit der ZIP-Datei, klicke mit der rechten Maustaste auf eine freie Stelle und wähle „In Terminal öffnen“.
2. Gib diesen Befehl ein, mit dem Namen deiner Datei:

   ```
   Get-FileHash RRCleaner-1.0.0.zip
   ```

3. Vergleiche den Wert unter „Hash“ mit der Prüfsumme im Text des Releases. Groß- und Kleinschreibung ist egal. Weicht der Wert ab, lösche die Datei und lade sie neu herunter.

## Starten

Entpacke die ZIP-Datei zuerst ganz, zum Beispiel mit Rechtsklick und „Alle extrahieren“, und starte dann `RRCleaner.exe` aus dem entpackten Ordner. Direkt aus der geöffneten ZIP-Datei startet das Programm gar nicht oder nur unvollständig.

Starte es ohne Adminrechte. Mit Adminrechten zeigt es nur einen Hinweis. Es läuft immer nur in einem Fenster.

### Wenn Windows warnt

RRCleaner ist nicht signiert, deshalb kennt Windows den Herausgeber nicht und kann nach dem Herunterladen warnen. Mach nur weiter, wenn du die ZIP-Datei aus diesem Repo hast.

- **„Der Computer wurde durch Windows geschützt“:** Klicke auf „Weitere Informationen“ und dann auf „Trotzdem ausführen“.
- **„Datei öffnen – Sicherheitswarnung“:** Klicke auf „Ausführen“. Diese Warnung kann auch für das Hilfsprogramm `RRCleaner.Helper.exe` kommen, bevor Windows nach Adminrechten fragt.
- **Frage nach Adminrechten:** Klicke auf „Ja“, wenn RRCleaner auch die Dateien von Windows aufräumen soll. Als Herausgeber steht dort „Unbekannt“.
- **„Smart App Control“ blockiert das Programm:** Dann startet RRCleaner auf diesem PC nicht. Windows lässt dabei [keine Ausnahme für einzelne Programme](https://support.microsoft.com/windows/smart-app-control-faq-285ea03d-fa88-4d56-882e-6698afdb7003) zu. Schalte diesen Schutz nicht nur für RRCleaner ab.

## Was geplant ist

- Schalter für Tracking und andere Windows-Funktionen, gespeicherte Logins nach Website und eine englische Oberfläche.

Nicht geplant sind RAM-Bereinigung, breite Registry-Reinigung, Treiber-Updates, Cloud-Funktionen und ein Zeitplan. Eine Updatefunktion gibt es auch nicht: Neue Versionen erscheinen als Release in diesem Repo. Unten links im Fenster steht, welche Version du benutzt und wie alt sie ist.

## Selbst bauen

Du brauchst Windows, das [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0) und Git ab Version 2.30, denn dieses Repo nutzt das Objektformat SHA-256.

```
dotnet build
dotnet test --solution RRCleaner.slnx
dotnet run --project src/RRCleaner.App
```

So gestartet fehlt das Hilfsprogramm für die Dateien von Windows. Vollständig ist RRCleaner, wenn beide Programme in einem Ordner liegen. Für das Hilfsprogramm brauchst du zusätzlich die [Visual Studio Build Tools](https://visualstudio.microsoft.com/downloads/) mit „Desktopentwicklung mit C++“:

```
dotnet publish src/RRCleaner.App --runtime win-x64 --output artifacts/RRCleaner
dotnet publish src/RRCleaner.Helper --runtime win-x64 --output artifacts/RRCleaner
```

## Löschregeln

Was RRCleaner nie löscht und wie das Löschen abläuft, steht in den [Löschregeln](docs/loeschregeln.md).

## Mitwirken

Issues und Pull Requests von außen nimmt dieses Projekt nicht an.
