# Marketwatch — Projektgedächtnis

Lokale Desktop-App (C# / .NET 8 / Avalonia 11), die deutschsprachige Marktplätze beobachtet,
Treffer in Produktgruppen zerlegt, Preis- und Verkaufsstatistik rechnet und daraus Handelschancen
und Cross-Market-Arbitrage ableitet. Kein Server, keine Cloud, keine Telemetrie.

## Stack
- .NET 8 (`net8.0`, C# 12), SDK über `global.json` auf 8.0.423 gepinnt (auf dem Rechner liegt auch 9.x)
- Avalonia 11.3.13 + CommunityToolkit.Mvvm, compiled bindings (`x:DataType`) durchgängig
- `Microsoft.Extensions.Hosting` 8, EF Core 8 + SQLite, `Microsoft.Extensions.Http.Resilience` (Polly v8)
- AngleSharp (HTML-Parsing), LiveCharts 2 (Charts), Serilog (Datei + Konsole)
- xUnit + FluentAssertions **7.x** (ab 8.0 kommerziell lizenzpflichtig)
- Paketversionen zentral in `Directory.Packages.props`, Build-Einstellungen in `Directory.Build.props`

## Struktur
```
src/Marketwatch.Core/       Domäne, Gruppierung, Statistik, Gebühren, Scoring — ohne EF, ohne UI, ohne HTTP
src/Marketwatch.Data/       EF-Core-DbContext, Entities, Migrationen, Repositories
src/Marketwatch.Adapters/   Marktplatz-Adapter, HTTP, Parsing
src/Marketwatch.Services/   BackgroundServices, Scheduler, Pipelines
src/Marketwatch.App/        Avalonia-Views, ViewModels, DI-Setup
tests/Marketwatch.Core.Tests/
tests/Marketwatch.Data.Tests/      Schema, Konverter, Indizes, Seeding gegen echtes SQLite
tests/Marketwatch.Adapters.Tests/
```
Abhängigkeitsrichtung: `Core ← Data ← Services ← App`, `Core ← Adapters ← Services`.
`Core` referenziert nichts — durchgesetzt per Test (`ArchitectureTests`), nicht per Absichtserklärung.

## Befehle
```bash
dotnet build --warnaserror        # Warnungen sind Fehler
dotnet test                       # muss vor jedem Commit grün sein
dotnet format                     # formatiert; --verify-no-changes prüft nur
dotnet run --project src/Marketwatch.App

# Migrationen (dotnet-ef ist als lokales Tool in .config/dotnet-tools.json gepinnt)
dotnet tool restore
dotnet ef migrations add <Name> --project src/Marketwatch.Data --startup-project src/Marketwatch.Data --output-dir Migrations
```
`.claude/hooks/pre-commit-checks.sh` führt vor jedem `git commit` Format, Build und Tests aus und
blockiert den Commit bei Rot.

**Achtung beim Starten:** Auf diesem Rechner liegt ein X-Server auf `DISPLAY=:0`; `dotnet run` öffnet
ein echtes Fenster und läuft weiter, bis es beendet wird. Zum Prüfen im Hintergrund starten, mit
`xdotool search --name Marketwatch getwindowgeometry %@` verifizieren und den Prozess anschließend
mit `kill` beenden — sonst bleibt ein Fenster stehen.

## Kernkonventionen
- **Preise immer als `long` in Cent** über den `Money`-Value-Type. Kein `double`/`float` in der Preiskette.
  In der Datenbank stehen Centspalten plus eine `Currency`-Spalte je Zeile; `Money` entsteht daraus in
  berechneten Properties. Prozentsätze liegen als Basispunkte (Hundertstelprozent, `int`) in der DB,
  weil SQLite keinen Decimal-Typ hat und Textspalten jede Sortierung nach Marge zerstören würden.
- **Statistik immer auf `watch_group`-Ebene**, nie über eine ganze Watch. Eine Watch-Gesamtstatistik
  darf angezeigt, aber nie als Referenzpreis in eine Margenrechnung eingesetzt werden.
- Alle Zeitstempel `DateTimeOffset` in UTC; Zeit kommt über `TimeProvider`, damit Auktionsenden und
  Kaplan-Meier deterministisch testbar sind.
- Verkaufte und inserierte Preise strikt trennen: Referenz für jede Marge ist der **Sold**-Median.
- Kein Test kontaktiert einen echten Marktplatz — Adapter-Tests laufen gegen Fixtures unter
  `tests/Marketwatch.Adapters.Tests/Fixtures/<marketplace>/`.
- Scraping-Grenzen: kein Login in fremde Konten, keine CAPTCHA-/Bot-Schutz-Umgehung, kein
  automatisiertes Kaufen oder Bieten. Rate-Limits und Selbstabschaltung bei Blockade sind Pflicht.
- Code, Bezeichner und Kommentare Englisch; Doku, UI-Texte und Commit-Messages Deutsch.

## Offene Punkte
Siehe `docs/STATUS.md` (aktueller Stand und bekannte Schwächen), `docs/ENTSCHEIDUNGEN.md`
(Architekturentscheidungen mit Begründung) und `docs/METHODIK.md` (Formeln zu Gruppierung,
Zensierung, Ausreißerfilterung, Marge).
