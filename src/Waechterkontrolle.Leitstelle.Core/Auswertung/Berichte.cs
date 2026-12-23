using System.Globalization;
using System.Text;
using Waechterkontrolle.Leitstelle.Core.Excel;
using Waechterkontrolle.Leitstelle.Core.Ereignisse;
using Waechterkontrolle.Leitstelle.Core.Pdf;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>Berichte zum Speichern: Zeiten als Excel, Ereignisse als CSV, Wochenauswertung als PDF.</summary>
public static class Berichte
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static readonly string[] ZeitKopf = ["Datum", "Fahrzeug", "Fahrer", "Beifahrer", "Objekt", "Name", "Beginn", "Ende", "Min. am Objekt", "geschätzt", "Fahrt davor (Min.)"];
    public static readonly string[] ZeitSummeKopf = ["Auswertung je", "Gruppe", "Besuche", "Ø Min. am Objekt", "davon geschätzt", "Fahrten", "Ø Min. Fahrt"];

    public static object?[] ZeitZeile(Besuch b) =>
        [b.Beginn.ToString("dd.MM.yyyy", Inv), b.Fahrzeug, b.Fahrer, b.Beifahrer, b.Objekt, b.ObjektName, b.Beginn.ToString("HH:mm", Inv), b.Ende.ToString("HH:mm", Inv),
         b.Minuten, b.Geschaetzt ? "ja" : "", b.FahrtMin is { } f ? f : ""];

    /// <summary>Excel mit Blatt „Zusammenfassung“ und „Besuche“.</summary>
    public static void ZeitenXlsx(IReadOnlyList<Besuch> besuche, string pfad)
    {
        var summe = new List<object?[]> { ZeitSummeKopf.Cast<object?>().ToArray() };
        foreach (var z in Zeiten.Zusammenfassen(besuche))
            summe.Add([z.Art, z.Gruppe, (long)z.Besuche, z.MinutenSchnitt, (long)z.Geschaetzt, (long)z.Fahrten, z.FahrtSchnitt is { } s ? s : ""]);
        var liste = new List<object?[]> { ZeitKopf.Cast<object?>().ToArray() };
        liste.AddRange(besuche.Select(ZeitZeile));
        static double[] B(string[] k) => [.. k.Select(x => (double)Math.Max(12, x.Length + 2))];
        Xlsx.Schreiben(pfad, [new Blatt("Zusammenfassung", summe, B(ZeitSummeKopf)), new Blatt("Besuche", liste, B(ZeitKopf))]);
    }

    /// <summary>Alle Ereignisse als CSV (Semikolon, UTF-8 mit BOM, CRLF).</summary>
    public static string EreignisCsv(IEnumerable<Ereignis> events)
    {
        static string F(string f) => f.IndexOfAny([';', '"', '\r', '\n']) >= 0 ? "\"" + f.Replace("\"", "\"\"") + "\"" : f;
        var sb = new StringBuilder("\uFEFF");
        void Zeile(IEnumerable<string> z) => sb.Append(string.Join(";", z.Select(F))).Append("\r\n");
        Zeile(["Datum", "Zeit", "Revier", "Objekt", "Objektname", "Art", "Eintrag", "Mitarbeiter", "Fahrzeug", "Fester Termin", "Wichtig", "Fotos"]);
        foreach (var e in events.OrderBy(e => e.Zeit))
            Zeile([e.Ortszeit.ToString("dd.MM.yyyy", Inv), e.Ortszeit.ToString("HH:mm", Inv), e["revier"], e.Objekt, e["objektName"], Auswertung.ArtText(e.Typ),
                   Auswertung.Text(e), e["mitarbeiter"], e["fahrzeug"], (e["termin"] + " " + e["terminStatus"]).Trim(), J.Haken(e.Daten, "wichtig") ? "ja" : "",
                   J.Liste(e.Daten, "fotos").Count.ToString(Inv)]);
        return sb.ToString();
    }

    /// <summary>Wochenauswertung als PDF (A4 quer).</summary>
    public static void WochePdf(Wochenergebnis w, DateOnly montag, string pfad)
    {
        var doc = new PdfDokument($"Wochenauswertung {montag:dd.MM.yyyy}", quer: true, produzent: Programm.Name) { FussLinks = "Wochenauswertung" };
        doc.Aktuell.Text(doc.Rand, 56, $"Wochenauswertung {montag:dd.MM.yyyy} – {montag.AddDays(6):dd.MM.yyyy}", 16, true, "#1F3A5F");
        var y = 74.0;
        string N(int x) => x.ToString(Inv);
        y = PdfTabelle.Zeichnen(doc, y, "Zusammenfassung je Fahrer",
            ["Fahrer", "Kontrollen", "Stopps geplant", "durchgeführt", "nicht durchgeführt (Grund)", "verpasst", "QR gescannt", "Pflicht-QR fehlt", "Alarmfahrten"],
            [.. w.Mitarbeiter.Select(p => new[] { p.Key, N(p.Value.Einsaetze), N(p.Value.Geplant), N(p.Value.Erledigt), N(p.Value.Nicht), N(p.Value.Verpasst), N(p.Value.Scans), N(p.Value.KpFehlt), N(p.Value.Alarm) })],
            [50, 22, 28, 28, 40, 22, 26, 32, 26]);
        y = PdfTabelle.Zeichnen(doc, y, "Verpasste Kontrollen (ohne Eintrag und ohne Grund)", ["Datum", "Tour", "Mitarbeiter", "Objekt", "Name", "Anzahl"],
            [.. w.Verpasst.Select(r => new[] { r.Tag, r.Tour, r.Crew, r.Objekt, r.Name, N(r.Fehlt) })], [24, 55, 55, 22, 80, 22]);
        y = PdfTabelle.Zeichnen(doc, y, "Kontrolle nicht durchgeführt – mit Grund", ["Datum", "Tour", "Mitarbeiter", "Objekt", "Name", "Grund"],
            [.. w.NichtDurchgefuehrt.Select(r => new[] { r.Tag, r.Tour, r.Crew, r.Objekt, r.Name, r.Text })], [24, 45, 45, 20, 55, 80]);
        y = PdfTabelle.Zeichnen(doc, y, "Pflicht-Kontrollpunkt nicht gescannt", ["Datum", "Tour", "Mitarbeiter", "Objekt", "Name", "KP", "Bezeichnung", "Kontrolle Nr."],
            [.. w.KpFehlt.Select(r => new[] { r.Tag, r.Tour, r.Crew, r.Objekt, r.Name, r.Kp, r.KpName, N(r.Besuch) })], [22, 40, 40, 18, 45, 28, 50, 20]);
        y = PdfTabelle.Zeichnen(doc, y, "Alarmfahrten", ["Datum", "Mitarbeiter", "Objekt", "Name", "Ablauf"],
            [.. w.Alarmfahrten.Select(r => new[] { r.Tag, r.Crew, r.Objekt, r.Name, r.Text })], [24, 50, 20, 55, 110]);
        PdfTabelle.Zeichnen(doc, y, "Feste Zeiten verpasst", ["Datum", "Tour", "Mitarbeiter", "Objekt", "Hinweis"],
            [.. w.Termine.Select(r => new[] { r.Tag, r.Tour, r.Crew, r.Objekt, r.Text })], [24, 50, 50, 20, 110]);
        doc.Speichern(pfad);
    }
}
