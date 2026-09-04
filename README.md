# Marketwatch

Desktop-Anwendung zur Marktbeobachtung und Arbitrage-Analyse für deutschsprachige Online-Marktplätze.
Sie beobachtet Suchbegriffe über mehrere Märkte hinweg, zerlegt die Treffer automatisch in echte
Produktgruppen, schätzt Preisverteilung und Verkaufswahrscheinlichkeit und weist daraus Handelschancen
inklusive Gebühren, Steuern und erwarteter Verkaufsdauer aus.

Alles läuft lokal: keine Cloud, kein Server, keine Telemetrie. Die Datenbank liegt im
Anwendungsdatenverzeichnis des Nutzers.

## Voraussetzungen
- **.NET 8 SDK** (8.0.4xx). Die Version ist in `global.json` gepinnt; neuere SDKs auf dem Rechner
  werden dadurch bewusst ignoriert.
- Linux, macOS oder Windows. Es werden keine plattformspezifischen APIs außerhalb der
  `ISecretStore`-Implementierungen verwendet.

## Von null auf lauffähig
```bash
git clone <repo> && cd MarketApp
dotnet restore
dotnet build --warnaserror
dotnet test
dotnet run --project src/Marketwatch.App
```

## Wo liegen die Daten?
| Zweck | Pfad |
|---|---|
| Datenbank | `<AppData>/Marketwatch/marketwatch.db` |
| Logdateien | `<AppData>/Marketwatch/logs/marketwatch-<datum>.log` |
| Einstellungen | `<AppData>/Marketwatch/` |

`<AppData>` ist `%APPDATA%` unter Windows und `~/.config` unter Linux/macOS.
Die Datenbank wird nie ins Repository eingecheckt.

## Zugangsdaten
API-Schlüssel (z. B. eBay, Keepa) liegen niemals im Repository und niemals im Klartext auf der Platte.
Sie werden über den plattformabhängigen Secret Store hinterlegt (Windows DPAPI, macOS Keychain,
libsecret unter Linux) und im Einrichtungsassistenten der Anwendung eingetragen.
Aktuell arbeitet die Anwendung ohne API-Schlüssel gegen öffentlich erreichbare Seiten.

## Dokumentation
- `docs/METHODIK.md` — wie Gruppierung, Verkaufserkennung, Ausreißerfilterung und Margenrechnung funktionieren
- `docs/ENTSCHEIDUNGEN.md` — getroffene Architekturentscheidungen mit Begründung
- `docs/STATUS.md` — aktueller Entwicklungsstand und offene Punkte
