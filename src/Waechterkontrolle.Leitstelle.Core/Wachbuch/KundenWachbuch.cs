using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Waechterkontrolle.Leitstelle.Core.Ereignisse;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;
using Waechterkontrolle.Leitstelle.Core.Pdf;

namespace Waechterkontrolle.Leitstelle.Core.Wachbuch;

/// <summary>Ergebnis je erzeugtem Kunden-Wachbuch.</summary>
public sealed record WachbuchErgebnis(JsonObject Objekt, List<Ereignis> Ereignisse, byte[] Pdf, string Pfad);

/// <summary>
/// Kunden-Wachbuch als PDF aus den Einträgen der Streife-App:
/// je Objekt und Monat eine Datei mit Fotos; wichtige Meldungen erst nach internem Sichten.
/// </summary>
public static class KundenWachbuch
{
    private const double Mm = 72 / 25.4;

    public static string SafeName(string s) => Regex.Replace(s, @"[^\w.\- ]", "_").Trim() is { Length: > 0 } t ? t : "_";

    private static string TeilName(string oid, IReadOnlyDictionary<string, string>? namen) =>
        namen is not null && namen.TryGetValue(oid, out var n) && n.Length > 0 ? $"{oid} – {n}" : oid;

    /// <summary>Breite und Höhe eines JPEG aus dem SOF-Abschnitt; (0, 0) = nicht lesbar.</summary>
    public static (int W, int H) JpegMasse(byte[] d)
    {
        for (var i = 2; i + 9 < d.Length;)
        {
            if (d[i] != 0xFF) { i++; continue; }
            if (d[i + 1] is 0xC0 or 0xC1 or 0xC2) return (d[i + 7] * 256 + d[i + 8], d[i + 5] * 256 + d[i + 6]);
            if (d[i + 1] is 0xD8 or 0xD9) { i += 2; continue; }
            var l = d[i + 2] * 256 + d[i + 3];
            if (l <= 0) break;
            i += 2 + l;
        }
        return (0, 0);
    }

    private sealed record Bild(byte[] Jpeg, int B, int H, string Unter);

    /// <summary>
    /// Das Wachbuch als PDF (A4 quer). <paramref name="foto"/> liefert die Bytes eines Fotos (null = nicht vorhanden);
    /// <paramref name="verkleinern"/> verkleinert ein JPEG (Standard: unverändert). <paramref name="logoJpeg"/> optional.
    /// </summary>
    public static byte[] Pdf(JsonObject obj, IReadOnlyList<Ereignis> events, string label, IReadOnlyDictionary<string, string> crew,
        Func<Ereignis, string, byte[]?>? foto = null,
        IReadOnlyDictionary<string, string>? teileNamen = null, byte[]? logoJpeg = null, Func<byte[], byte[]>? verkleinern = null, string firma = "")
    {
        var oid = J.Text(obj, "id");
        var doc = new PdfDokument($"Wachbuch {J.Text(obj, "name")} {label}", quer: true) { FussLinks = PdfTabelle.Rein(firma.Length > 0 ? $"{firma} – Wachbuch {label}" : $"Wachbuch {label}") };
        var s = doc.Aktuell;
        var x0 = doc.Rand;

        // Kopf
        var y = 50.0;
        s.Text(x0, y, PdfTabelle.Rein($"Wachbuch {label}"), 18, true, "#1F3A5F"); y += 22;
        s.Text(x0, y, PdfTabelle.Rein($"Objekt {oid} – {J.Text(obj, "name")}"), 11, true); y += 15;
        s.Text(x0, y, PdfTabelle.Rein($"Adresse: {J.Text(obj, "adresse")}"), 10, true); y += 14;
        if (logoJpeg is not null && JpegMasse(logoJpeg) is { W: > 0 } m)
        {
            var sc = Math.Min(70 * Mm / m.W, 24 * Mm / m.H);
            s.Bild(logoJpeg, x0 + doc.Nutzbreite - m.W * sc, 36, m.W * sc, m.H * sc);
        }
        y = Math.Max(y, 36 + 24 * Mm) + 10;

        var breiten = new[] { 22 * Mm, 14 * Mm, 38 * Mm, 90 * Mm, 33 * Mm, 60 * Mm };
        string[] kopf = ["Datum", "Zeit", "Art", "Eintrag", "Mitarbeiter", "Fotos"];
        double X(int i) => x0 + breiten.Take(i).Sum();
        const double Sz = 9, Zh = 11, Pad = 3, Fuss = 40, Anfang = 50;
        var gesamt = breiten.Sum();

        void Kopfzeile()
        {
            s.Rechteck(x0, y, gesamt, Zh + 2 * Pad, "#1F3A5F");
            for (var i = 0; i < kopf.Length; i++) s.Text(X(i) + Pad, y + Pad + Sz, kopf[i], Sz, true, "#ffffff");
            y += Zh + 2 * Pad;
        }
        Kopfzeile();

        var fotoNr = 0;   // Fotos im ganzen Wachbuch durchnummeriert
        var n = 0;
        foreach (var g in Auswertung.KontrollGruppen(events).OrderBy(g => g[0].Ortszeit))   // je Kontrolle eine Zeile
        {
            var bilder = new List<Bild>();
            var e = g[0];
            var nummern = new Dictionary<Ereignis, List<int>>();
            foreach (var xe in g)
                foreach (var f in J.Liste(xe.Daten, "fotos"))
                {
                    var bytes = foto?.Invoke(xe, f);
                    if (bytes is null) continue;
                    try { if (verkleinern is not null) bytes = verkleinern(bytes); } catch (Exception ex) when (ex is InvalidOperationException or IOException) { /* Original behalten */ }
                    var mas = JpegMasse(bytes);
                    if (mas.W == 0) continue;
                    fotoNr++;
                    if (!nummern.TryGetValue(xe, out var l)) nummern[xe] = l = [];
                    l.Add(fotoNr);
                    bilder.Add(new Bild(bytes, mas.W, mas.H, $"Foto {fotoNr}" + (g.Count > 1 ? $" – {Auswertung.FotoBezug(xe)}" : "")));
                }
            string MitFoto(Ereignis xe, string t) => Auswertung.FotoHinweis(nummern.GetValueOrDefault(xe) ?? []) is { Length: > 0 } h ? $"{t} ({h})" : t;
            var text = g.Count == 1 ? MitFoto(e, Auswertung.Text(e)) : string.Join("\n", g.Select(xe => MitFoto(xe, $"{xe.Ortszeit:HH:mm} {Auswertung.Text(xe)}".Replace("\n", " – "))));
            var art = Auswertung.GruppenArt(g);
            if (e.Objekt.Length > 0 && e.Objekt != oid) art += $"\n({TeilName(e.Objekt, teileNamen)})";   // gemeinsames Wachbuch: welcher Teil
            var (datum, zeit) = (e.Ortszeit.ToString("dd.MM.yyyy"), e.Ortszeit.ToString("HH:mm"));
            var mitarbeiter = e["mitarbeiter"].Length > 0 ? e["mitarbeiter"] : crew.GetValueOrDefault(e.Einsatz) ?? "";

            // bis 2 Fotos untereinander (max. 55 x 50 mm), mehr Fotos zu zweit nebeneinander (max. 27 x 30 mm)
            var (bw, bh) = bilder.Count <= 2 ? (55 * Mm, 50 * Mm) : (27 * Mm, 30 * Mm);
            var spalten = breiten.Select((b, i) => i is 0 or 1 or 5 ? [] : s.Zeilen(PdfTabelle.Rein(i == 2 ? art : i == 3 ? text : mitarbeiter), b - 2 * Pad - 4, Sz, false)).ToList();
            double BildHoehe(Bild b) => b.H * Math.Min(bw / b.B, bh / b.H) + 9 + 4;
            var fotoHoehe = bilder.Count == 0 ? 0 : bilder.Count <= 2 ? bilder.Sum(BildHoehe)
                : Enumerable.Range(0, (bilder.Count + 1) / 2).Sum(r => bilder.Skip(r * 2).Take(2).Max(BildHoehe));
            var hoehe = Math.Max(Math.Max(1, spalten.Max(l => l.Count)) * Zh, fotoHoehe) + 2 * Pad;
            if (y + hoehe > doc.Hoehe - Fuss) { s = doc.NeueSeite(); y = Anfang; Kopfzeile(); }
            if (++n % 2 == 0) s.Rechteck(x0, y, gesamt, hoehe, "#F3F5F8");
            s.Text(X(0) + Pad, y + Pad + Sz, datum, Sz); s.Text(X(1) + Pad, y + Pad + Sz, zeit, Sz);
            for (var i = 2; i <= 4; i++)
                for (var k = 0; k < spalten[i].Count; k++) s.Text(X(i) + Pad, y + Pad + Sz + k * Zh, spalten[i][k], Sz);
            var fy = y + Pad;
            for (var i = 0; i < bilder.Count; i++)
            {
                var b = bilder[i];
                var sc = Math.Min(bw / b.B, bh / b.H);
                double fx, zy;
                if (bilder.Count <= 2) { fx = X(5) + Pad; zy = fy; }
                else { fx = X(5) + Pad + i % 2 * 29 * Mm; zy = y + Pad + Enumerable.Range(0, i / 2).Sum(r => bilder.Skip(r * 2).Take(2).Max(BildHoehe)); }
                s.Bild(b.Jpeg, fx, zy, b.B * sc, b.H * sc);
                s.Text(fx, zy + b.H * sc + 8, PdfTabelle.Rein(b.Unter), 7.5, false, "#444444");
                if (bilder.Count <= 2) fy += BildHoehe(b);
            }
            s.Linie(x0, y + hoehe, x0 + gesamt, y + hoehe, "#999999", 0.4);
            y += hoehe;
        }
        if (n == 0) s.Text(X(0) + Pad, y + Pad + Sz, "Keine Einträge in diesem Zeitraum.", Sz);
        var tmp = Path.Combine(Path.GetTempPath(), $"wb-{Guid.NewGuid():N}.pdf");
        try { doc.Speichern(tmp); return File.ReadAllBytes(tmp); }
        finally { File.Delete(tmp); }
    }

    /// <summary>
    /// Kunden-Wachbücher (PDF) für Monat <paramref name="jahr"/>/<paramref name="monat"/> erzeugen, lokal ablegen und – mit <paramref name="dav"/> – hochladen.
    /// <paramref name="nurGeaenderte"/>: ein PDF, das sich seit dem letzten Hochladen nicht geändert hat, überspringen. → Anzahl.
    /// </summary>
    public static int Erzeugen(Dav? dav, IReadOnlyList<JsonObject> objekte, IReadOnlyList<Ereignis> events, JsonObject? status, string cache, int jahr, int monat,
        string lokal, bool leereUeberspringen = true, List<WachbuchErgebnis>? ergebnis = null, IReadOnlyList<JsonObject>? basis = null,
        string firma = "", byte[]? logoJpeg = null, Func<byte[], byte[]>? verkleinern = null, bool nurGeaenderte = false)
    {
        var label = $"{jahr}-{monat:00}";
        var crew = Auswertung.CrewMap(events);
        var alle = basis ?? objekte;
        var namen = alle.ToDictionary(o => J.Text(o, "id"), o => J.Text(o, "name"));
        var n = 0;
        foreach (var o in objekte)
        {
            var id = J.Text(o, "id");
            if (Auswertung.WachbuchVon(o) != id && alle.Any(x => J.Text(x, "id") == Auswertung.WachbuchVon(o))) continue;   // schreibt ins Wachbuch eines anderen Objekts
            var evs = Auswertung.KundenEreignisse(events, id, jahr, monat, status, Auswertung.WachbuchTeile(alle, id));
            if (evs.Count == 0 && leereUeberspringen) continue;
            var ordner = SafeName(id);
            var pdf = Pdf(o, evs, label, crew, (e, f) => FotoLesen(cache, e, f), namen, logoJpeg, verkleinern, firma);
            var pfad = Path.Combine(lokal, ordner, label + ".pdf");
            ergebnis?.Add(new WachbuchErgebnis(o, evs, pdf, pfad));
            if (nurGeaenderte && File.Exists(pfad) && File.ReadAllBytes(pfad).AsSpan().SequenceEqual(pdf)) continue;
            dav?.Schreiben($"Wachbuecher/{ordner}/{label}.pdf", pdf, "application/pdf");
            Directory.CreateDirectory(Path.GetDirectoryName(pfad)!);   // erst nach dem Hochladen: sonst gälte ein Fehlversuch als erledigt
            File.WriteAllBytes(pfad, pdf);
            n++;
        }
        return n;
    }

    private static byte[]? FotoLesen(string cache, Ereignis e, string datei)
    {
        var p = Auswertung.FotoPfad(cache, e, datei);
        try { return File.Exists(p) ? File.ReadAllBytes(p) : null; }
        catch (IOException) { return null; }
    }

    /// <summary>
    /// Ereignisse holen, Wachbücher des laufenden Monats (in den ersten Tagen auch des Vormonats) neu erstellen und hochladen.
    /// </summary>
    public static int Auto(Dav dav, IReadOnlyList<JsonObject> objekte, JsonObject? status, string cache, DateOnly? heute = null,
        string firma = "", byte[]? logoJpeg = null, Func<byte[], byte[]>? verkleinern = null, bool nurGeaenderte = false)
    {
        var tag = heute ?? DateOnly.FromDateTime(DateTime.Today);
        EreignisSpeicher.Abholen(dav, cache);
        var events = EreignisSpeicher.Laden(cache);
        var monate = new List<(int, int)> { (tag.Year, tag.Month) };
        if (tag.Day <= 5) monate.Add(tag.Month == 1 ? (tag.Year - 1, 12) : (tag.Year, tag.Month - 1));
        var alle = objekte.Concat(Auswertung.UnbekannteObjekte(objekte, events)).ToList();
        var n = 0;
        foreach (var (j, m) in monate)
            n += Erzeugen(dav, alle, events, status, cache, j, m, Path.Combine(cache, "Wachbuecher"), firma: firma, logoJpeg: logoJpeg, verkleinern: verkleinern, nurGeaenderte: nurGeaenderte);
        return n;
    }
}
