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

## Verkaufserkennung und Zensierung (Meilenstein 3)

**Die Regeln im Klartext** (`OutcomeRules`, vollständig unit-getestet):

| Situation | Ergebnis | Konfidenz | Begründung |
|---|---|---|---|
| Marktplatz meldet den Verkauf (eBay „Verkauft") | verkauft | hoch | direkte Aussage der Quelle |
| Identisches Angebot taucht mit neuer ID auf | Vorgänger unverkauft | mittel | Wiedereinstellung nach erfolgloser Auktion |
| Auktion verschwindet deutlich vor Endzeit | verkauft | mittel | Sofortkauf gezogen — oder vom Verkäufer beendet |
| Auktion endet mit Geboten | verkauft | mittel | ein verdeckter Mindestpreis kann trotzdem verfehlt sein |
| Auktion endet ohne Gebote | unverkauft | hoch | eindeutig |
| Auktion endet, Gebotszahl unbekannt | unbekannt | niedrig | wird nicht geraten |
| Inserat ohne Endzeit verschwindet | verkauft | mittel | Verkauf und Löschung sind von außen nicht unterscheidbar |
| Inserat ohne Endzeit läuft noch | aktiv (rechtszensiert) | hoch | „läuft noch" ist **nicht** „nicht verkauft" |
| Seit über 30 Tagen nicht gesehen, nie als verschwunden bestätigt | unbekannt | niedrig | die Suche deckt es vermutlich nicht mehr ab |

Ein Angebot, das wieder auftaucht, verliert seine Verschwundenmarkierung und einen allein daraus
abgeleiteten Verkaufsstatus — sichtbar heißt verfügbar.

**Ein unvollständiger Crawl darf nichts über Verschwundenes aussagen.** Nur ein Lauf, der bis zum Ende
durchlief und nicht blockiert wurde (`crawl_runs.was_complete`), löst die Verschwundenprüfung aus. Ohne
diese Regel würde eine Sperre oder ein Layoutwechsel schlagartig hunderte Angebote „verkaufen".

**Kaplan-Meier statt naiver Quote.** Die Verkaufsgeschwindigkeit wird über die Standzeiten geschätzt.
Für jedes Ereigniszeitpunkt t gilt

```
S(t) = ∏  (1 − d_i / n_i)      d_i = Verkäufe zum Zeitpunkt t_i,  n_i = noch im Risiko
      t_i ≤ t
```

Zensierte Beobachtungen (Angebot läuft noch) verlassen die Risikomenge, ohne einen Sprung zu erzeugen.
Die naive Quote „verkauft / alle" zählt sie dagegen als Misserfolg und unterschätzt die
Verkaufswahrscheinlichkeit systematisch — und zwar umso stärker, je frischer die Daten sind.

*Nachgerechnetes Beispiel* (steht so als Test): Sechs Angebote, verkauft nach 2, 3, 5 und 9 Tagen, noch
laufend nach 4 und 7 Tagen.

| t | im Risiko | Verkäufe | S(t) |
|---|---|---|---|
| 2 | 6 | 1 | 5/6 = 0,833 |
| 3 | 5 | 1 | 0,667 |
| 4 | — | zensiert | 0,667 |
| 5 | 3 | 1 | 0,444 |
| 7 | — | zensiert | 0,444 |
| 9 | 1 | 1 | 0,000 |

Median-Verkaufsdauer = 5 Tage (erster Zeitpunkt mit S ≤ 0,5).

**Sell-Through über den Beobachtungshorizont hinaus wird nicht angegeben.** Wer nur eine Woche
beobachtet hat, kann über 30 Tage nichts sagen; die Funktion liefert dann `null` statt einer zu
niedrigen Zahl.

## Gruppierung (Meilenstein 4)

Ein Suchbegriff ist kein Produkt. Die Pipeline zerlegt die Treffer einer Watch in Produktgruppen; alle
Statistiken, Margen und Arbitragezeilen beziehen sich danach auf diese Gruppen.

**Reihenfolge der Signale** — Identifier schlägt Titel, Titel schlägt Preis, und **Preis darf nur
trennen, nie zusammenführen**. Zwei Angebote, die sich im Preis einig sind, aber nicht im Produkt, sind
der klassische Weg zu einem selbstbewussten falschen Referenzpreis.

1. **Zubehör und Konvolute raus.** Kabel, Hüllen, Leerkartons, Ersatzteile und Sammelposten kommen in
   eigene Gruppen mit `is_noise = true` und sind aus jeder Statistik ausgeschlossen.
2. **Identifier.** Gleiche EAN/ASIN/ISBN/MPN heißt gleiches Produkt, unabhängig vom Titel.
3. **Normalisierung.** Kleinschreibung, Umlaut-Transliteration, Sonderzeichen weg, Marktplatz-Rauschen
   („neu", „ovp", „blitzversand", „verkaufe") entfernt. Wörter, die den Artikel selbst verändern
   („defekt", „konvolut", „nur hülle"), bleiben stehen.
4. **Entity-Extraktion** über die Regeldatei `default-grouping-rules.json`: Marke, Plattform, Franchise,
   Edition, Kapazität. Die Regeln sind Daten, keine Logik — eine neue Plattform kostet keine Codezeile.
5. **Clustering** in Blöcken gleicher Plattform und Franchise, Leader-Verfahren plus Merge-Durchlauf.
   Bewusst deterministisch: gleiche Eingabe muss immer dieselben Gruppen ergeben, sonst brechen alle
   Zeitreihen.

**Ähnlichkeit** = 0,25 · Trigramm-Dice + 0,55 · gewichtete Token-Überlappung + 0,20 · Attributübereinstimmung.

Die Gewichtung der Tokens ist der entscheidende Punkt. Ohne sie sind „Super Mario Odyssey Nintendo
Switch" und „Mario Kart 8 Deluxe Nintendo Switch" zu 78 % ähnlich — drei von vier Wörtern sind gleich.
Deshalb:

- **Inverse Dokumenthäufigkeit** über alle Treffer der Watch: `idf(t) = ln(N / df(t)) + 1`. „nintendo"
  und „switch" stehen in fast jedem Treffer und identifizieren nichts; „odyssey" und „kart" schon.
- **Signaturwort:** das seltenste Token eines Titels ist normalerweise der Produktname. Trägt jede Seite
  ein solches Wort, das die andere überhaupt nicht hat, wird die Ähnlichkeit auf 0,45 gedeckelt — unter
  die Cluster-Schwelle, egal wie ähnlich der Rest klingt.
- **Deskriptoren** („cib", „modul", „pal", „ovp", Farben) zählen für die Ähnlichkeit mit, taugen aber nie
  als Signaturwort. Sonst wären „Zelda Ocarina CIB" und „Zelda Ocarina Modul" zwei verschiedene Spiele.
- **Plattformkonflikt setzt die Ähnlichkeit auf 0.** Dasselbe Spiel für N64 und für Switch sind
  verschiedene Produkte mit verschiedenen Preisen, wie ähnlich die Titel auch gelesen werden.

**Abnahme:** Aus 66 realistischen „nintendo"-Titeln entstehen unter anderem Mario Odyssey (9),
Mario Kart 8 Deluxe (8), Switch-OLED-Konsolen (7), Zelda Ocarina of Time N64 (7), Zelda Breath of the
Wild (6), N64-Konsolen (4) sowie getrennte Zubehör- und Konvolut-Gruppen. Das steht als Test fest.

**Stabilität und Nutzerkorrektur.** Neue Treffer werden zuerst gegen die Regeln bestätigter Gruppen und
dann gegen die Zentroide bestehender automatischer Gruppen gematcht (Kosinus ≥ 0,55); erst was nirgends
passt, gründet eine neue Gruppe. Jede Nutzeraktion — umbenennen, zusammenführen, aufteilen, verschieben,
als Rauschen markieren — setzt `confirmed_by_user`, und ab da fasst der Automatismus die Gruppe nicht
mehr an. Eine Korrektur, die beim nächsten Crawl überschrieben wird, wäre schlimmer als keine.

**Qualitätsmaße je Gruppe:** Größe, Kohäsion (mittlere Ähnlichkeit innerhalb der Gruppe),
Variationskoeffizient des Preises und ein Split-Vorschlag, wenn die Preise zwei klar getrennte Niveaus
bilden (größte relative Lücke, beide Seiten mindestens drei Angebote, Medianverhältnis ≥ 3).

## Preisstatistik (Meilenstein 5)

Berechnet je `watch_group` × Marktplatz (einzeln und marktübergreifend) × Zustand × Zeitfenster
(24 h / 7 d / 30 d / 90 d) × Stichprobenart (aktiv / verkauft) × mit oder ohne Versand.

**Ausreißerbereinigung per MAD.** Die Standardabweichung wird von genau den Ausreißern verzerrt, die sie
finden soll. Verwendet wird deshalb die mittlere absolute Abweichung vom Median:

```
MAD = median(|x_i − median(x)|)
Ausreißer, wenn |x_i − median(x)| > 3 · 1,4826 · MAD
```

Der Faktor 1,4826 macht die MAD unter Normalverteilung mit einer Standardabweichung vergleichbar.
Zwei Rückfallebenen: ist die MAD null (mehr als die Hälfte der Angebote hat denselben Preis), greift der
1,5-fache Interquartilsabstand; ist auch der null, bleibt nur noch die Regel „alles jenseits des
Zehnfachen des Medians gehört nicht dazu".

*Warum das zählt:* elf Spiele um 40 € plus eine falsch einsortierte Konsole zu 300 € ergeben einen
Mittelwert von 61 € — mehr als jedes reale Angebot. Nach der Filterung liegt er wieder bei 43 €.

**Kennzahlen:** Mittelwert, Median, **getrimmter Mittelwert** (10 % je Seite, die Hauptkennzahl),
Standardabweichung, Perzentile p05/p10/p25/p75/p90/p95 und die **untere Preisleiter**: Minimum,
Mittelwert und Median des untersten Quartils sowie der untersten 10 %. Letztere beschreibt den
realistischen Einkaufskorridor — der Median beschreibt, was man beim Verkauf erwarten darf.

Perzentile werden linear zwischen den Ordnungsstatistiken interpoliert.

**Unter fünf Angeboten wird nichts gespeichert.** Kein Median, keine Rate, keine Zeile. Eine fehlende
Zeile ist ehrlich; ein Median aus drei Angeboten lädt zu genau der falschen Kaufentscheidung ein.

**Mit Versand heißt: Versand bekannt.** Für die Variante „inklusive Versand" zählen nur Angebote, deren
Versandkosten der Marktplatz tatsächlich nennt. Unbekannte Versandkosten als null zu behandeln würde die
Effektivpreise auf allen Märkten systematisch zu niedrig ausweisen, die keine Versandkosten ausweisen.

**Tagessnapshot.** Pro Tag und Kombination existiert genau eine Zeile (Eindeutigkeitsindex); ein
erneuter Lauf am selben Tag aktualisiert sie, statt die Zeitreihe zu verdoppeln.

## Gebühren, Steuern und Marge (Meilenstein 6)

```
Einkaufskosten = Kaufpreis + Versand_ein
Bruttoerlös    = Verkaufspreis + Versanderstattung
Erlös_netto    = Bruttoerlös − Provision − Zahlungsgebühr − Fixgebühr
                 − Versand_aus − Verpackung − Umsatzsteuer − Retourenerwartung
Gewinn         = Erlös_netto − Einkaufskosten
Marge_%        = Gewinn / Verkaufspreis · 100      (Primärkennzahl)
ROI_%          = Gewinn / Einkaufskosten · 100     (Sekundärkennzahl)
```

Die Provision wird auf den Bruttoerlös gerechnet, weil die Marktplätze sie auf den Gesamtbetrag
erheben, den der Käufer zahlt. Die **Marge** bezieht sich dagegen bewusst auf den Verkaufspreis ohne
Versanderstattung: durchgereichtes Porto ist kein Verdienst am Artikel.

### Die drei Steuermodi an einem Beispiel

Einkauf 40,00 € (Abholung), Verkauf 100,00 € plus 5,00 € Versanderstattung, 11 % Provision,
0,35 € Fixgebühr, 5,49 € Paket, 0,60 € Verpackung, keine Retouren.

| Posten | § 19 Kleinunternehmer | § 25a Differenz | Regelbesteuerung |
|---|---:|---:|---:|
| Bruttoerlös | 105,00 | 105,00 | 105,00 |
| Provision (11 %) | −11,55 | −11,55 | −11,55 |
| Fixgebühr | −0,35 | −0,35 | −0,35 |
| Versand + Verpackung | −6,09 | −6,09 | −6,09 |
| Umsatzsteuer | 0,00 | −10,38 | −16,76 |
| **Nettoerlös** | **87,01** | **76,63** | **70,25** |
| Einkauf | −40,00 | −40,00 | −40,00 |
| **Gewinn** | **47,01** | **36,63** | **30,25** |
| Marge | 47,0 % | 36,6 % | 30,3 % |
| ROI | 117,5 % | 91,6 % | 75,6 % |

- **§ 19 UStG:** keine Umsatzsteuer, kein Vorsteuerabzug.
- **§ 25a UStG (Differenzbesteuerung):** Steuer nur auf die Differenz, hier 65,00 € × 19/119 = 10,38 €.
  Verkauft man unter Einkaufspreis, fällt keine Steuer an — und es gibt auch keine Erstattung.
  Ein Vorsteuerabzug auf den Einkauf ist ausgeschlossen; das ist der Preis für die Differenzbesteuerung.
- **Regelbesteuerung:** 19/119 des gesamten Bruttoerlöses, hier 16,76 €. Beim Ankauf von Privat gibt es
  keine Vorsteuer zum Abziehen — genau deshalb ist dieser Modus im Gebrauchtwarenhandel so teuer.

Zwischen dem günstigsten und dem teuersten Modus liegen bei diesem Geschäft **16,8 Prozentpunkte
Marge**. Der Modus ist damit keine Formalie, sondern die zweitgrößte Stellschraube nach dem Einkaufspreis.

**Retourenerwartung.** Kommt ein Verkauf zurück, werden Erlös und Provision erstattet, aber Versand,
Verpackung und Fixgebühr sind weg. Der Erwartungswert ist deshalb
`Retourenquote × (Versand_aus + Verpackung + Fixgebühr)`.

**Versandschätzung.** Ist das Gewicht unbekannt, wird mit 1000 g gerechnet und der günstigste Tarif des
hinterlegten Versanddienstleisters genommen, der dieses Gewicht trägt. Bewusst eher zu schwer geschätzt:
ein zu niedriger Versandansatz macht aus einem Verlust einen scheinbaren Gewinn.

## Opportunity-Score (Meilenstein 7)

Für jedes aktive Angebot in einer echten Produktgruppe: Referenzpreis bestimmen, Marge rechnen,
bewerten.

**Referenzpreis** ist der **Sold-Median derselben Gruppe im selben Zustand** im besten Zielmarkt.
Nie der Mittelwert aktiver Angebote (das ist die Preisvorstellung der Verkäufer), nie eine
Watch-Gesamtstatistik (die ist per Definition heterogen). Gibt es für die Gruppe keine Verkaufsdaten,
entsteht **keine** Chance — lieber keine Aussage als eine erfundene.

**Score 0–100**, gewichtete Summe mit Sättigung:

| Komponente | Punkte | Volle Punkte bei |
|---|---:|---|
| Marge in % | 35 | 40 % vom Verkaufspreis |
| Absoluter Gewinn | 25 | 30 € je Stück |
| Liquidität | 20 | 60 % Sell-Through in 30 Tagen |
| Datenlage | 12 | 30 verkaufte Vergleichsangebote, enge Streuung, sicheres Matching |
| Frische | 8 | gerade eingestellt (linear über 3 Tage) |

Anschließend Maluspunkte: hohe Preisstreuung in der Referenzgruppe (×0,8), unbekannter Zustand (×0,9),
sperriger Artikel (×0,95).

Warum diese Mischung: Die Marge allein stellt 60 % auf ein Drei-Euro-Kabel über 35 % auf eine
200-Euro-Konsole — deshalb zählt der absolute Gewinn eigenständig. Und 40 % Marge, die ein halbes Jahr
im Regal stehen, sind weniger wert als 20 % in zwei Wochen — deshalb die Liquidität. Fehlen
Verkaufsdaten für die Liquidität, gibt es die halbe Punktzahl: das Geschäft ist damit nicht disqualifiziert,
aber eben auch nicht bestätigt.

Ein Geschäft ohne Gewinn bekommt 0 Punkte, unabhängig von allem anderen.

**Konservative Grundannahme:** der Versand geht zu unseren Lasten (`AssumeBuyerPaysShipping = false`).
Anzunehmen, der Käufer zahle ihn, lässt jede Marge besser aussehen, als sie ist.

**Alarme** greifen pro Watch mit eigener Marge- und Gewinnschwelle; Kanäle sind Desktop, E-Mail,
Telegram und Discord. Ein fehlschlagender Kanal wird protokolliert und übersprungen — ein Alarm, der
Telegram nicht erreicht, muss trotzdem auf dem Desktop ankommen.

## Cross-Market-Arbitrage (Meilenstein 9)

**Für jedes Produkt eine Matrix aller Marktpaare.** Je Marktplatz und Zustand entsteht eine Momentaufnahme:

- **Einkaufsseite:** Median des günstigsten Viertels der *aktiven* Angebote. Der Gesamtmedian würde einen
  Einkauf beschreiben, den niemand tätigt.
- **Verkaufsseite:** Sold-Median des Zielmarkts. Ohne Verkaufsdaten entsteht dort keine Zeile.
- **Gebühren:** immer die des Marktes, auf dem verkauft wird.

**Zustands-Arbitrage.** Gepaart werden nur gleiche oder benachbarte Zustandsstufen. Bei einem Schritt
Abstand wird der Verkaufspreis um 20 % (konfigurierbar) reduziert — wer auf Kleinanzeigen „gebraucht"
kauft und gegen eine „wie neu"-Referenz rechnet, unterstellt sonst, dass sich der Artikel von selbst
aufwertet. Zwei Stufen Abstand werden gar nicht erst gepaart. Ein unbekannter Zustand zählt als ein
Schritt Unsicherheit.

**Kauf und Verkauf auf demselben Markt** sind ausdrücklich enthalten: ein Angebot unter dem Sold-Median
seines eigenen Marktplatzes ist ein reales Geschäft.

**Sortierung nach Kapitalumschlag.** Neben Gewinn und Marge steht `Gewinn / Einkauf / Median-Verkaufsdauer`
zur Verfügung — Gewinn je gebundenem Euro und Tag. Wenn Kapital und nicht Gelegenheit die knappe
Ressource ist, ist das die entscheidende Kennzahl: 40 % in sechs Monaten verlieren gegen 15 % in zwei Wochen.

**Produktabgleich über Suchen hinweg.** Gruppen leben je Watch; dasselbe Produkt kann über zwei
verschiedene Suchen beobachtet werden. Der Matcher vergleicht die Zentroide (Kosinus) und prüft die
Preisniveaus (höchstens Faktor 3 auseinander):

| Konfidenz | Verhalten |
|---|---|
| ≥ 0,85 | automatisch verknüpft, Statistiken werden zusammengeführt |
| 0,60 – 0,85 | dem Nutzer zur Bestätigung vorgelegt |
| < 0,60 | verworfen |

Die Asymmetrie ist Absicht: eine übersehene Verknüpfung kostet eine Arbitrage-Zeile, eine falsche führt
zwei Produkte zu einem Referenzpreis zusammen und macht jede darauf gebaute Marge zur Fiktion.

## Discovery (Meilenstein 10)

Das Discovery-Modul sucht Angebote, nach denen niemand gesucht hat. Es ist per Default **abgeschaltet**,
weil jede Strategie Anfragen auf Märkten kostet, die drosseln.

**Strategien**, einzeln zuschaltbar:

1. **Kategorie-Sweeps** über breite Begriffe („konvolut", „haushaltsauflösung", „nachlass"), sortiert
   nach „neu eingestellt".
2. **Preisanomalie:** liegt der Effektivpreis mindestens 30 % unter dem Sold-Median der Gruppe, der das
   Angebot am ähnlichsten ist, ist es ein Kandidat.
3. **Identifier-Match:** EAN/ASIN/ISBN im Angebot werden direkt gegen bekannte Produkte abgeglichen —
   der zuverlässigste Pfad.
4. **Signalwörter:** „Nachlass", „muss weg", „keine Ahnung was das wert ist". Für sich genommen schwach —
   jemand kann „Nachlass" über einen korrekt bepreisten Artikel schreiben — und nur zusammen mit einem
   tatsächlich niedrigen Preis aussagekräftig.
5. **Preissturz:** Senkung um mindestens 20 % innerhalb von 14 Tagen laut `listing_price_history`.
6. **Auto-Promotion:** häufen sich Funde in einem Suchraum, schlägt die App eine reguläre Watch vor.

**Referenz aus lokalen Daten, nicht aus einer Live-Abfrage je Angebot.** Der Auftrag sieht vor, jedes
gefundene Angebot gegen seine eigene Titel-Nachbarschaft zu prüfen. Umgesetzt ist das gegen die bereits
gespeicherten Gruppenstatistiken statt über eine frische Suche pro Treffer: eine Referenzabfrage je
Angebot würde das Anfragevolumen um zwei Größenordnungen erhöhen und die Adapter zuverlässig in die
Sperre treiben — was mehr Daten kostet, als die etwas ältere Referenz an Genauigkeit einbüßt.

**Discovery-Funde sind strikt getrennt** und tragen eine gedeckelte Konfidenz. Ihre Gruppenzuordnung ist
eine Schlussfolgerung, keine beobachtete Tatsache. Das Feedback des Nutzers wirkt zurück: „Produkt falsch
gematcht" löst die Zuordnung und schreibt das unterscheidende Wort als Ausschluss in die Gruppenregeln.

## Lebensdauer einer Chance (Nachtrag)

Eine Chance ist nur so lange eine, wie das Angebot dahinter kaufbar ist. Der Zustand einer Chance folgt
deshalb dem Zustand ihres Angebots:

| Angebot | Chance | Verhalten |
|---|---|---|
| aktiv, Marge positiv | offen | wird bei jedem Lauf neu berechnet |
| aktiv, Marge nicht mehr positiv | entfällt | die Zeile wird entfernt |
| verkauft, verschwunden oder unbekannt | **abgelaufen** | bleibt gespeichert, verschwindet aus der Liste |
| Angebot taucht wieder auf | wieder offen | Wiedereinstellungen sind reale Gelegenheiten |
| vom Nutzer gemerkt, gekauft oder verkauft | unverändert | das Verschwinden ist dann der erwartete Verlauf |

**Warum das nötig war:** Die Auswertung ging ausschließlich über *aktive* Angebote. Ein Angebot, das
verkauft wurde, kam nie wieder in die Schleife — seine Chance blieb damit für immer offen. Im Betrieb
waren das **68 von 142** angezeigten Chancen: Angebote, die es längst nicht mehr gab, mit Gewinn, Marge
und Score, als könnte man sie noch kaufen.

Abgelaufene Chancen werden nicht gelöscht. Sie bleiben für den Realitätsabgleich erhalten — die Frage,
wie oft eine prognostizierte Marge tatsächlich zu holen gewesen wäre, lässt sich sonst nie beantworten.
