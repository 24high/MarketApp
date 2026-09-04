# Methodik

Dieses Dokument beschreibt die Rechenwege, auf denen jede angezeigte Zahl beruht. Es wird mit den
Meilensteinen gefüllt, in denen der jeweilige Rechenweg entsteht; jeder Abschnitt enthält die Formel
und ein von Hand nachgerechnetes Beispiel, das genau so als Test hinterlegt ist.

## Grundregeln
- **Preise** sind ganzzahlige Centbeträge. Gleitkommazahlen kommen in der Preiskette nicht vor;
  Rundung findet ausschließlich an definierten Stellen der Margenrechnung statt.
- **Statistische Einheit** ist immer die `watch_group` (eine Produktgruppe innerhalb eines
  Suchbegriffs), niemals die Watch selbst. Der Median über „Nintendo" beschreibt kein reales Produkt.
- **Verkauft ≠ inseriert.** Der Median der verkauften Angebote ist der Referenzpreis; der Median der
  aktiven Angebote ist die Preisvorstellung der Verkäufer und wird getrennt ausgewiesen.
- **Fallzahl und Konfidenz** stehen an jeder Kennzahl. Unter `n = 5` wird keine Statistik angezeigt,
  sondern „unzureichende Datenlage".

## Datenmodell (Meilenstein 1)

**Geld.** Beträge liegen als ganzzahlige Cent in der Datenbank, zusammen mit der Währung der Zeile.
Im Code entsteht daraus der Wertetyp `Money`, der Addition, Subtraktion und Prozentrechnung kapselt und
bei gemischten Währungen wirft, statt still eine falsche Zahl zu liefern. Gerundet wird kaufmännisch
(halbe Cent von der Null weg), wie auf einer deutschen Rechnung.

**Prozentsätze.** Provision, Zahlungsgebühr, Retourenquote, Umsatzsteuer, Marge und ROI liegen als
Basispunkte vor: 1 Einheit = 0,01 %. Damit ist jede Sortierung und jeder Schwellwertvergleich exakt.

**Effektivpreis.** `Preis + Versand`, sofern der Versand bekannt ist. Nur dieser Wert ist über
Marktplätze hinweg vergleichbar; ein fehlender Versandwert bedeutet „unbekannt", nicht „kostenlos", und
wird deshalb als `null` geführt und nicht als 0.

**Beobachtungsdauer und Zensierung.** `ObservedDuration` eines Listings ist die Zeit zwischen erstem
und letztem Beobachten beziehungsweise dem Verschwinden. Solange ein Angebot noch läuft, ist dieser
Wert eine untere Schranke der wahren Verkaufsdauer (rechtszensiert) und darf nicht als Verkaufsdauer
gezählt werden — die Auswertung dazu folgt in Meilenstein 3.

**Statistische Einheit in der Datenbank.** `price_stats` trägt genau eine Bezugsebene je Zeile
(`watch_group_id`, `product_id` oder `watch_id`) und zusätzlich Marktplatz, Zustand, Zeitfenster,
Stichprobenart (`Active`/`Sold`) und ob Versand enthalten ist. Verkaufte und aktive Preise stehen damit
in getrennten Zeilen und können gar nicht erst vermischt werden. Ein Eindeutigkeitsindex je Tag
verhindert Doppelungen der Zeitreihe.

## Noch offen
- §4 Gruppierungspipeline (Meilenstein 4)
- §5 Verkaufserkennung, Zensierung und Kaplan-Meier-Schätzer (Meilenstein 3)
- §6 Ausreißerfilterung per MAD und untere Preisleiter (Meilenstein 5)
- §7 Gebühren-, Steuer- und Margenmodell (Meilenstein 6)
- §8 Opportunity-Score (Meilenstein 7)
- §10 Cross-Market-Matching und Arbitrage-Matrix (Meilenstein 9)
