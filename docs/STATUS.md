# Status

**Stand:** Meilensteine 0 bis 12 abgeschlossen (04.09.2026)
**Einstieg für die nächste Session:** diese Datei + `CLAUDE.md`.

## Was läuft

Die Anwendung ist vollständig bedienbar und wurde gegen echte Marktplätze betrieben.

| Meilenstein | Ergebnis |
|---|---|
| 0 Gerüst | Solution, SDK-Pin, Analyzer als Fehler, Commit-Hook |
| 1 Datenmodell | 11 Entitäten, Migrationen, `Money`, idempotentes Seeding |
| 2 Adapter-Fundament | Rate-Limit, Circuit Breaker, robots-Auswertung, Secret Store, Kleinanzeigen + eBay |
| 3 Crawl-Pipeline | Scheduler, Warteschlange je Markt, Verkaufserkennung, Kaplan-Meier |
| 4 Gruppierung | Regeldatei, IDF-Gewichtung, Signaturwort, Nutzerkorrekturen geschützt |
| 5 Statistik | MAD-Filter, getrimmtes Mittel, untere Preisleiter, Tagessnapshots |
| 6 Gebühren & Marge | drei Steuermodi, vollständige Aufschlüsselung |
| 7 Chancen | Referenz aus Sold-Median, Score, Alarme über vier Kanäle |
| 8 Oberfläche | Dashboard, Watches mit Gruppen, geteilte Chancenseite, Tray-Betrieb |
| 9 Arbitrage | Marktpaar-Matrix, Zustandsabschlag, Produktabgleich über Suchen |
| 10 Discovery | Sweeps, Preisanomalie, Signalwörter, Preissturz, Feedback |
| 11 Adapter | live: Kleinanzeigen, Vinted, willhaben, Hood, refurbed, booklooker; mit Schlüssel: eBay, Amazon, Etsy, Discogs |
| 12 Verpackung | selbstenthaltendes Paket, Ersteinrichtungs-Assistent, Einstellungen |

**Zuletzt verifiziert:** 252 Tests grün, `dotnet build --warnaserror` ohne Warnung,
`dotnet format --verify-no-changes` sauber, veröffentlichtes Linux-Paket (48 MB) gestartet.

**Echter Betrieb:** Kleinanzeigen 125–134 Treffer je Suche, Vinted 96, willhaben 90, Hood 45,
refurbed 16, booklooker 20.
idealo meldet sich korrekt als blockiert statt als leerer Markt. Die Gruppierung
trennt auf echten Daten Plattformen sauber (Ocarina of Time: 3DS ≈ 37 €, N64 ≈ 72–81 €,
GameCube ≈ 53 €, Manga ≈ 19 €) und hält Zubehör und Konvolute heraus.

## Im Betrieb gefundene und behobene Fehler

Diese vier hat erst das Starten der Anwendung gezeigt — jeder hat jetzt einen Regressionstest:

1. **SQLite kann `DateTimeOffset` nicht vergleichen.** „Welche Auktionen enden in den nächsten zehn
   Minuten" scheiterte hart. Zeitstempel werden jetzt als UTC-`DateTime` gespeichert.
2. **Hintergrunddienste starteten vor der Migration** und begrüßten den Nutzer mit „no such table".
3. **Derselbe Crawl-Auftrag wurde jede Minute erneut eingereiht**, solange der vorherige noch lief.
   Zwei parallele Läufe kollidierten auf dem Eindeutigkeitsindex. Die Warteschlange lehnt Doppelte ab.
4. **`SelfContained` in der Projektdatei verschob den Build-Ausgabepfad** nach
   `bin/Debug/net8.0/linux-x64/`. Beim Testen startete danach stillschweigend eine alte Binärdatei —
   zwei Runden lang wurden Korrekturen geprüft, die gar nicht liefen. Die Publish-Eigenschaften stehen
   jetzt in `publish.sh`, nicht im Projekt.
5. **Gleichnamige Gruppen** („Nintendo Switch" für Spiele und für Konsolen) waren nicht unterscheidbar;
   kollidierende Labels tragen jetzt ihr Preisniveau.

## Im Betrieb gemeldet und behoben

**Verkaufte Angebote blieben als offene Chancen stehen** — 68 von 142. Die Auswertung sah nur aktive
Angebote, ein verkauftes kam nie wieder in die Schleife. Chancen folgen jetzt dem Zustand ihres
Angebots: verkauft heißt abgelaufen, wieder eingestellt heißt wieder offen, gekauft bleibt gekauft.
Drei Regressionstests halten das fest.

## Bekannte Schwächen

- **Ohne Sold-Daten keine Chancen.** Kleinanzeigen, Vinted und willhaben melden keine Verkäufe; ein
  Verkauf wird dort erst erkannt, wenn ein Inserat verschwindet. Nach dem ersten Crawl steht deshalb
  noch keine einzige Chance in der Liste — das ist korrekt und kein Fehler. Belastbar wird die
  Verkaufsseite nach einigen Tagen Beobachtung. Der einzige Markt mit harten Verkaufsdaten wäre eBay,
  und der blockt.
- **eBay braucht Zugangsdaten.** Ohne App-ID läuft der HTML-Pfad, den ebay.de mit 403 abweist. Mit
  Zugangsdaten läuft die Browse API; der Tokenfluss ist vollständig offline getestet, die Antwortstruktur
  dagegen **nachgebildet, nicht aufgezeichnet** — ohne Schlüssel ließ sich keine echte Antwort holen.
  Sobald du einen Schlüssel einträgst, sollte der erste Crawl kurz gegengeprüft werden.
- **idealo ist ungeprüft.** idealo.de sperrt jeden Zugriff mit 403, auch die Startseite. Der Parser liest
  JSON-LD und Microdata, die Fixture ist nachgebildet. Der Adapter meldet sich im Betrieb als blockiert.
- **Gebühren- und Versandwerte sind Schätzwerte** und im Feld `Notes` als solche markiert. Vor dem
  ersten echten Einkauf gegen die aktuellen Preislisten prüfen.
- **Die Gruppierung trennt gelegentlich zu fein.** Auf echten Daten entstanden zwei N64-Gruppen für
  dasselbe Spiel. Das Zusammenführen per Klick ist dafür da und wirkt dauerhaft; automatisch weiter zu
  verschmelzen würde Produkte vermengen, was teurer ist.
- **Auktions-Nachlauf ungetestet im Betrieb.** Die Logik ist unit-getestet, aber ohne einen Markt mit
  Auktionen (eBay, Hood) lief sie noch nie gegen echte Daten.
- **Keine Charts.** LiveCharts ist als Paket vorgesehen, die Gruppenansicht zeigt bisher Zahlen statt
  Histogramm, Boxplot und Zeitreihe. Die Daten dafür liefert `GetGroupChartsAsync` bereits.
- **Discovery ist ungetestet im Betrieb**, weil standardmäßig abgeschaltet.
- **Kein Umkreisfilter.** Standort und Postleitzahl werden erfasst, eine Umkreissuche für Abholung gibt
  es noch nicht.

## Nächste sinnvolle Schritte

1. Ein paar Tage beobachten lassen, damit Verschwundenmeldungen und damit Verkaufsdaten entstehen.
2. Gebührenprofile gegen die aktuellen Preislisten prüfen und korrigieren.
3. Charts in der Gruppenansicht ergänzen (Daten liegen bereit).
4. Umkreisfilter für Kleinanzeigen und willhaben.
5. Bei eBay-Zugangsdaten: Browse-API-Backend hinter denselben Adapter hängen — dann gibt es harte
   Verkaufsdaten und die Chancenliste füllt sich sofort.
