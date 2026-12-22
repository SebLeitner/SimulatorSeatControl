# SimulatorSeatControl

Lokaler Launcher für deine Simulator-Tools auf Windows x64. Jede Verknüpfung bekommt eine Karte. Wenn das Programm läuft, wird aus **Starten** automatisch **Fokus**.

![SimulatorSeatControl mit neun Beispielkarten und den Aktionen Starten und Fokus](https://raw.githubusercontent.com/SebLeitner/SimulatorSeatControl/main/docs/Beispiel.png)

*Beispielansicht mit Testdaten. Für installierte Programme verwendet die App nach Möglichkeit deren Symbole.*

## In drei Schritten loslegen

1. Bei GitHub anmelden und unter [Actions · Windows x64](https://github.com/SebLeitner/SimulatorSeatControl/actions/workflows/windows.yml) den letzten erfolgreichen Lauf auf `main` öffnen. Unter **Artifacts** das Paket **SimulatorSeatControl-win-x64** herunterladen. Das zweite Artefakt enthält Beispielansichten.
2. Die ZIP-Datei in einen beschreibbaren Ordner entpacken und **SimulatorSeatControl.exe** doppelklicken. Die .NET-Laufzeit ist enthalten.
3. Eigene vertrauenswürdige Windows-Verknüpfungen vom Desktop ins Fenster ziehen oder über **Tools-Ordner** in den Unterordner `Tools` neben der EXE kopieren. Der Dateiname bestimmt den Kartentitel. Die Originalprogramme bleiben an ihrem bisherigen Ort.

Der Import kopiert Verknüpfungen und überspringt vorhandene Dateinamen. Du kannst die Kopien in `Tools` jederzeit umbenennen oder entfernen. Die Ansicht aktualisiert sich alle zwei Sekunden. **F5** liest alles neu ein. **Strg+F** sucht nach Tool oder EXE, **Esc** setzt Suche und Filter zurück.

## Starten und wechseln

| Anzeige | Verhalten |
| --- | --- |
| Bereit | **Starten** öffnet die Windows-Verknüpfung mit ihren Argumenten und ihrem Arbeitsordner. |
| Startet … | Ein zweiter Start ist kurz gesperrt. Bei bekannter EXE bis zur Erkennung, höchstens zwölf Sekunden. |
| Läuft | Auf **Fokus** oder die Karte klicken, um das Programm nach vorn zu holen. Ein minimiertes Fenster wird wiederhergestellt. |
| Läuft · kein Fenster | **Fokus** ist deaktiviert. Bei Hintergrundprogrammen das Symbol im Infobereich der Taskleiste prüfen. |
| Status offen | Der Start ist möglich. Der Status lässt sich aktuell nicht sicher ermitteln und Mehrfachstarts sind möglich. |
| Verknüpfung prüfen | Ziel oder Link ist nicht lesbar. Details stehen im Hinweis beim Überfahren der Karte mit der Maus. |

SimulatorSeatControl erkennt auch Programme, die schon vor ihm gestartet wurden. Dazu vergleicht es den vollständigen EXE-Pfad in der aktuellen Windows-Sitzung. Bei mehreren Instanzen hat ein sichtbares Hauptfenster Vorrang. Verschiedene Startparameter derselben EXE unterscheiden keine Instanzen. Windows kann den Fokuswechsel einschränken. Dann erscheint ein Hinweis am unteren Fensterrand.

### Launcher, Steam und Skripte

Wenn die Verknüpfung zunächst einen Launcher öffnet, kannst du über **⋯ → Prozess zuordnen** die EXE des eigentlichen Programms wählen. Beispiel für den MSFS 2020 über Steam: Die Steam-Verknüpfung startet das Spiel, während die Zuordnung zu `FlightSimulator.exe` den Status und den Fokus steuert. Der Start bleibt unverändert. **⋯ → Automatische Erkennung** entfernt die Zuordnung.

Die Zuordnung steht lokal in `Tools\Status\<Dateiname der Verknüpfung>.txt`. Nach dem Umbenennen einer Verknüpfung bei Bedarf neu zuordnen. Ohne eindeutige EXE, etwa bei Browser-Tabs oder gemeinsam genutzten Skript-Interpretern, bleibt der Status offen. Eine Zuordnung zum Browser selbst würde dessen Fenster erfassen.

- Unterstützt werden `.lnk` sowie `.url` mit HTTP, HTTPS, `steam://rungameid/<ID>` oder `steam://run/<ID>`. Weitere Unterordner und direkt hineinkopierte Programme werden ignoriert.
- Der Launcher startet nur auf Klick. Beim Schließen bleiben alle gestarteten Programme geöffnet. Keine Netzwerkfreigabe oder Servereinrichtung erforderlich.
- Für ein Update die Anwendung schließen und die EXE ersetzen. Den eigenen Ordner `Tools` behalten.

## Selbst bauen

C# mit .NET 10 und Windows Forms. Für den Build auf Windows x64 wird das .NET-10-SDK benötigt. Im Projektordner in PowerShell ausführen.

```powershell
.\scripts\publish.ps1
```

Das Skript baut die Lösung, führt die Windows-Tests mit einer temporären Verknüpfung und einem eigenen Testfenster aus und erstellt `dist\SimulatorSeatControl-win-x64.zip`. Die ZIP enthält nur die eigenständige EXE und diese Anleitung. Alternativ einzeln starten und testen.

```powershell
dotnet run --project App
dotnet run --project tests
```

Die Tests erzeugen unter `TestResults` Beispielbilder mit fiktiven Tools und Statuswerten.
