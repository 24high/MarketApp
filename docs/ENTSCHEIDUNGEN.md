# Architekturentscheidungen

Jede Entscheidung, die nicht durch den Auftrag vorgegeben war, mit einem Satz Begründung.

## Meilenstein 0

**SDK über `global.json` auf 8.0.423 gepinnt.** Auf dem Rechner liegt zusätzlich das 9er-SDK und wäre
Standard; ohne Pin würde versehentlich mit .NET-9-Tooling gebaut und die net8.0-Zusage wäre nur noch
Absicht.

**Zentrale Paketverwaltung (`Directory.Packages.props`).** Sieben Projekte mit denselben Bibliotheken
laufen sonst auseinander; Versionskonflikte zwischen Avalonia-Teilpaketen sind die häufigste Ursache
für XAML-Ladefehler zur Laufzeit.

**Avalonia 11.3.13 statt 11.3.20.** `Avalonia.Controls.DataGrid` existiert nur bis 11.3.13.
Gemischte Patchstände innerhalb einer Avalonia-Version sind eine bekannte Fehlerquelle, deshalb wird
der gesamte Stapel auf den höchsten Stand gezogen, den alle Teilpakete gemeinsam haben.

**Avalonia 11 statt 12.** Avalonia 12 ist inzwischen stabil, der Auftrag legt jedoch Avalonia 11 fest,
und LiveCharts 2 sowie das DataGrid sind dort erprobt.

**FluentAssertions 7.2.2 statt 8.x.** Ab Version 8.0 ist FluentAssertions für kommerzielle Nutzung
lizenzpflichtig; 7.x steht weiterhin unter Apache 2.0. Falls später eine Lizenz vorliegt oder auf
`AwesomeAssertions` (freier Fork) gewechselt werden soll, ist das ein Einzeiler in
`Directory.Packages.props`.

**`Microsoft.Extensions.Http.Resilience` statt `Microsoft.Extensions.Http.Polly`.** Das ältere
Polly-Paket bindet Polly v7; die Resilience-Erweiterung baut auf Polly v8 mit Pipelines auf und ist der
von Microsoft gepflegte Weg für Retry, Backoff, Circuit Breaker und Rate-Limiting.

**`InvariantGlobalization` ausgeschaltet.** Die Marktplätze liefern deutsche Zahlen- und Datumsformate
(`1.234,56 €`, `12. Sep. 2026`); ohne ICU-Kulturdaten würde das Parsing stumm falsche Preise liefern.

**Architekturregeln als Test statt als Absichtserklärung.** `ArchitectureTests` prüfen, dass
`Marketwatch.Core` keine Infrastruktur referenziert und Adapter weder Persistenz noch UI kennen.
Die Trennung ist die Voraussetzung dafür, dass die Rechenwege überhaupt prüfbar bleiben, also wird sie
vom Build erzwungen.

**Analyzer-Ausnahmen mit Begründung in `.editorconfig`.** Abgeschaltet sind CA1848 (LoggerMessage-
Delegates, unverhältnismäßig bei wenigen Logaufrufen), CA1031 (`catch (Exception)` ist in der
Adapter-Isolation gewollt), CA1707 (kollidiert mit der Testbenennung) und CA1062 (redundant bei
aktiviertem Nullable). CA1305/CA1304/CA1310/CA1311 sind dagegen scharfgeschaltet, weil kulturabhängiges
Parsen hier direkt zu falschen Preisen führt.

**robots.txt wird nur informativ ausgewertet (Entscheidung des Auftraggebers).** Der Auftraggeber hat
sich ausdrücklich gegen ein blockierendes robots.txt-Gate und für Web-Scraping ohne API-Zugänge
entschieden. Erhoben wurde vorher folgender Stand (Stand 04.09.2026):

| Markt | Relevante Regel für `User-agent: *` | Folge fürs Scraping |
|---|---|---|
| ebay.de | `Disallow: /sch/`, Klartexthinweis gegen automatisierten Zugriff | Suchergebnisseiten sind für Crawler gesperrt; Artikelseiten `/itm/…` wären erlaubt |
| hood.de | `Disallow: /f/*` | Der Suchpfad ist gesperrt |
| kleinanzeigen.de | Suchen `/s-<begriff>/k0` erlaubt, `seite:6+` und Umkreisparameter gesperrt | Nutzbar, aber auf fünf Seiten je Suche begrenzt |
| vinted.de | Katalog erlaubt, `Disallow: /items` | Detailseiten gesperrt, Katalogdaten nutzbar |

Umgesetzt wird die Entscheidung des Auftraggebers: `legal_mode` steht per Default auf
`api_plus_public`, robots.txt wird je Host geladen und der Status im UI und im Log angezeigt, hat aber
keine sperrende Wirkung. Unabhängig davon bleiben konservative Rate-Limits, Backoff und Selbst-
abschaltung bei Blockade verbindlich — sonst liefert die App bei Drosselung stumm unvollständige
Stichproben, was jede Statistik verzerrt. Nicht umgesetzt werden Login-Scraping, CAPTCHA- oder
Bot-Schutz-Umgehung und automatisiertes Kaufen oder Bieten (§12 des Auftrags).

## Meilenstein 1

**Geldbeträge als Centspalte plus Währungsspalte statt als Value Converter.** Der Auftrag sieht einen
EF-Core-Value-Converter für `Money` vor. Ein Converter bildet aber genau eine Spalte ab und kann die
Währung nicht mitführen; EF-8-Complex-Types könnten es, sind aber nicht nullable, und Versandkosten sind
regelmäßig unbekannt. Umgesetzt ist deshalb: `<Feld>Cents` als `long` (nullable, wo der Wert fehlen
kann) plus eine `Currency`-Spalte je Zeile, und `Money` als berechnete Property auf der Entität. Damit
bleibt die gesamte Fachlogik auf `Money` und trotzdem numerisch sortier- und aggregierbar. Value
Converter werden weiterhin verwendet, wo sie passen: Enums als Text, JSON-Spalten, UTC-Zeitstempel.

**Prozentsätze als Basispunkte.** SQLite kennt keinen Decimal-Typ; EF speichert `decimal` als Text,
wodurch jede Abfrage der Art „Marge über 30 %" falsch sortiert. Provisionen, Zahlungsgebühren,
Retourenquote, Umsatzsteuer, Marge und ROI liegen deshalb als `int` in Hundertstelprozent vor
(1100 = 11,00 %) und werden im Code exakt in `decimal` zurückgerechnet.

**Domänenmodell schlank statt doppelt.** Die Entitäten liegen wie vorgegeben in `Marketwatch.Data`.
`Marketwatch.Core` bekommt keine gespiegelte zweite Entitätenwelt, sondern die Wertobjekte
(`Money`, `MatchRules`, `GroupCentroid`, `ProductIdentifiers`), die Enums und ab Meilenstein 3 schmale
Eingaberecords für die Rechenwege. Eine vollständige Doppelung würde bei einer Einzelplatzanwendung nur
Mapping-Code erzeugen, ohne die Testbarkeit zu erhöhen, die schon durch die reinen Funktionen gegeben ist.

**Drittes Testprojekt `tests/Marketwatch.Data.Tests`.** Der Auftrag nennt zwei Testprojekte. Migration,
Value Converter, Indizes und Seeding lassen sich aber weder in `Core.Tests` (dürfte EF nicht kennen)
noch in `Adapters.Tests` sinnvoll prüfen. Die Tests laufen gegen eine echte SQLite-Datei im Temp-
Verzeichnis, nicht gegen den In-Memory-Provider, weil genau das Provider-Verhalten geprüft werden soll.

**`IDbContextFactory` statt Scoped-DbContext.** Hintergrunddienste und UI brauchen jeweils eigene,
kurzlebige Kontexte; ein geteilter Kontext wäre bei nebenläufigen Crawls ein Datenrennen mit Ansage.
SQLite läuft im WAL-Modus, damit die Oberfläche lesen kann, während die Worker schreiben.

**Seed-Daten sind Voreinstellungen, keine Tarife.** Gebührenprofile und Versandtarife werden mit
plausiblen Werten angelegt und im Feld `Notes` als Schätzwert markiert. Das Seeding ist idempotent und
additiv: bestehende Zeilen werden nie überschrieben, `IsUserModified` schützt korrigierte Sätze
zusätzlich. Eine Marge, die auf einem geratenen Provisionssatz beruht, ist wertlos — die Werte müssen
vor dem ersten echten Einkauf gegen die aktuellen Preislisten geprüft werden.

**`dotnet-ef` als lokales Tool.** In `.config/dotnet-tools.json` auf 8.0.30 gepinnt, damit Migrationen
reproduzierbar mit derselben EF-Version erzeugt werden wie die Laufzeit sie anwendet.

**Migrationen von den Stilregeln ausgenommen.** Generierter Code wird in `.editorconfig` als
`generated_code = true` markiert; sonst müsste jede neue Migration von Hand an Formatierungs- und
Analyzer-Regeln angepasst werden, die der Generator beim nächsten Mal wieder ignoriert.
