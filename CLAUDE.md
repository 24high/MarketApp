# Marketwatch — Projektgedächtnis

Lokale Desktop-App (C# / .NET 8 / Avalonia 11), die deutschsprachige Marktplätze beobachtet,
Treffer in Produktgruppen zerlegt, Preis- und Verkaufsstatistik rechnet und daraus Handelschancen
und Cross-Market-Arbitrage ableitet. Kein Server, keine Cloud, keine Telemetrie.

## Stack
- .NET 8 (`net8.0`, C# 12), SDK über `global.json` auf 8.0.423 gepinnt (auf dem Rechner liegt auch 9.x)
- Avalonia 11.3.13 + CommunityToolkit.Mvvm, compiled bindings durchgängig
- `Microsoft.Extensions.Hosting` 8, EF Core 8 + SQLite, `Microsoft.Extensions.Http.Resilience` (Polly v8)
- AngleSharp (HTML-Parsing), Serilog (Datei + Konsole)
- xUnit + FluentAssertions **7.x** (ab 8.0 kommerziell lizenzpflichtig)
- Paketversionen zentral in `Directory.Packages.props`, Build-Einstellungen in `Directory.Build.props`

## Struktur
```
src/Marketwatch.Core/       Domäne, Gruppierung, Statistik, Gebühren, Scoring, Arbitrage — ohne EF/UI/HTTP
src/Marketwatch.Data/       DbContext, Entities, Migrationen, Repositories
src/Marketwatch.Adapters/   Marktplatz-Adapter, HTTP, Health, Secrets
src/Marketwatch.Services/   Crawl-Pipeline, Gruppierung, Statistik, Chancen, Arbitrage, Discovery, Queries
src/Marketwatch.App/        Avalonia-Views, ViewModels, DI, Tray, Assistent
tests/Marketwatch.Core.Tests/       reine Rechenwege
tests/Marketwatch.Data.Tests/       Schema, Konverter, Indizes, Seeding gegen echtes SQLite
tests/Marketwatch.Adapters.Tests/   Parser gegen aufgezeichnete Fixtures
tests/Marketwatch.Services.Tests/   Pipeline gegen echtes SQLite
tests/Marketwatch.App.Tests/        ViewModels ohne UI
```
Abhängigkeitsrichtung: `Core ← Data ← Services ← App`, `Core ← Adapters ← Services`.
`Core` referenziert nichts — durchgesetzt per Test (`ArchitectureTests`).

## Befehle
```bash
dotnet build --warnaserror
dotnet test
dotnet format                     # --verify-no-changes prüft nur
dotnet run --project src/Marketwatch.App
./publish.sh linux-x64            # selbstenthaltendes Paket
dotnet ef migrations add <Name> --project src/Marketwatch.Data --startup-project src/Marketwatch.Data --output-dir Migrations
```
`.claude/hooks/pre-commit-checks.sh` prüft vor jedem `git commit` Format, Build und Tests.

**Achtung beim Starten:** Auf diesem Rechner liegt ein X-Server auf `DISPLAY=:0`. Vor jedem Build die
laufende Instanz beenden (`pkill -9 -x Marketwatch` — kein `-f`-Muster verwenden, das die eigene
Shell-Zeile trifft), sonst wird die Binärdatei nicht ersetzt und man testet den alten Stand.

## Kernkonventionen
- **Preise immer als `long` in Cent** über den `Money`-Value-Type. Kein `double` in der Preiskette.
  In der DB Centspalten plus `Currency`-Spalte; Prozentsätze als Basispunkte (`int`).
- **Zeitstempel als `DateTimeOffset` in UTC**, in der DB über einen Converter als UTC-`DateTime`:
  SQLite kann `DateTimeOffset` **nicht** vergleichen.
- **Statistik immer auf `watch_group`-Ebene**, nie über die ganze Watch. Referenz jeder Marge ist der
  **Sold**-Median derselben Gruppe im selben Zustand.
- **Ohne Daten keine Aussage:** unter fünf Angeboten keine Statistikzeile, ohne Sold-Daten keine Chance,
  Sell-Through nie über den Beobachtungshorizont hinaus.
- **Ein unvollständiger Crawl schließt nichts:** nur ein vollständiger Lauf löst die Verschwundenprüfung
  aus. Sonst erzeugt eine Sperre eine Welle erfundener Verkäufe.
- **Links aus Marktplatzdaten sind Fremdeingaben.** Vor dem Öffnen wird das Schema geprüft; nur
  `http`/`https` gehen an den Browser (`UrlOpener`).
- Kein Test kontaktiert einen echten Marktplatz — Adapter-Tests laufen gegen Fixtures.
- Scraping-Grenzen: kein Login, keine CAPTCHA-Umgehung, kein automatisiertes Bieten.
- Code, Bezeichner und Kommentare Englisch; Doku, UI-Texte und Commit-Messages Deutsch.

## Offene Punkte
Siehe `docs/STATUS.md`, `docs/ENTSCHEIDUNGEN.md` und `docs/METHODIK.md`.
