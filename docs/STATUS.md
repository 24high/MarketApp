# Status

**Stand:** Meilenstein 1 abgeschlossen (04.09.2026)
**Einstieg für die nächste Session:** diese Datei + `CLAUDE.md` lesen, dann Meilenstein 2 beginnen.

## Erledigt

### Meilenstein 0 — Projektgerüst
- Solution mit sieben Projekten, `git`, `.gitignore`, `.editorconfig` (Stil, Benennung, Nullability als
  Build-Fehler), `global.json` (SDK 8.0.423), `Directory.Build.props`, `Directory.Packages.props`
- Avalonia-App startet im dunklen Fluent-Theme, generischer Host mit Serilog und DI der ViewModels
- Architekturtests: `Core` ohne Infrastruktur, Adapter ohne Persistenz und UI
- Commit-Hook prüft Format, Build und Tests vor jedem Commit

### Meilenstein 1 — Datenmodell
- **Core:** `Money` (Cent-basiert, währungssicher, kaufmännische Rundung), `Currency`, alle
  Domänen-Enums, `ProductIdentifiers`, `MatchRules`, `GroupCentroid`, `Marketplaces`,
  `MarketwatchOptions` (Crawling, Scraping, Robots, Statistik, Steuern)
- **Data:** zehn Entitäten (`watches`, `watch_groups`, `products`, `listings`,
  `listing_price_history`, `listing_observations`, `price_stats`, `opportunities`, `fee_profiles`,
  `shipping_tariffs`) mit je einer `IEntityTypeConfiguration`, Migration `InitialCreate`,
  JSON-Konverter mit Value Comparer, UTC-Konverter für alle Zeitstempel, Enums als Text
- Indizes wie gefordert: `(Marketplace, ExternalId)` unique, `(WatchGroupId, Condition, LastSeenAt)`,
  `(ScheduledEndAt)`, dazu Observations-, Opportunity- und Snapshot-Indizes
- `DatabaseInitializer`: Migration, WAL-Modus, idempotentes Seeding von 6 Gebührenprofilen und
  13 Versandtarifen; korrigierte Zeilen werden nie überschrieben
- App legt die Datenbank beim Start unter `<AppData>/Marketwatch/marketwatch.db` an und zeigt den Stand

**Verifiziert:** `dotnet build --warnaserror` (0/0), `dotnet test` (49 Tests grün: 33 Core, 15 Data,
1 Adapters), `dotnet format --verify-no-changes` sauber, App gestartet — Datenbank wurde angelegt,
19 Referenzzeilen geseedet, Fenster zeigt den Datenbankpfad (per `xdotool` geprüft).

## Als Nächstes: Meilenstein 2 — Adapter-Fundament und eBay
`IMarketplaceAdapter`, `AdapterCapabilities`, `RateLimitPolicy`, Keyed-DI, `IHttpFetcher` mit
Per-Host-Rate-Limit und Polly-Pipeline, `AdapterHealth` mit Selbstabschaltung, `ISecretStore`
(DPAPI/Keychain/libsecret), informativer `RobotsStatusProbe`, eBay-HTML-Adapter mit AngleSharp
inklusive Fixture-Tests.

## Bekannte Schwächen und offene Punkte
- **Gebühren- und Versandwerte sind Schätzwerte.** Sie stehen als Startwerte in der Datenbank und sind
  im Feld `Notes` als solche markiert. Vor dem ersten echten Einkauf müssen sie gegen die aktuellen
  Preislisten geprüft werden — eine Marge auf geratener Provision ist wertlos.
- Repositories gibt es noch nicht; sie entstehen in Meilenstein 3 zusammen mit ihren Aufrufern, statt
  jetzt auf Verdacht Schnittstellen zu definieren.
- `price_stats` und `opportunities` sind modelliert, aber noch von keinem Rechenweg befüllt.
- Es gibt noch keinen Adapter: ohne API-Zugänge hängt alles an HTML-Parsing, und ein Layoutwechsel
  liefert im schlimmsten Fall stumm leere Ergebnisse. Ab Meilenstein 2 müssen die Fixture-Tests deshalb
  bei Strukturbruch laut fehlschlagen, und der Adapter muss einen unplausiblen Trefferrückgang melden
  (`ScrapingOptions.ResultDropWarningRatio`).
- Die Watch-Gesamtstatistik ist im Modell möglich (`price_stats.WatchId`), darf laut Auftrag aber nie
  als Referenzpreis dienen. Diese Regel steht bisher nur in der Dokumentation und muss in Meilenstein 7
  im Code erzwungen werden.
