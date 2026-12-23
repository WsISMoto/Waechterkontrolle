using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Pdf;
using Waechterkontrolle.Leitstelle.Core.Qr;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>QR-Aufkleber der Kontrollpunkte als Bild, PNG-Ordner und A4-PDF.</summary>
public static class QrExport
{
    public sealed record Aufkleber(string Objekt, string Kp, BitmapSource Bild, string ObjektName, string KpName);

    public static List<Aufkleber> Erzeugen(IEnumerable<JsonObject> objekte, string schluessel, string firma, string? logoPfad, bool quer = false, double mmB = 105, double mmH = 70, Func<JsonObject, JsonObject, bool>? auswahl = null)
    {
        var aus = new List<Aufkleber>();
        foreach (var o in objekte)
            foreach (var kp in J.ObjektListe(o["kontrollpunkte"]))
            {
                if (auswahl is not null && !auswahl(o, kp)) continue;
                var payload = QrInhalt.Verschluesseln(schluessel, J.Text(o, "id"), J.Text(kp, "id"), J.Text(kp, "standort"));
                // bewusst keine Objektdaten auf dem Aufkleber: er hängt öffentlich
                string[] zeilen = ["Kontrollpunkt", firma];
                aus.Add(new Aufkleber(J.Text(o, "id"), J.Text(kp, "id"), quer ? BildQuer(payload, zeilen, logoPfad, mmB, mmH) : Bild(payload, zeilen, logoPfad), J.Text(o, "name"), J.Text(kp, "name")));
            }
        return aus;
    }

    private static FormattedText Text(string t, double groesse, bool fett) => new(t, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, fett ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), groesse, Brushes.Black, 1.0);

    /// <summary>Logo (falls vorhanden), Code, Beschriftung – erste Zeile groß und fett, zu lange Zeilen werden kleiner.</summary>
    public static BitmapSource Bild(string payload, string[] zeilen, string? logoPfad)
    {
        var m = QrMatrix.Erzeugen(payload);
        const int box = 12, rand = 4;
        var qr = (m.Length + 2 * rand) * box;
        var breite = Math.Max(qr, 640);
        var logo = LogoLaden(logoPfad);
        double lh = 0, lw = 0;
        if (logo is not null)
        {
            var f = Math.Min((breite - 80) / logo.PixelWidth, 150.0 / logo.PixelHeight);
            lw = logo.PixelWidth * f;
            lh = logo.PixelHeight * f;
        }
        var zeilenInfo = new List<(FormattedText T, double H)>();
        var n = 0;
        foreach (var z in zeilen.Where(z => z.Length > 0))
        {
            var groesse = n == 0 ? 42.0 : 24.0;
            var t = Text(z, groesse, n == 0);
            while (groesse > 12 && t.Width > breite - 40) { groesse -= 1.5; t = Text(z, groesse, n == 0); }
            zeilenInfo.Add((t, groesse * 1.3 * 1.33));
            n++;
        }
        var oben = logo is not null ? lh + 40 : 0;
        var hoehe = (int)Math.Ceiling(oben + qr + zeilenInfo.Sum(z => z.H) + 24);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, breite, hoehe));
            if (logo is not null) dc.DrawImage(logo, new Rect((breite - lw) / 2, 30, lw, lh));
            var x0 = (breite - qr) / 2.0;
            for (var y = 0; y < m.Length; y++)
                for (var x = 0; x < m[y].Length; x++)
                    if (m[y][x]) dc.DrawRectangle(Brushes.Black, null, new Rect(x0 + (x + rand) * box, oben + (y + rand) * box, box, box));
            var yy = oben + qr - 10;   // der weiße Rand des Codes reicht als Abstand
            foreach (var (t, h) in zeilenInfo)
            {
                dc.DrawText(t, new Point((breite - t.Width) / 2, yy));
                yy += h;
            }
        }
        var rtb = new RenderTargetBitmap(breite, hoehe, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    private static BitmapImage? LogoLaden(string? logoPfad)
    {
        if (logoPfad is null) return null;
        try
        {
            var logo = new BitmapImage();
            logo.BeginInit();
            logo.CacheOption = BitmapCacheOption.OnLoad;
            logo.UriSource = new Uri(logoPfad);
            logo.EndInit();
            logo.Freeze();
            return logo;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or UriFormatException)
        {
            return null;   // kaputtes Logo: Aufkleber trotzdem erzeugen
        }
    }

    /// <summary>Querformat 3:2 (1260×840 px = 105×70 mm bei 12 px/mm): Code links, Logo und Beschriftung rechts, 5 mm Rand (Laserdrucker druckt nicht bis zur Kante).</summary>
    public static BitmapSource BildQuer(string payload, string[] zeilen, string? logoPfad, double mmB = 105, double mmH = 70)
    {
        int B = (int)Math.Round(mmB * 12), H = (int)Math.Round(mmH * 12);
        var k = H / 840.0;   // Schrift und Logo wachsen/schrumpfen mit der Etikettenhöhe
        var rand = H >= 720 ? 60 : 40;
        var qrSeite = H - 2 * rand;
        var spalteX = rand + qrSeite + (int)(24 * k);
        var spalteB = B - rand - spalteX;
        var m = QrMatrix.Erzeugen(payload);
        const int stille = 3;
        var box = Math.Max(1, qrSeite / (m.Length + 2 * stille));
        var qr = (m.Length + 2 * stille) * box;
        var logo = LogoLaden(logoPfad);
        double lw = 0, lh = 0;
        if (logo is not null)
        {
            var f = Math.Min((double)spalteB / logo.PixelWidth, 260.0 * k / logo.PixelHeight);
            lw = logo.PixelWidth * f;
            lh = logo.PixelHeight * f;
        }
        var texte = new List<(FormattedText T, double H)>();
        var n = 0;
        foreach (var z in zeilen.Where(z => z.Length > 0))
        {
            var groesse = (n == 0 ? 90.0 : 62.0) * k;
            var t = Text(z, groesse, n == 0);
            while (groesse > 9 && t.Width > spalteB) { groesse -= 1.5; t = Text(z, groesse, n == 0); }
            texte.Add((t, groesse * 1.45));
            n++;
        }
        var inhalt = (logo is not null ? lh + 40 * k : 0) + texte.Sum(t => t.H);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, B, H));
            var qx = rand;
            var qy = (H - qr) / 2.0;
            for (var y = 0; y < m.Length; y++)
                for (var x = 0; x < m[y].Length; x++)
                    if (m[y][x]) dc.DrawRectangle(Brushes.Black, null, new Rect(qx + (x + stille) * box, qy + (y + stille) * box, box, box));
            var yy = (H - inhalt) / 2.0;
            var mitte = spalteX + spalteB / 2.0;
            if (logo is not null) { dc.DrawImage(logo, new Rect(mitte - lw / 2, yy, lw, lh)); yy += lh + 40 * k; }
            foreach (var (t, h) in texte)
            {
                dc.DrawText(t, new Point(mitte - t.Width / 2, yy));
                yy += h;
            }
        }
        var rtb = new RenderTargetBitmap(B, H, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    private static byte[] Kodiert(BitmapEncoder enc, BitmapSource b)
    {
        enc.Frames.Add(BitmapFrame.Create(b));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    public static byte[] Png(BitmapSource b) => Kodiert(new PngBitmapEncoder(), b);

    public static byte[] Jpeg(BitmapSource b) => Kodiert(new JpegBitmapEncoder { QualityLevel = 92 }, b);

    public static void PngOrdner(IEnumerable<Aufkleber> items, string ordner)
    {
        Directory.CreateDirectory(ordner);
        foreach (var it in items)
            File.WriteAllBytes(Path.Combine(ordner, $"QR_{KundenWachbuch_SafeName(it.Objekt)}_{KundenWachbuch_SafeName(it.Kp)}.png"), Png(it.Bild));
    }

    private static string KundenWachbuch_SafeName(string s) => Core.Wachbuch.KundenWachbuch.SafeName(s);

    /// <summary>A4-Seiten mit je Spalten × Zeilen Aufklebern, danach die Zuordnungsliste (nur intern).</summary>
    public static void Pdf(IReadOnlyList<Aufkleber> items, string pfad, int spalten = 2, int zeilen = 3, bool etiketten = false, double mmB = 105, double mmH = 70, int leerAmAnfang = 0)
    {
        if (items.Count == 0) throw new PlanerFehler("Keine Kontrollpunkte vorhanden");
        var doc = new PdfDokument("Kontrollpunkte QR");
        doc.FussLinks = "QR-Aufkleber";
        const double rand = 36;
        // Etiketten 105×70 mm, 2×4 je A4: Raster füllt die Breite, oben/unten bleibt gleich viel frei, kein Rahmen
        const double mm = 72 / 25.4;
        var zb = etiketten ? mmB * mm : (doc.Breite - 2 * rand) / spalten;
        var zh = etiketten ? mmH * mm : (doc.Hoehe - 2 * rand - 20) / zeilen;
        var x0 = etiketten ? (doc.Breite - spalten * zb) / 2 : rand;
        var y0 = etiketten ? (doc.Hoehe - zeilen * zh) / 2 : rand;
        var proSeite = spalten * zeilen;
        // Angebrochener Bogen: die ersten Plätze bleiben leer (schon beklebt), gezählt wird zeilenweise von links oben
        leerAmAnfang = Math.Clamp(leerAmAnfang, 0, proSeite - 1);
        var zuordnung = new List<(int Seite, int Pos, Aufkleber It)>();
        for (var start = -leerAmAnfang; start < items.Count; start += proSeite)
        {
            var seite = start == -leerAmAnfang ? doc.Aktuell : doc.NeueSeite();
            for (var n = Math.Max(0, -start); n < Math.Min(proSeite, items.Count - start); n++)
            {
                var it = items[start + n];
                var x = x0 + n % spalten * zb;
                var y = y0 + n / spalten * zh;
                if (!etiketten) seite.Rechteck(x, y, zb, zh, null, "#bbbbbb", 0.5);
                var f = etiketten ? Math.Min(zb / it.Bild.PixelWidth, zh / it.Bild.PixelHeight) : Math.Min((zb - 20) / it.Bild.PixelWidth, (zh - 20) / it.Bild.PixelHeight);
                var w = it.Bild.PixelWidth * f;
                var h = it.Bild.PixelHeight * f;
                seite.Bild(Jpeg(it.Bild), x + (zb - w) / 2, y + (zh - h) / 2, w, h);
                zuordnung.Add(((start + leerAmAnfang) / proSeite + 1, n + 1, it));
            }
        }
        const int proListe = 48;
        for (var start = 0; start < zuordnung.Count; start += proListe)
        {
            var s = doc.NeueSeite();
            s.Text(rand, rand, "Zuordnung der QR-Codes – nur intern, nicht an Kunden weitergeben", 12, true);
            var y = rand + 30;
            s.Text(rand, y, "Seite/Pos.", 9, true, "#555555");
            s.Text(rand + 70, y, "Objekt", 9, true, "#555555");
            s.Text(rand + 300, y, "Kontrollpunkt", 9, true, "#555555");
            y += 16;
            foreach (var (seite, pos, it) in zuordnung.Skip(start).Take(proListe))
            {
                s.Text(rand, y, $"{seite}/{pos}", 9);
                s.Text(rand + 70, y, Kurz($"{it.Objekt} {it.ObjektName}", 40), 9);
                s.Text(rand + 300, y, Kurz($"{it.Kp} {it.KpName}", 40), 9);
                y += 14;
            }
        }
        doc.Speichern(pfad);
    }

    private static string Kurz(string t, int n) => t.Length > n ? t[..n] : t;
}
