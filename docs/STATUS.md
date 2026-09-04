# Status

**Stand:** Meilenstein 0 abgeschlossen (04.09.2026)
**Einstieg für die nächste Session:** diese Datei + `CLAUDE.md` lesen, dann Meilenstein 1 beginnen.

## Erledigt

### Meilenstein 0 — Projektgerüst
- Solution mit sieben Projekten in der vorgegebenen Struktur, `git`-Repository, `.gitignore`
  (inkl. `*.db`, Secrets), `.editorconfig` mit erzwungenen Stil-, Benennungs- und Nullability-Regeln
- `global.json` (SDK 8.0.423), `Directory.Build.props` (net8.0, C# 12, Nullable,
  `TreatWarningsAsErrors`, `EnforceCodeStyleInBuild`), `Directory.Packages.props` mit zentral
  gepinnten Paketversionen
- Avalonia-App startet mit Hauptfenster im dunklen Fluent-Theme; generischer Host mit Serilog
  (Datei + Konsole) und DI der ViewModels ist verdrahtet
- `AppPaths` legt Datenverzeichnis und Logverzeichnis im Anwendungsdatenordner an
- Architekturtests erzwingen: `Core` ohne Infrastruktur, Adapter ohne Persistenz und UI
- `.claude/hooks/pre-commit-checks.sh` blockiert Commits, wenn Format, Build oder Tests rot sind

**Verifiziert:** `dotnet build --warnaserror` (0 Warnungen, 0 Fehler), `dotnet test` (2 Tests grün),
`dotnet format --verify-no-changes` (sauber), Fenster startet tatsächlich (per `xdotool` geprüft:
Titel „Marketwatch", 1280x800), Commit-Hook getestet (blockt nicht bei Grün, greift nur bei `git commit`).

## Als Nächstes: Meilenstein 1 — Datenmodell
Entities und EF-Konfigurationen für `watches`, `watch_groups`, `products`, `listings`,
`listing_price_history`, `listing_observations`, `price_stats`, `opportunities`, `fee_profiles`;
`Money`-Value-Type mit Value Converter; Enums als Strings; Indizes `(Marketplace, ExternalId)` unique,
`(WatchGroupId, Condition, LastSeenAt)`, `(ScheduledEndAt)`; erste Migration; Seed der Gebührenprofile.

## Bekannte Schwächen und offene Punkte
- Es gibt noch keinen Adapter und keine Fachlogik — bisher steht nur das Gerüst.
- `LiveChartsCore.SkiaSharpView.Avalonia` ist erst in `Directory.Packages.props` gepinnt, aber noch in
  keinem Projekt referenziert; die Charts kommen mit Meilenstein 8.
- Die Steuerung des Scrapings (`legal_mode`, Rate-Limits) existiert bisher nur als Eintrag in
  `appsettings.json`, ohne Code dahinter.
- Ohne API-Zugänge hängt die Datenqualität vollständig an HTML-Parsing; Layoutänderungen der Märkte
  sind das größte Betriebsrisiko dieses Projekts und brauchen ab Meilenstein 2 Fixture-Tests, die
  bei Strukturbruch laut fehlschlagen statt still leere Ergebnisse zu liefern.
