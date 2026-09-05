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

## Meilenstein 2

**Kleinanzeigen statt eBay als Referenzadapter.** Geplant war eBay als erste Implementierung. Beim
Aufzeichnen der Fixtures hat sich gezeigt: **ebay.de antwortet dieser Maschine mit HTTP 403 — mit
ehrlichem User-Agent ebenso wie mit einem Browser-User-Agent.** Die Sperre sitzt serverseitig und wäre
nur mit Techniken zu umgehen, die als Bot-Schutz-Umgehung gelten (TLS-Fingerprint-Spoofing,
Proxy-Rotation); das ist durch §12 des Auftrags und durch die Betriebsregeln ausgeschlossen. Referenz
ist deshalb **Kleinanzeigen**, das zuverlässig Daten liefert und zugleich den schwierigeren Fachfall
abdeckt: keine Endzeit, kein Verkaufssignal, also zensierte Beobachtungen.

Zusätzlich geprüft (04.09.2026, jeweils mit Browser-User-Agent):

| Markt | Ergebnis |
|---|---|
| kleinanzeigen.de | 200, vollständige Trefferliste |
| vinted.de | 200, Katalogseite mit Preisen |
| willhaben.at | 200 |
| booklooker.de | 200, aber Preise nicht im HTML |
| hood.de | Suchpfad `/f/…` liefert 302 auf eine Fehlerseite |
| ebay.de | **403** |
| ricardo.ch | **403** |

**Der eBay-Adapter ist trotzdem gebaut**, wie von dir entschieden — gegen die dokumentierte
`li.s-item`-Struktur. Die Fixtures dazu sind **nachgebildet, nicht aufgezeichnet**, und tragen diesen
Hinweis in der Datei. Die Tests beweisen, dass der Parser diese Struktur korrekt liest; sie beweisen
nicht, dass eBay sie heute noch ausliefert. Im Betrieb meldet sich der Adapter über den
`AdapterHealthMonitor` als *blockiert* — er tut nicht so, als wäre der Markt leer.

**Adapter-Verträge liegen in `Marketwatch.Core`.** `IMarketplaceAdapter`, `ListingDto`, `SearchQuery`,
`AdapterCapabilities`, `RateLimitPolicy` und die Health-Typen sind reine Datenverträge ohne
HTTP-Abhängigkeit. Damit kann die Auswertungsschicht gegen Fähigkeiten programmieren
(`Capabilities.HasSoldData`) statt gegen Marktplatznamen.

**Parsing-Anker sind Datenattribute und strukturierte Daten, keine CSS-Klassen.** Kleinanzeigen liefert
Utility-Klassen, die sich bei jedem Deployment ändern; stabil sind `article[data-adid]`, das eingebettete
schema.org-JSON und die Element-IDs der Detailseite (`#viewad-title`, `#viewad-price`,
`meta[itemprop=price]`).

**Der Preis wird aus dem letzten passenden Textknoten gelesen, nicht aus dem ersten.** Beschreibungen
enthalten regelmäßig Preise anderer Artikel („Just Dance 2021 20,00 €"). Der erste Treffer im
Artikeltext wäre systematisch der falsche — ein Fehler, der die gesamte Preisstatistik verzerrt hätte.
Ein Test hält genau diesen Fall fest.

**„Sehr Gut" wird auf `LikeNew` abgebildet, „Gut" auf `Used`.** Verkäufer bewerten optimistisch. Würde
„gut" als beinahe neu gelten, lägen die Referenzpreise systematisch zu hoch.

**Keine Wiederholung bei 403 und 429.** Die Resilience-Pipeline wiederholt nur bei 5xx, Timeouts und
Netzwerkfehlern. 403 und 429 heißen „aufhören", nicht „nochmal versuchen"; der Circuit Breaker pausiert
den Adapter stattdessen.

**Ein einbrechender Trefferzähler gilt als Störung, nicht als leerer Markt.** Liefert eine Suche
weniger als die Hälfte der Treffer des Vorlaufs, geht der Adapter auf `Degraded` und meldet das. Ohne
diese Prüfung sieht ein Layoutwechsel exakt so aus wie ein Markt ohne Angebote — und verzerrt still
jede Statistik.

**Secret Store plattformabhängig, mit ehrlichem Fallback.** Windows DPAPI, macOS-Schlüsselbund über
`security`, Linux über `secret-tool`; wenn nichts davon vorhanden ist, eine AES-GCM-verschlüsselte
Datei mit Schlüsseldatei (Rechte 0600). Der Fallback schützt gegen Backups, Logs und beiläufiges
Mitlesen — nicht gegen jemanden, der ohnehin als dieser Benutzer Dateien lesen kann. Das steht so auch
im Code.

## Meilenstein 8

**Zeitstempel werden als UTC-`DateTime` gespeichert, nicht als `DateTimeOffset`.** Der SQLite-Provider
kann Vergleichsoperatoren auf `DateTimeOffset`-Spalten **nicht** übersetzen. Die Abfrage „welche
Auktionen enden in den nächsten zehn Minuten" ist damit im Betrieb hart gescheitert — gefunden nicht
durch einen Test, sondern durch das Starten der Anwendung. Ein Value Converter bildet `DateTimeOffset`
jetzt auf UTC-`DateTime` ab und beim Lesen zurück; die Domäne rechnet unverändert mit Offsets, die
Abfrage wird übersetzt und bleibt indexfähig. Ein Regressionstest hält beides fest.

**Migrationen laufen vor den Hintergrunddiensten.** Der Scheduler startete früher gleichzeitig mit dem
Host und fragte die Datenbank ab, bevor die Migration durch war — auf einer frischen Installation
begrüßte die App den Nutzer mit „no such table: watches". Die Reihenfolge ist jetzt festgelegt.

**Gleichnamige Gruppen bekommen das Preisniveau ins Label.** Auf echten Kleinanzeigen-Daten entstanden
zwei Gruppen „Nintendo Switch": Spiele um 22 € und Konsolen um 242 €. Die Trennung war richtig, die
Beschriftung nicht unterscheidbar. Kollidierende Labels tragen jetzt „· um N €".

**Lesemodelle statt Entitäten in der Oberfläche.** `IMarketwatchQueries` liefert Records; die ViewModels
kennen weder EF- noch Avalonia-Typen und werden direkt getestet (`Marketwatch.App.Tests`). Listen werden
serverseitig paginiert, nicht im Speicher gefiltert.

**Schließen beendet die Anwendung nicht.** Das Hauptfenster wird in den Infobereich minimiert, die
Crawl-Dienste laufen im Host weiter; beendet wird über das Tray-Menü. Fensterposition, Größe und die
zuletzt geöffnete Seite werden in `ui-state.json` gesichert.

## Meilenstein 11

**Vier laufende Adapter, zehn dokumentierte Absagen.** Live geprüft am 04.09.2026:

| Markt | Ergebnis | Umsetzung |
|---|---|---|
| Kleinanzeigen | 134 Treffer | HTML, Anker auf `article[data-adid]` und eingebettetes schema.org-JSON |
| Vinted | 96 Treffer | HTML, Anker `a[data-testid=…--overlay-link]` mit Titel, Marke, Zustand und **beiden** Preisen |
| willhaben (AT) | 90 Treffer | **strukturierte Daten** aus `__NEXT_DATA__` — der mit Abstand robusteste Adapter |
| eBay | HTTP 403 | Parser vorhanden, meldet sich im Betrieb als blockiert |
| Amazon | kein offener Zugang | über Keepa, meldet sich ohne Schlüssel als abgeschaltet |

Die übrigen zehn Märkte sind als `PlannedAdapter` registriert und nennen im Einstellungsdialog ihren
Grund (Hood: Suche nur per POST-Formular; Ricardo: 403; Booklooker: Preise nicht im HTML; Momox: nur
App-API; Catawiki: Login nötig; Etsy und Discogs: Schlüssel nötig; Refurbed und Back Market: keine
öffentliche Suche). Ein stillschweigend fehlender Marktplatz sieht aus wie einer ohne Angebote — genau
die Verwechslung, die diese Anwendung vermeiden soll.

**Vintend nennt zwei Preise**, den Artikelpreis und den Betrag inklusive Käuferschutz. Gespeichert wird
der Artikelpreis als Preis und die Differenz als Zusatzkosten: wer dort kauft, zahlt mehr als der
ausgewiesene Preis, und für den Marktvergleich zählt der Effektivpreis.

**Keine Subagenten für die Adapter.** Der Auftrag sieht dafür parallele Subagenten vor. Da alle Adapter
dieselbe DI-Registrierung, dieselbe Testinfrastruktur und dieselben Fixtures anfassen, wären das vier
Agenten mit Konflikten in denselben drei Dateien; sequenziell war es schneller und die Adapter sind
klein.

## Meilenstein 12

**Selbstenthaltende Veröffentlichung ohne Trimming.** `publish.sh` erzeugt je Plattform ein Paket mit
eingebetteter Laufzeit (Linux-x64 rund 48 MB, eine ausführbare Datei). Trimming ist bewusst aus: EF Core
und `System.Text.Json` arbeiten hier über Reflexion, ein getrimmtes Paket würde erst zur Laufzeit und
nur an einzelnen Stellen brechen.

**Eigene Einstellungen als zweite Konfigurationsschicht.** `appsettings.user.json` im
Anwendungsdatenverzeichnis liegt über der ausgelieferten `appsettings.json` und wird auf Änderungen
überwacht — eine geänderte Einstellung wirkt ohne Neustart. Zugangsdaten stehen dort nie.

**Der Assistent ist beim ersten Start das Hauptfenster.** Zuerst gezeigt wird die Frage nach dem
Steuermodus: zwischen Kleinunternehmer und Regelbesteuerung liegen bei einem typischen Geschäft rund
17 Prozentpunkte Marge. Ein Dashboard, das Zahlen zeigt, bevor diese Frage beantwortet ist, wäre
irreführend.

**Warteschlange lehnt doppelte Aufträge ab.** Der erste echte Dauerbetrieb hat gezeigt, dass ein
laufender Crawl jede Minute erneut eingereiht wurde, weil eine Watch erst nach Abschluss als erledigt
gilt. Zwei parallele Läufe derselben Suche kollidierten auf dem Eindeutigkeitsindex. Jobs sind jetzt
über (Watch, Marktplatz) eindeutig, bis der Worker sie freigibt.

**Publish-Eigenschaften gehören ins Skript, nicht in die Projektdatei.** `SelfContained` und
`PublishSingleFile` im csproj erzwingen eine Laufzeitkennung und verschieben damit auch den normalen
Build nach `bin/Debug/net8.0/<rid>/`. Wer danach den gewohnten Pfad startet, testet stillschweigend
einen alten Stand — genau das ist hier zweimal passiert. `publish.sh` übergibt die Eigenschaften jetzt
als Parameter.

## Nachtrag: eBay-Zugang, Hood und idealo

**eBay bekommt zwei Backends, die Zugangsdaten entscheiden.** Liegt eine App-ID im Schlüsselspeicher,
läuft die Browse API; sonst der HTML-Pfad, den ebay.de mit 403 abweist. Der Umweg ist die Mühe wert:
die API liefert `itemEndDate` und `bidCount`, und erst damit lässt sich ein Verkauf **entscheiden**
statt schätzen — auf allen anderen Märkten bleibt „das Inserat ist weg" die beste verfügbare Näherung.
Verkaufte Artikel selbst liefert die Browse API nicht; dafür bräuchte es die Marketplace Insights API,
die eBay gesondert freischaltet.

**Das Token wird eine Minute vor Ablauf erneuert**, nicht erst nach einem 401. Ein Token, das mitten im
Crawl ausläuft, kostet die gerade geholte Seite, und eBay zählt den fehlgeschlagenen Aufruf trotzdem
gegen das Kontingent.

**Der Verbindungstest steht im Assistenten und in den Einstellungen.** Ein Tippfehler in der App-ID
soll dort auffallen und nicht drei Stunden später im Log.

**Hood.de ist umgesetzt, obwohl die Suche nur als POST existiert.** Die Trefferseite trägt vollständige
schema.org-Auszeichnung inklusive `gtin` und `mpn`. Identifier schlagen jede Titelheuristik, deshalb ist
Hood für den Marktvergleich mehr wert, als sein Volumen vermuten lässt. Dafür hat `IHttpFetcher` eine
`PostFormAsync`-Methode bekommen — mit denselben Rate-Limits und demselben Circuit Breaker wie GET.

**idealo ist gebaut, aber ungeprüft.** idealo.de antwortet auf jedem Pfad mit 403, auch auf der
Startseite. Der Parser liest die strukturierten Daten (JSON-LD, ersatzweise Microdata), die die Seite
für Suchmaschinen ausliefert; die Fixture dahinter ist **nachgebildet, nicht aufgezeichnet**. Im Betrieb
meldet sich der Adapter als blockiert. Der Nutzen wäre der Neupreis als Obergrenze für jedes
Gebrauchtangebot — sobald der Zugriff möglich ist.

**Geplante Adapter erzeugen keine Crawl-Läufe mehr**, und ein *abgeschalteter* Adapter gilt nicht mehr
als vollständiger Lauf. Beides fiel im Betrieb auf: eine Watch ohne explizite Zielmärkte legte für jeden
Platzhalter einen Lauf an, und ein abgeschalteter Adapter hätte über die Verschwundenprüfung sämtliche
gespeicherten Angebote seines Marktes zu Verkäufen erklärt.

## Nachtrag: Angebote per Doppelklick öffnen

**Nur `http` und `https` werden an den Browser gereicht.** Jede dieser URLs stammt von einer fremden
Seite. Einen ungeprüften String an den Öffnen-Mechanismus des Systems zu geben hieße, ein Inserat
entscheiden zu lassen, was auf dem Rechner startet. Abgelehnte Links werden protokolliert, nicht geöffnet.

**Die Aktivierung hängt an einer Attached Property, nicht an Code-Behind je Ansicht.** Vier Tabellen
brauchen dasselbe Verhalten; vier Event-Handler in vier Dateien driften auseinander.

**Der Handler ist für bereits behandelte Ereignisse registriert.** Das DataGrid markiert einen
Doppelklick auf eine Zelle als behandelt — so startet es normalerweise den Bearbeitungsmodus — weshalb
ein einfaches `+= DoubleTapped` nie feuert. Registriert wird deshalb über `AddHandler` mit
`handledEventsToo` auf Tunnel- und Bubble-Durchlauf; damit das Ereignis nicht zweimal zählt (Enter
öffnete zunächst zwei Tabs), setzt der erste Durchlauf `Handled`.

## Nachtrag: automatische Aktualisierung der Oberfläche

**Ereignisgesteuert statt Polling.** Die Pipeline meldet über `IDataChangeNotifier`, *was* sich geändert
hat; die offene Seite lädt daraufhin über ihre eigenen Abfragen nach. Gemeldet wird bewusst nur die Art
der Änderung, keine Daten — so verlässt weiterhin keine Entität die Servicesschicht. Ein Timer, der alle
zehn Sekunden die Datenbank abfragt, wäre einfacher gewesen und hätte bei 1900 Angeboten dauerhaft
Arbeit verursacht, die in 99 % der Fälle nichts findet.

**Zwei Sekunden Entprellung.** Ein Crawl meldet in kurzer Folge Angebote, Gruppen, Statistik und
Chancen. Ohne Entprellung würde dieselbe Tabelle viermal für einen Crawl neu aufgebaut und flackern.
Die Meldung wird deshalb nur vorgemerkt; die ohnehin laufende Statusschleife lädt nach, sobald zwei
Sekunden Ruhe herrschen.

**Die Auswahl überlebt das Nachladen.** Chancen- und Angebotslisten merken sich die gewählte Zeile über
ihre Id und stellen sie wieder her. Eine Liste, die dem Nutzer die gerade gelesene Zeile unter dem Cursor
wegzieht, macht aus der Hilfsbereitschaft eine Zumutung. Verschwundene Zeilen werden nicht ersetzt,
sondern die Auswahl aufgehoben.

**Abschaltbar.** In den Einstellungen; der Schalter wird mit dem Fensterlayout gespeichert. Die
Statusleiste zeigt den Zeitpunkt der letzten Aktualisierung, damit sichtbar bleibt, wie alt die Zahlen
sind — gerade wenn der Schalter aus ist.

**Fehler eines Abonnenten kippen keinen Crawl.** Der Melder fängt Ausnahmen der Empfänger ab: die
Benachrichtigung ist eine Gefälligkeit, kein Grund, einen laufenden Crawl scheitern zu lassen.

## Nachtrag: die Platzhalter durchgearbeitet

Von neun Platzhaltern laufen jetzt vier, zwei brauchen nur noch einen Schlüssel, drei bleiben
unmöglich. Geprüft am 05.09.2026, jeder einzeln:

| Markt | Befund | Ergebnis |
|---|---|---|
| refurbed | Trefferseite liegt unter `/search/2/`, nicht unter `/search/` — dort kommt nur die Hülle | **läuft**, 16 Treffer live |
| booklooker | Trefferliste enthält keine Preise, nur eine schema.org-`ItemList` mit Angebots-URLs | **läuft**, 20 Treffer live |
| Etsy | Website antwortet mit CAPTCHA; offizielle API v3 braucht nur einen kostenlosen Anwendungsschlüssel | **API-Adapter**, Schlüssel in den Einstellungen |
| Discogs | Website 403; offizielle API mit Token, `lowest_price` je Release ist ein echter Referenzpreis | **API-Adapter**, Token in den Einstellungen |
| Rakuten | `rakuten.de` ist heute ein Cashback-Portal, die Suche liefert 404 | Marktplatz existiert nicht mehr |
| Ricardo | CAPTCHA-Seite auf jedem Pfad | nicht möglich |
| Catawiki | 403 auf jedem Pfad | nicht möglich |
| Back Market | 403 auf jedem Pfad | nicht möglich |
| Momox | Website 403; Ankaufspreise nur über die App-Schnittstelle | nicht möglich |

**Booklooker holt Detailseiten nach.** Die Trefferliste nennt keine Preise, und eine Liste ohne Preise
ist für eine Statistik wertlos. Der Adapter holt deshalb die ersten zwanzig Angebotsseiten einzeln —
eine Anfrage je Angebot. Deswegen ist sein Rate-Limit niedrig und seine Trefferzahl bewusst klein.

**refurbed ist eine Obergrenze, kein Schnäppchenmarkt.** Er nennt neben dem Refurbished-Preis den
Neupreis desselben Modells. Beides zusammen klammert ein, was ein gebrauchtes Gerät realistisch bringen
kann. Refurbished wird als `LikeNew` geführt, nie als `New`.

**Discogs liefert `lowest_price` je Release** — das günstigste aktuell angebotene Exemplar. Das kostet
eine Anfrage je Release, weshalb nur die ersten zwanzig bepreist werden. Releases, die niemand verkauft,
erzeugen kein Angebot statt eines Preises von null.

**Ein leeres JSON-Array hätte drei Adapter zum Absturz gebracht.** `EnumerateArray().FirstOrDefault()`
liefert bei leerem Array ein undefiniertes Element, und jeder Zugriff darauf wirft. Aufgefallen ist es an
einem Discogs-Release ohne Barcode — dieselbe Stelle steckte auch im eBay- und im idealo-Adapter. Alle
drei sind abgesichert und haben einen Regressionstest.
