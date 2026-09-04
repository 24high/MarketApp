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

## Noch offen
- §4 Gruppierungspipeline (Meilenstein 4)
- §5 Verkaufserkennung, Zensierung und Kaplan-Meier-Schätzer (Meilenstein 3)
- §6 Ausreißerfilterung per MAD und untere Preisleiter (Meilenstein 5)
- §7 Gebühren-, Steuer- und Margenmodell (Meilenstein 6)
- §8 Opportunity-Score (Meilenstein 7)
- §10 Cross-Market-Matching und Arbitrage-Matrix (Meilenstein 9)
