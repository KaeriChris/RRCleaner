# RRCleaner

Ein Reinigungsprogramm für Windows 10 und 11: ohne Werbung, Spyware, Benutzerkonto und Online-Verbindung.

> **RRCleaner ist noch in Entwicklung.** Es gibt noch kein Release.

## Was es kann

- **Aufräumen:** löscht Temp-Dateien, Absturzberichte, Browser-Caches und auf Wunsch den Inhalt des Papierkorbs.
- **Windows:** löscht auch Temp-Dateien und Absturzberichte von Windows. Dafür fragt Windows nach Adminrechten. Sie gehen nur an ein kleines Hilfsprogramm, das sich danach beendet. Lehnst du ab, bleibt nur dieser Teil stehen.
- **Browserdaten:** zeigt, welche Websites Cookies gespeichert haben, und löscht die Cookies der angehakten. Alle anderen bleiben.
- **Vorschau:** Gelöscht wird nur, was du vorher gesehen und bestätigt hast. Danach steht dort, was stehen blieb und warum.
- **Ausnahmen:** Ordner, Dateien und Websites, die immer bleiben sollen.

Unterstützt werden Chrome, Edge, Brave, Firefox, Vivaldi, Opera und Opera GX.

## Was geplant ist

- **Version 1.0:** Reste von Windows-Updates.
- **Danach:** Schalter für Tracking und andere Windows-Funktionen, gespeicherte Logins nach Website und eine englische Oberfläche.

Nicht geplant sind RAM-Bereinigung, breite Registry-Reinigung, Treiber-Updates, Cloud-Funktionen und ein Zeitplan. Eine Updatefunktion gibt es auch nicht: Neue Versionen erscheinen als Release in diesem Repo.

## Selbst bauen

Du brauchst Windows, das [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0) und Git ab Version 2.30, denn dieses Repo nutzt das Objektformat SHA-256.

```
dotnet build
dotnet test --solution RRCleaner.slnx
dotnet run --project src/RRCleaner.App
```

So gestartet fehlt das Hilfsprogramm für die Dateien von Windows. Vollständig ist RRCleaner, wenn beide Programme in einem Ordner liegen:

```
dotnet publish src/RRCleaner.App --runtime win-x64 --output artifacts/RRCleaner
dotnet publish src/RRCleaner.Helper --runtime win-x64 --output artifacts/RRCleaner
```

Starte das Programm ohne Adminrechte. Mit Adminrechten zeigt es nur einen Hinweis.

## Löschregeln

Was RRCleaner nie löscht und wie das Löschen abläuft, steht in den [Löschregeln](docs/loeschregeln.md).

## Mitwirken

Issues und Pull Requests von außen nimmt dieses Projekt nicht an.
