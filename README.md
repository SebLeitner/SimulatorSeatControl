# SimulatorSeatControl

Lokaler Launcher für deine Simulator-Tools auf Windows x64. Jede Verknüpfung wird zu einer anklickbaren Kachel. Wenn das Programm läuft, wird aus **Starten** automatisch **Fokus**.

![SimulatorSeatControl in der kompakten Ansicht und den Aktionen Starten und Fokus](https://raw.githubusercontent.com/SebLeitner/SimulatorSeatControl/main/docs/Beispiel.png)

*Beispielansicht mit Testdaten. Für installierte Programme verwendet die App nach Möglichkeit deren Symbole.*

## In drei Schritten loslegen

1. Bei GitHub anmelden und unter [Actions · Windows x64](https://github.com/SebLeitner/SimulatorSeatControl/actions/workflows/windows.yml) den letzten erfolgreichen Lauf auf `main` öffnen. Unter **Artifacts** das Paket **SimulatorSeatControl-win-x64** herunterladen. Das zweite Artefakt enthält Beispielansichten.
2. Die ZIP-Datei in einen beschreibbaren Ordner entpacken und **SimulatorSeatControl.exe** doppelklicken. Die .NET-Laufzeit ist enthalten.
3. Eigene vertrauenswürdige Windows-Verknüpfungen vom Desktop ins Fenster ziehen oder über **Tools-Ordner** in den Unterordner `Tools` neben der EXE kopieren. Der Dateiname bestimmt den Kartentitel. Die Originalprogramme bleiben an ihrem bisherigen Ort.

Der Import kopiert Verknüpfungen und überspringt vorhandene Dateinamen. Du kannst die Kopien in `Tools` jederzeit umbenennen oder entfernen. Die Ansicht aktualisiert sich alle zwei Sekunden. **F5** liest alles neu ein. **Strg+F** sucht nach Tool oder EXE, **Esc** setzt Suche und Filter zurück.

## Programme, Firefox-Favoriten und Ordner

Ab Version 0.3.1 legt SimulatorSeatControl diese drei Ablagen neben der EXE an. Der Plusknopf rechts neben den Tabs fügt dem gewählten Bereich einen Eintrag hinzu.

| Tab | Unterordner | Hinzufügen |
| --- | --- | --- |
| Programme | `Tools\Programme` | EXE oder Windows-Verknüpfung auswählen. Auch Steam-Spielstarts als .url sind möglich. |
| Firefox-Favoriten | `Tools\Firefox` | Adresse mit https:// oder http:// eingeben, Adresse aus dem Browser hineinziehen oder eine .url ablegen. |
| Ordner | `Tools\Ordner` | Einen Ordner auswählen, hineinziehen oder eine .lnk zum Ordner ablegen. |

Die App erkennt den Typ am Ziel. Alte Links in `Tools` und vorhandene Kategorien bleiben an Ort und Stelle. Auch unter den drei neuen Ablagen ist je eine Kategorieebene möglich. Ein Beispiel ist `Tools\Firefox\Flugplanung\SimBrief.url`. Kopierte Links behalten ihre Argumente. Beim Import eines Ordners oder einer EXE entsteht eine Verknüpfung, die Originale bleiben unverändert.

Webseiten öffnen in einem neuen Tab der installierten Firefox-Desktopversion. Die Favoritenliste ist lokal und unabhängig von der Lesezeichendatenbank des Browsers. Wird Firefox nicht gefunden, erscheint ein Hinweis. Ordner öffnen im Explorer. Im Kontextmenü kannst du für jede Kachel einen eigenen Anzeigenamen und ein Bild (PNG, ICO oder JPEG) wählen. Die Bilddatei bleibt am gewählten Ort.

[Firefox-Favoriten ansehen](docs/Firefox.png) · [Ordner ansehen](docs/Ordner.png)

## Startprofile

1. **Startprofile → Neues Startprofil** öffnen und Namen eingeben, z. B. „A320“.
2. In der Spalte **Start** gewünschte Programme, Webseiten und Ordner anhaken. **Hoch** und **Runter** bestimmen die Reihenfolge.
3. Pro Eintrag optional eine Pause davor in Sekunden eintragen (0 bis 600). **Auf Prozess warten** hält den Ablauf nach dem Start an, bis die zugeordnete EXE läuft. Nach 120 Sekunden bricht der Ablauf mit einer Meldung ab. Das ist keine Prüfung, ob der Flug geladen ist.
4. **Manuell bestätigen** beim gewünschten Tool anhaken. Nach dem Start und einer eventuellen Prozessprüfung wartet das Profil ohne Zeitlimit auf **Weiter**, auch bei bereits laufenden Tools. Eine EXE-Zuordnung ist dafür nicht nötig. **Abbrechen** oder Schließen des Dialogs beendet die Kaskade. Steht MSFS direkt darunter, startet er erst nach deiner Freigabe.
5. Mit **OK** speichern. Unter **Startprofile → Profilname → Starten** ausführen. Der Stoppknopf bricht ausstehende Schritte ab. Bereits geöffnete Programme bleiben aktiv.

Erkannte laufende Programme werden übersprungen. Webseiten und Ordner öffnen bei jedem Profilstart. Bei gelbem Status ist ein Mehrfachstart möglich. Ein fehlender Link stoppt den Ablauf. Nach dem Verschieben oder Umbenennen einer Linkdatei die Auswahl im Profil aktualisieren. Eigene Anzeigenamen ändern die Zuordnung nicht.

### Profil beenden

Mit **Profil beenden** neben **Startprofile** wählst du einen Profilstart anhand von Name, Uhrzeit und Nummer. Bei schmalen Fenstern findest du die Funktion im Menü **Startprofile**. Entferne den Haken bei Programmen, die offen bleiben sollen, und bestätige mit **Beenden**.

Die Programme schließen in umgekehrter Startreihenfolge. Reagiert ein Programm nach zehn Sekunden noch nicht oder hat es kein Hauptfenster, fragt die App vor dem erzwungenen Beenden einzeln nach. Dabei können ungespeicherte Daten verloren gehen.

Die Liste enthält nur direkt gestartete Programme, für die Windows einen eindeutigen Prozess mit passendem EXE-Pfad zurückgegeben hat. Bereits laufende, separat gestartete oder später neu geöffnete Instanzen bleiben offen. Webseiten, Ordner und indirekte Starts etwa über Steam musst du selbst schließen. Auch nach einem abgebrochenen Profilstart kannst du die bis dahin gestarteten Programme beenden. Beim Schließen von SimulatorSeatControl bleiben sie aktiv und die Zuordnung verfällt.

## Ansichten und Reihenfolge

- **Kompakt** zeigt alle Einträge im aktuellen Tab zusammen. Auf einem Full-HD-Monitor passen bei maximiertem Fenster und 100 % Kachelgröße üblicherweise sieben Kacheln in eine Reihe. Kürzere Namen entstehen automatisch, zum Beispiel wird „Radio - Verknüpfung.lnk“ als „Radio“ angezeigt. Der Dateiname bleibt erhalten.
- **Symbole** zeigt die Tools in kleineren Gruppen. Lege dafür bei Bedarf direkt in `Tools` Unterordner an, etwa `Tools\Cockpit` und `Tools\Hardware`. Verknüpfungen direkt in `Tools` stehen dann unter „Allgemein“. Ohne Unterordner bleibt alles in einer Gruppe. Die Suche findet auch Kategorien.
- **Kachelgröße** unten rechts regelt die Größe von 70 bis 150 %. Ein Klick auf die Prozentzahl stellt 100 % wieder her.
- Ziehe eine Kachel auf eine andere, um ihre Position zu übernehmen. In der Symbolansicht sortierst du innerhalb derselben Gruppe. Um die Kategorie zu ändern, verschiebe die Verknüpfung im Explorer. Bei einer manuellen Prozesszuordnung ggf. auch die passende Textdatei im jeweiligen Unterordner `Status` mitnehmen.
- **Rechtsklick** oder **Umschalt+F10** öffnet die Optionen. „Alphabetisch sortieren“ hebt die eigene Reihenfolge auf. Ansicht, Größe und Reihenfolge werden in `Tools\Status\layout.json` gespeichert.

![Symbolansicht mit Beispielgruppen](https://raw.githubusercontent.com/SebLeitner/SimulatorSeatControl/main/docs/Symbole.png)

## MonitorLock (Soft Lock)

Mit **Lock aus / Lock an** oben in der Leiste reservierst du einen Bildschirm für den Simulator.
Beim ersten Klick wählst du den Monitor anhand Gerätename, Auflösung und Desktopposition.
Weitere Klicks schalten die Sperre ein oder aus. Über Rechtsklick kannst du den Monitor wechseln
oder erlaubte EXE-Namen hinzufügen. Der gewählte Monitor und die Ausnahmen bleiben in den
lokalen Einstellungen erhalten; die Sperre selbst ist bei jedem Programmstart zunächst aus.

- Normale sichtbare Programmfenster, die den reservierten Bildschirm überlappen, werden nach
  dem Loslassen der Maus auf ihren letzten freien Bildschirm zurückgeschoben. Neu geöffnete
  Fenster werden auf einen freien Monitor verlegt. Wenn die Fläche zu klein ist, wird das
  Fenster passend verkleinert, soweit die Anwendung das unterstützt.
- MSFS 2020 und 2024 (auch vom Simulatorprozess erstellte Popouts) werden nie verschoben.
  Eigene Panels anderer Prozesse lassen sich über die Ausnahmen zulassen.
- Die Maus bleibt frei beweglich. Der Schutz greift nur bei laufendem SeatControl und mindestens
  zwei Monitoren. Bei einer geänderten Bildschirmkonfiguration wird er deaktiviert.
- Das ist keine echte Windows-Monitorsperre: Fenster können kurz sichtbar sein; Systemdialoge,
  Toolfenster/Overlays, erhöhte Prozesse und manche Vollbildprogramme können ausgenommen sein
  oder sich nicht zuverlässig verschieben lassen. Für einen vertraulichen Stream eine
  Spiel-/Fensteraufnahme statt einer Bildschirmaufnahme verwenden.

## OBS · Joystick-Hotkeys (ab 0.4.0, Push-to-Talk ab 0.4.1)

Damit kannst du z. B. den Jabra-Lautsprecher **nur im Stream** stumm- und wieder einschalten,
ohne den Simulator zu verlassen. Keine Tastatur-Simulation, kein JoyToKey und kein
zusätzliches Plug-in für OBS Studio ab Version 28 erforderlich.

1. In OBS über **Quellen → + → Audioausgabeaufnahme** den Jabra anlegen (z. B. `Jabra Speaker`).
   Wenn der Ton außerdem über Desktop-Audio aufgenommen wird, diese Doppelaufnahme vermeiden.
2. In OBS **Werkzeuge → WebSocket-Server-Einstellungen** öffnen, den Server aktivieren
   und Port (Standard 4455) sowie das Kennwort prüfen. Authentifizierung aktiviert lassen.
3. In SeatControl oben neben dem Plusknopf auf **OBS** klicken. Port und Kennwort eintragen,
   **Quellen laden** anklicken. Die Liste enthält audiofähige OBS-Quellen einschließlich globaler Audioquellen.
4. Quelle und Aktion auswählen. **Halten (Push-to-Talk)** ist ab 0.4.1 die Standardaktion:
   solange die Joystick-Taste gedrückt ist, hört der Stream diese Quelle. Beim Loslassen wird
   sie stumm. Alternativ **Umschalten**, **Stumm** oder **Ton an**. Auf **Taste lernen**
   klicken und die gewünschte physische Joystick-Taste drücken. Ggf. zunächst drücken/loslassen
   und erneut drücken, damit ein erster HID-Report als Ausgangszustand erfasst wird.
5. **Hinzufügen** anklicken; weitere Buttons können einzeln belegt werden. Eine Zuordnung
   auswählen und mit **Ersetzen** ändern oder **Löschen** entfernen. Pro Geräte-Taste ist eine Zuordnung möglich.
6. **Joystick-Hotkeys aktivieren** anhaken und **Speichern**. SeatControl kann minimiert bleiben.
   Der Status der letzten OBS-Aktion wird in SeatControl angezeigt (auch im Tooltip des OBS-Knopfs).

**Für eine vorhandene Jabra-Belegung:** Zuordnung in der Liste auswählen, Quellen laden,
**Halten (Push-to-Talk)** einstellen, **Ersetzen** und **Speichern**. Vorhandene Umschalt-Zuordnungen
werden nicht automatisch geändert.

SeatControl empfängt Standard-HID-Button-Reports von Joysticks, Gamepads und Multi-Axis-Controllern
im Hintergrund über Windows Raw Input. Eine gehaltene Taste löst nicht wiederholt aus; bei
PTT löst Loslassen die Stummschaltung aus, bei den anderen Aktionen nichts. Bei USB-Trennung
werden gehaltene Tasten als losgelassen behandelt. Die Lernansicht pausiert alle gespeicherten Zuordnungen. Nicht jede Sondertaste,
Achse, POV-Richtung oder herstellerspezifische HID-Schnittstelle ist ein Standard-HID-Button.
Bei USB-Port-Wechseln kann Windows eine neue Geräte-ID vergeben; dann erneut lernen.
Eine Taste kann gleichzeitig MSFS steuern; eine unerwünschte Zuordnung im Simulator entfernen.

OBS muss lokal laufen. PTT hält eine WebSocket-Verbindung offen, setzt beim Start alle
PTT-Quellen auf stumm und synchronisiert beim Verbindungsabbruch erneut den aktuellen Sollzustand.
Ein Loslassen während eines laufenden Einschaltbefehls wird danach abgearbeitet. Mehrere
PTT-Tasten für dieselbe Quelle öffnen sie, solange mindestens eine davon gehalten wird;
PTT und andere Aktionen dürfen dieselbe Quelle nicht gemeinsam steuern. Während PTT aktiv
ist, stellt SeatControl den Sollzustand auch nach manuellen Änderungen in OBS wieder her.
Beim Öffnen der Einstellungen, Deaktivieren oder regulären Schließen versucht SeatControl,
alle PTT-Quellen stummzuschalten. Bei nicht erreichbarem OBS, Programmabsturz oder erzwungenem
Beenden ist die Stummschaltung nicht garantiert – dann den Zustand direkt in OBS prüfen.
Andere Aktionen verbinden sich pro Tastendruck neu; ein Toggle wird niemals automatisch wiederholt.
Bei Umbenennung oder Wechsel der Szenensammlung die Zuordnung ggf. aktualisieren.
Der Lautsprecher in Windows bleibt hörbar – nur die OBS-Quelle wird geschaltet. Der OBS-Knopf
zeigt aktivierte Hotkeys an, keine permanente Serververbindung. Das Kennwort wird per Windows
DPAPI benutzergebunden verschlüsselt in `Tools\Status\layout.json` gespeichert; auf einem
anderen Windows-Konto/PC muss es neu eingegeben werden.

## Starten und wechseln

Klicke auf die gesamte Kachel oder nutze die Leertaste. Der Hinweis beim Überfahren zeigt den vollständigen Namen, den Pfad und Details zum Status.

| Anzeige | Verhalten |
| --- | --- |
| Starten (blau) | **Starten** öffnet die Windows-Verknüpfung mit ihren Argumenten und ihrem Arbeitsordner. |
| Startet … | Ein zweiter Start ist kurz gesperrt. Bei bekannter EXE bis zur Erkennung, höchstens zwölf Sekunden. |
| Fokus | Ein Klick holt das laufende Programm nach vorn. Ein minimiertes Fenster wird wiederhergestellt. |
| Aktiv | Das Tool läuft ohne erkennbares Hauptfenster. Ein Klick startet es kein zweites Mal. Bei Hintergrundprogrammen das Symbol im Infobereich der Taskleiste prüfen. |
| Starten (gelb) | Der Start ist möglich. Der Status lässt sich aktuell nicht sicher ermitteln und Mehrfachstarts sind möglich. |
| Prüfen | Ziel oder Link ist nicht lesbar. Details stehen im Hinweis beim Überfahren der Karte mit der Maus. |

SimulatorSeatControl erkennt auch Programme, die schon vor ihm gestartet wurden. Standardmäßig vergleicht es den vollständigen EXE-Pfad in der aktuellen Windows-Sitzung. Bei mehreren Instanzen hat ein sichtbares Hauptfenster Vorrang. Verschiedene Startparameter derselben EXE unterscheiden keine Instanzen. Windows kann den Fokuswechsel einschränken. Dann erscheint ein Hinweis am unteren Fensterrand.

### MSFS 2020 über Xbox, Microsoft Store oder Steam

Wenn Windows beim Auswählen von `FlightSimulator.exe` den Zugriff verweigert, den Dateidialog schließen. **Rechtsklick auf die Simulator-Kachel → MSFS 2020 zuordnen** genügt. Die Zuordnung funktioniert auch bei ausgeschaltetem Simulator. Weder Administratorrechte noch Änderungen an Dateiberechtigungen sind dafür nötig.

Die Kachel startet weiterhin die vorhandene Verknüpfung, zum Beispiel ein Startskript oder einen Steam-Link. Nur die Erkennung verwendet bei dieser Option den exakten Prozessnamen `FlightSimulator.exe` in der aktuellen Windows-Sitzung. Der Installationspfad spielt dabei keine Rolle. Andere Programme mit demselben Namen können daher ebenfalls erkannt werden. Bei mehreren Treffern bleibt der Fokuswechsel gesperrt. **Rechtsklick → Automatische Erkennung** entfernt die Auswahl.

### Launcher, Steam und Skripte

Wenn die Verknüpfung zunächst einen Launcher öffnet, kannst du über **⋯ → Prozess zuordnen** die EXE des eigentlichen Programms wählen. Der Start bleibt unverändert. **⋯ → Automatische Erkennung** entfernt die Zuordnung.

Die Zuordnung steht lokal unter `Status\<Dateiname der Verknüpfung>.txt` im Ordner der Verknüpfung. Nach dem Umbenennen einer Verknüpfung bei Bedarf neu zuordnen. Ohne eindeutige EXE, etwa bei gemeinsam genutzten Skript-Interpretern, bleibt der Status offen. Für Webseiten und Ordner zeigt die App einfach „Öffnen“.

- Unterstützt werden `.lnk` sowie `.url` mit HTTP, HTTPS, `steam://rungameid/<ID>` oder `steam://run/<ID>`. Tiefere Unterordner, der reservierte Ordner `Status`, symbolisch verknüpfte Verzeichnisse (Reparse Points) und direkt hineinkopierte Programme werden ignoriert.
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
