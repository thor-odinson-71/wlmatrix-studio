# wlmatrix-studio

Matrix-Zeichenregen auf allen Monitoren, mit grafischer Konfigurationsoberfläche.

[English](README.md) · [Español](README.es.md)

wlmatrix-studio ist ein unabhängiger Fork von Asaf Saars wlmatrix. Der
CPU-gerenderte Rust-Screensaver wird durch eine Avalonia/.NET-Oberfläche mit
Mehrmonitorbetrieb, Live-Vorschau, Profilen, optionalem Tray-Symbol,
Dienstverwaltung, Bild- und Textmasken sowie deutscher, englischer und
spanischer Sprachwahl erweitert. Das Projekt richtet sich an GNOME unter
Wayland. Es ist **kein Sperrbildschirm**.

## Windows 11 x64 (Entwicklungsstand)

Der Entwicklungsbranch enthält einen nativen Windows-Renderer, das Studio und
einen unsignierten Benutzerinstaller. Die gemeinsame CI erstellt beide
Plattformen aus demselben Commit. Windows-Abnahme und Virenschutzprüfung stehen
noch aus; CI-Kandidaten sind keine offiziellen Releases. Siehe [MS09](studio/MS09_README.md).

## Installation unter Linux

Für ein veröffentlichtes Binärrelease das passende Archiv
und die SHA-256-Prüfsumme auf der [Release-Seite](https://github.com/thor-odinson-71/wlmatrix-studio/releases)
herunterladen. Nach Prüfung des Archivs entpacken und im entpackten
Verzeichnis ausführen:

```bash
python3 MS06_setup.py install
```

Das Binärpaket benötigt Python 3, systemd-Benutzerdienst, gdbus, flock und die
üblichen nativen Linux-Bibliotheken, aber weder Cargo noch .NET-SDK oder
eine separate .NET-Laufzeit. Der Installer verwendet kein sudo.

Alternativ kann aus dem Quellcode mit
Rust/Cargo, .NET 10 SDK und den Linux-Entwicklungsbibliotheken installiert
werden:

```bash
git clone https://github.com/thor-odinson-71/wlmatrix-studio.git
cd wlmatrix-studio
bash install.sh
```

Anschließend Studio im Anwendungsmenü öffnen oder
`~/.local/bin/matrix-studio` ausführen. In der Studio-Kachel die Sprache wählen;
sie wird nach vollständigem Neustart übernommen.

## Mehrmonitorbetrieb

Jeder Bildschirm hat seine eigene CPU-gerenderte Oberfläche. Die Rechenlast
steigt daher in der Regel mit Anzahl und Auflösung der Monitore. Für geringere
CPU-Auslastung im Studio den Einzelmonitormodus wählen oder
`monitors = "active"` einstellen. Schlägt das Öffnen eines einzelnen Monitors
fehl, laufen die übrigen Fenster weiter. Der fehlende Monitor wird beim
nächsten Erkennungszyklus erneut versucht. Bleibt kein Vollbildfenster übrig,
endet die Sitzung mit einer Fehlermeldung.

## Updates und Deinstallation

Vor einem Update oder einer Deinstallation Studio vollständig beenden.
Das Installationskommando erneut ausführen, um zu aktualisieren. Für die
Deinstallation in einem Quellcode-Checkout:

```bash
python3 studio/MS06_setup.py uninstall
```

In einem entpackten Binärpaket stattdessen `python3 MS06_setup.py uninstall`
verwenden. Konfiguration, Profile, Sprache, Tray-Einstellung und Sicherungen
werden nicht gelöscht. Weitere Details: [Installer-Dokumentation](studio/MS06_README.md).

## Lizenz

Original: [wlmatrix von Asaf Saar](https://github.com/AsafSaar/wlmatrix),
MIT. Erweiterungen und Studio: thor-odinson-71 und Mitwirkende, MIT.
[Autorenhinweise](NOTICE.md) · [Originallizenz](LICENSE) · [Erweiterungslizenz](studio/LICENSE).
