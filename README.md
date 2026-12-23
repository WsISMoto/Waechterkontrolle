<img src="docs/bilder/symbol.png" width="96" align="right" alt="Symbol der Wächterkontrolle">

# Wächterkontrolle

Wächterkontrollsystem für Wachdienste und Revierstreifen: Die Streife scannt mit dem Handy QR-Codes an den Kontrollpunkten, die Leitstelle plant am Windows-PC die Touren und wertet die Kontrollen aus. Der Austausch läuft über eine [Nextcloud](https://nextcloud.com/), selbst betrieben oder [bei einem Anbieter gemietet](#welche-cloud-geht).

*QR-code based guard tour system (Android app + Windows control centre) that syncs through a Nextcloud (self-hosted or rented). User interface and guide are in German.*

Das Projekt ist **mit Hilfe von KI und einem Wachdienst** entstanden.

| Programm | Läuft auf | Aufgabe |
|---|---|---|
| **Wächterkontrolle Streife** | Android 8 oder neuer | Tour fahren, QR-Codes scannen, Vorkommnisse mit Fotos melden |
| **Wächterkontrolle Leitstelle** | Windows 10/11 (64 Bit) | Kunden und Touren anlegen, QR-Aufkleber drucken, Kontrollen auswerten, Kunden informieren |

> **Für die Auswertung wird die Windows-Software benötigt.** Auch Kunden, Kontrollpunkte und Touren werden dort angelegt. Die App allein reicht nicht.

**[⬇ Beide Programme herunterladen](https://github.com/WsISMoto/Waechterkontrolle/releases/latest)**

![Wachbuch der Streife in der Leitstelle](docs/bilder/leitstelle-wachbuch.png)

| Tour in der App | Vorkommnis melden | Wachbuch für den Kunden (PDF) |
|---|---|---|
| <img src="docs/bilder/app-tour.png" width="220" alt="Tour in der App"> | <img src="docs/bilder/app-vorkommnis.png" width="220" alt="Vorkommnis in der App"> | <img src="docs/bilder/kunden-wachbuch.png" width="420" alt="Wachbuch als PDF"> |

Alle Namen und Adressen in den Bildern sind erfunden.

## Was es kann

- **Kunden & Objekte:** Adressen, Kontrollpunkte, feste Kontrollzeiten, Hinweise für die Streife, PDF-Unterlagen
- **Touren:** Reihenfolge der Objekte, Freigabe für einzelne Tage oder fester Wochenplan
- **App:** funktioniert auch ohne Empfang und sendet später nach; Fotos, Alarmfahrten, Durchsagen der Leitstelle
- **Auswertung:** verpasste Kontrollen, nicht gescannte Punkte, Zeiten am Objekt; Ausgabe als PDF und Excel
- **Kunden-Wachbuch:** je Kunde und Monat eine PDF-Datei, die sich in der Nextcloud automatisch aktualisiert; dazu Link und Mail an den Kunden

## Einrichten

Plant für die erste Einrichtung etwa eine Stunde ein. Ihr braucht eine Nextcloud mit **https**-Adresse (eigene oder gemietete, siehe unten), einen Windows-PC, ein Android-Handy und für Kundenmails die SMTP-Daten eures Mailanbieters.

### Welche Cloud geht?

Ihr müsst **keinen eigenen Server** betreiben.

| Cloud | Geht das? |
|---|---|
| Eigene Nextcloud | ja |
| Gemietete Nextcloud bei einem Hoster eurer Wahl | ja, wenn ihr dort App-Passwörter anlegen könnt |
| ownCloud 10 | sollte gehen, weil die Schnittstelle dieselbe ist; nicht getestet |
| Google Drive, OneDrive, Dropbox, iCloud, reine WebDAV-Speicher | nein, dafür müsste der Quellcode angepasst werden |

Wer eine andere Cloud anbinden möchte, findet den Zugriff in `src/Waechterkontrolle.Common/Nextcloud/WebDav.cs` (Leitstelle) und in der Klasse `Dav` in `app/src/main/java/de/waechterkontrolle/streife/App.kt` (App).

### 1. Nextcloud vorbereiten

1. In der Nextcloud einen eigenen Benutzer anlegen, z. B. `streife`. Benutzt nicht das Administratorkonto.
2. Als dieser Benutzer anmelden und **Einstellungen → Sicherheit** öffnen.
3. Unter „Geräte & Sitzungen“ für den PC und für jedes Handy ein eigenes **App-Passwort** erstellen und notieren.

Einen Ordner müsst ihr nicht anlegen. Das macht die Leitstelle beim ersten Speichern.

### 2. Leitstelle installieren

1. `Waechterkontrolle-Leitstelle-Setup-….exe` [herunterladen](https://github.com/WsISMoto/Waechterkontrolle/releases/latest) und starten. Das Setup ist nicht mit einem gekauften Zertifikat signiert. Windows zeigt deshalb „Der Computer wurde durch Windows geschützt“: **Weitere Informationen → Trotzdem ausführen**.
2. Beim ersten Start Nextcloud-Adresse, Benutzer und App-Passwort eintragen, dann **Testen & speichern**.
3. Die Frage nach der ersten Einrichtung mit **Ja** beantworten.
4. Unter **Einstellungen** eintragen: Mitarbeiter, Reviere (jedes Handy bekommt ein eigenes), Firmenname und Logo, ein Passwort für die App-Einstellungen und die SMTP-Daten.
5. **Speichern, testen & hochladen** klicken.

### 3. Kunden anlegen und QR-Aufkleber drucken

![Kunden und Objekte](docs/bilder/leitstelle-objekte.png)

1. **Kunden & Objekte → ＋ Neu**: Nummer, Name, Adresse, E-Mail des Kunden und Kontrollpunkte eintragen.
2. Objekt markieren und **QR → PDF (Etiketten 99×42)** wählen.
3. PDF auf Etiketten drucken und an den Kontrollpunkten anbringen. Auf den Etiketten steht aus Sicherheitsgründen nicht, zu welchem Punkt sie gehören. Das zeigt die Zuordnungsliste auf der letzten Seite.

Die QR-Codes sind verschlüsselt und passen nur zu eurer Einrichtung. Der Schlüssel steht in `config.json` in eurem Nextcloud-Ordner. **Geht er verloren, müssen alle Aufkleber neu gedruckt werden.** Schaltet deshalb unter Einstellungen die Datensicherung ein.

### 4. Tour planen und freigeben

![Touren planen](docs/bilder/leitstelle-touren.png)

1. **Touren → ＋ Neue Tour**, Namen eintragen und Objekte in Fahrreihenfolge hinzufügen.
2. **Speichern & veröffentlichen** klicken.
3. Entweder feste Wochentage ankreuzen oder die Tour mit **Touren freigeben …** für einen bestimmten Tag freigeben.

### 5. App auf dem Handy einrichten

1. `Waechterkontrolle-Streife-….apk` auf dem Handy [herunterladen](https://github.com/WsISMoto/Waechterkontrolle/releases/latest) und öffnen. Android fragt, ob der Browser Apps installieren darf: für diese Installation erlauben.
2. Nextcloud-Adresse, Benutzer, App-Passwort und denselben Ordner wie in der Leitstelle eintragen (Vorgabe: `Waechterkontrolle`).
3. Ein Revier wählen, das noch kein anderes Handy hat, und **Speichern**.
4. Kamera, Standort und Benachrichtigungen erlauben, wenn Android danach fragt.

### 6. Erste Kontrolle

1. In der App Fahrer und Tour wählen und **Kontrolle starten**.
2. Objekt antippen, **QR-Kontrollpunkt scannen**, bei Bedarf ein Vorkommnis eintragen.
3. Am Ende **Kontrolle beenden**.
4. In der Leitstelle erscheint alles unter **Wachbuch**, die Wochenübersicht unter **Auswertung**.

### 7. Kunden informieren

- **Einzelne Meldung:** Eintrag im Wachbuch markieren → **Mail an Kunden …**
- **Laufendes Wachbuch:** Objekt markieren → **Kunden-Link (Wachbuch) …**. Der Kunde bekommt einen Nur-Lese-Link auf seine Monats-PDFs. In der Nextcloud muss das Teilen per Link erlaubt sein. Jeder mit dem Link kann das Wachbuch lesen.
- **Automatik:** Solange die Leitstelle läuft, aktualisiert sie geänderte Wachbücher höchstens einmal pro Stunde und ab 8 Uhr einmal am Tag alle. Damit das auch bei geschlossenem Programm klappt, in den Einstellungen **Windows-Aufgabe 8:00 einrichten** wählen. Der PC muss dann eingeschaltet sein.

Wichtige Vorkommnisse erscheinen erst im Kunden-Wachbuch, nachdem die Leitstelle sie geprüft hat.

## Datenschutz

Ihr seid selbst für den Betrieb und die Daten verantwortlich. Das Programm speichert, wer wann an welchem Punkt war, bei Meldungen auch den Standort und Fotos. Überlange Aufenthalte an einem Objekt meldet es auf Wunsch der Leitstelle, ohne dass die App den Fahrer darauf hinweist. Klärt vor dem Einsatz mindestens:

- Information der Mitarbeiter und, falls vorhanden, Beteiligung des Betriebsrats
- Löschfristen und Zugriff auf die Nextcloud
- Vereinbarung mit den Kunden

Das ist keine Rechtsberatung. Geht ein Handy verloren, widerruft sofort sein App-Passwort in der Nextcloud.

## Selbst anpassen und bauen

Ihr dürft den Quellcode ändern und an euren Betrieb anpassen.

| Teil | Ordner | Technik |
|---|---|---|
| App | `app/` | Kotlin, Jetpack Compose |
| Leitstelle | `src/` | C#, .NET 10, WPF |
| Setup | `installer/` | Inno Setup 6 |

Benötigt werden das .NET SDK 10, Inno Setup 6, JDK 17 und das Android SDK 35. Danach in PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File .\bauen.ps1
```

Die fertigen Dateien liegen im Ordner `ausgabe`. Für eine eigene signierte App braucht ihr einen eigenen Schlüssel, siehe Kopf von `bauen.ps1`. Handys mit der App von hier müssen sie vor dem Wechsel auf eure Fassung einmal deinstallieren.

Zum gefahrlosen Ausprobieren nimmt die Leitstelle mit `--datenordner <Ordner>` einen anderen lokalen Datenordner.

## Lizenz

[MIT mit Commons Clause](LICENSE). Der Quellcode ist einsehbar, das Projekt ist aber wegen des Verkaufsverbots kein „Open Source“ im strengen Sinn.

- ✅ kostenlos nutzen, auch im eigenen Wachdienst
- ✅ ändern, anpassen und kostenlos weitergeben, mit Lizenzhinweis
- ❌ verkaufen, vermieten oder als bezahlten Dienst anbieten

Verbindlich ist der Text in [LICENSE](LICENSE). Verwendete Bibliotheken stehen in [DRITTLIZENZEN.md](DRITTLIZENZEN.md).

Die Software wird ohne Gewähr bereitgestellt. Es gibt keinen Anspruch auf Support. Fehler könnt ihr unter [Issues](https://github.com/WsISMoto/Waechterkontrolle/issues) melden. Schreibt dort bitte keine Kundendaten oder Passwörter hinein.
