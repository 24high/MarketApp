# Marketwatch

Desktop-Anwendung zur Marktbeobachtung und Arbitrage-Analyse für deutschsprachige Online-Marktplätze.
Sie beobachtet Suchbegriffe über mehrere Märkte hinweg, zerlegt die Treffer automatisch in echte
Produktgruppen, schätzt Preisverteilung und Verkaufswahrscheinlichkeit und weist daraus Handelschancen
inklusive Gebühren, Steuern und erwarteter Verkaufsdauer aus.

Alles läuft lokal: keine Cloud, kein Server, keine Telemetrie. Die Datenbank liegt im
Anwendungsdatenverzeichnis des Nutzers.

## Was die Anwendung tut

1. **Beobachten** — jede Watch wird in ihrem eigenen Intervall auf den gewählten Marktplätzen gecrawlt.
2. **Gruppieren** — die Treffer werden in Produktgruppen zerlegt; ein Suchbegriff ist kein Produkt.
3. **Auswerten** — je Gruppe robuste Preisstatistik, Verkaufserkennung mit Zensierung und Kaplan-Meier.
4. **Rechnen** — Marge nach Gebühren, Versand und Umsatzsteuer in drei Steuermodi.
5. **Vorschlagen** — bewertete Handelschancen, Cross-Market-Arbitrage und optional Discovery.

Nicht enthalten und nicht geplant: automatisiertes Kaufen oder Bieten, Login in fremde Konten,
Umgehung von Bot-Schutz.

## Voraussetzungen
- **.NET 8 SDK** (8.0.4xx) zum Bauen. Die Version ist in `global.json` gepinnt; neuere SDKs auf dem
  Rechner werden bewusst ignoriert.
- Linux, macOS oder Windows. Für ein fertiges Paket braucht der Nutzer kein installiertes .NET.

## Von null auf lauffähig
```bash
git clone <repo> && cd MarketApp
dotnet tool restore          # dotnet-ef für Migrationen
dotnet restore
dotnet build --warnaserror
dotnet test
dotnet run --project src/Marketwatch.App
```

Beim ersten Start führt ein Assistent durch Steuermodus, Marktplätze, Zugangsdaten und Alarmschwellen.

## Auslieferung
```bash
./publish.sh linux-x64            # oder win-x64, osx-x64, osx-arm64
```
Erzeugt unter `publish/<rid>/` ein selbstenthaltendes Paket (eine ausführbare Datei, rund 48 MB).
Kein Trimming, weil EF Core und `System.Text.Json` hier über Reflexion arbeiten.

## Wo liegen die Daten?
| Zweck | Pfad |
|---|---|
| Datenbank | `<AppData>/Marketwatch/marketwatch.db` |
| Logdateien | `<AppData>/Marketwatch/logs/marketwatch-<datum>.log` |
| Eigene Einstellungen | `<AppData>/Marketwatch/appsettings.user.json` |
| Fensterlayout | `<AppData>/Marketwatch/ui-state.json` |
| Zugangsdaten | Schlüsselspeicher des Systems, sonst `<AppData>/Marketwatch/secrets.bin` |

`<AppData>` ist `%APPDATA%` unter Windows und `~/.config` unter Linux/macOS.
Die Datenbank wird nie ins Repository eingecheckt.

## Bedienung
- **Doppelklick oder Enter** auf ein Angebot öffnet es im Browser — in den Chancen, in der Angebotsliste
  einer Gruppe und in den Top-Chancen des Dashboards. Geöffnet werden ausschließlich `http`- und
  `https`-Links; alles andere wird abgelehnt und protokolliert.

## Automatische Aktualisierung
Die offene Seite lädt sich selbst neu, sobald ein Crawl etwas geändert hat — Dashboard, Chancen,
Gruppen und Angebotslisten. Die gewählte Zeile bleibt dabei erhalten, und die Statusleiste zeigt den
Zeitpunkt der letzten Aktualisierung. Abschaltbar unter **Einstellungen → Betrieb**.

## Betrieb
- Das Schließen des Fensters **beendet die Anwendung nicht**, sondern minimiert sie in den Infobereich;
  die Beobachtung läuft weiter. Beenden geht über das Tray-Menü.
- Die Statuszeile zeigt dauerhaft, wie viele Crawl-Aufträge offen sind und ob ein Adapter blockiert ist.
  Das ist wichtig: ein blockierter Adapter sieht in den Zahlen genauso aus wie ein leerer Markt.

## Zugangsdaten
API-Schlüssel liegen niemals im Repository und niemals im Klartext in einer Konfigurationsdatei. Sie
gehen über den plattformabhängigen Schlüsselspeicher (Windows DPAPI, macOS-Schlüsselbund, libsecret);
wo keiner verfügbar ist, in eine AES-GCM-verschlüsselte Datei mit Schlüsseldatei (Rechte 0600).

## Stand der Marktplätze
| Markt | Zustand |
|---|---|
| Kleinanzeigen | läuft (HTML) |
| Vinted | läuft (HTML, Käuferschutz als Zusatzkosten) |
| willhaben (AT) | läuft (strukturierte Daten) |
| Hood.de | läuft (POST-Suche, schema.org inklusive EAN) |
| eBay | **mit Zugangsdaten über die Browse API** — Auktionen mit Endzeit und Gebotszahl; ohne Zugangsdaten Rückfall auf die öffentlichen Seiten, die eBay mit 403 abweist |
| Amazon | über Keepa, benötigt einen kostenpflichtigen Schlüssel |
| refurbed | läuft (Trefferseite unter `/search/2/`, Neupreis als Obergrenze) |
| booklooker | läuft (Angebotsseiten mit Preis, Zustand und ISBN) |
| Etsy | offizielle API, **benötigt einen kostenlosen Anwendungsschlüssel** |
| Discogs | offizielle API, **benötigt ein Token**; liefert den günstigsten angebotenen Preis je Release |
| idealo | Adapter vorhanden, idealo.de sperrt jeden Zugriff mit 403 |
| Ricardo, Momox, Rakuten, Catawiki, Back Market | nicht möglich, siehe `docs/ENTSCHEIDUNGEN.md` |

### eBay-Zugang einrichten
1. Auf [developer.ebay.com](https://developer.ebay.com) kostenlos registrieren und einen
   Produktionsschlüssel („App-ID" / Client ID und Client Secret) erzeugen.
2. In der Anwendung unter **Einstellungen → Zugangsdaten** eintragen und **eBay-Verbindung testen**
   klicken; der Test holt sofort ein Token und meldet Erfolg oder den Fehler von eBay.
3. Die Schlüssel landen im Schlüsselspeicher des Systems, nie in einer Konfigurationsdatei.

Mit Zugang liefert eBay Auktionen mit echter Endzeit und Gebotszahl. Das ist die einzige Quelle in
dieser Anwendung, aus der sich ein Verkauf sicher ableiten lässt — auf allen anderen Märkten bleibt
„verschwunden" die beste verfügbare Näherung. Verkaufte Artikel selbst (Marketplace Insights API) sind
davon nicht abgedeckt; die muss eBay gesondert freischalten.

## Dokumentation
- `docs/METHODIK.md` — Gruppierung, Verkaufserkennung, Zensierung, Statistik, Marge, Score, Arbitrage
  mit Formeln und nachgerechneten Beispielen
- `docs/ENTSCHEIDUNGEN.md` — jede eigenständige Architekturentscheidung mit Begründung
- `docs/STATUS.md` — aktueller Stand, offene Punkte, bekannte Schwächen
