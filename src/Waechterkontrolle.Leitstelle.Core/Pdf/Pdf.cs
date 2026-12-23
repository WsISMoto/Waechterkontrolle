using System.Globalization;
using System.Text;

namespace Waechterkontrolle.Leitstelle.Core.Pdf;

/// <summary>
/// Kleiner PDF-Erzeuger (Helvetica, A4, Text, Linien, Flächen, JPEG-Bilder) ohne Fremdbibliothek.
/// Koordinaten werden von oben gezählt, damit sich Berichte einfach aufbauen lassen.
/// </summary>
public sealed class PdfDokument
{
    private readonly List<PdfSeite> _seiten = [];
    private readonly string _titel;
    private readonly string _produzent;

    public PdfDokument(string titel, bool quer = false, string produzent = Programm.Name)
    {
        _titel = titel;
        _produzent = produzent;
        Breite = quer ? 842 : 595;
        Hoehe = quer ? 595 : 842;
        Rand = quer ? 34 : 42;
        Aktuell = NeueSeite();
    }

    public double Breite { get; }
    public double Hoehe { get; }
    public double Rand { get; }
    public double Nutzbreite => Breite - 2 * Rand;
    public PdfSeite Aktuell { get; private set; }
    public string FussLinks { get; set; } = Programm.Name;
    public string FussRechts { get; set; } = "";

    public PdfSeite NeueSeite()
    {
        var s = new PdfSeite(this);
        _seiten.Add(s);
        Aktuell = s;
        return s;
    }

    public void Speichern(string pfad)
    {
        using var _ = PdfSeite.Invariant();
        for (var i = 0; i < _seiten.Count; i++)
        {
            var s = _seiten[i];
            s.Text(Rand, Hoehe - 18, FussLinks, 7.5, false, "#5b6573");
            s.TextRechts(Breite - Rand, Hoehe - 18, $"Seite {i + 1} von {_seiten.Count}" + (FussRechts.Length > 0 ? " · " + FussRechts : ""), 7.5, false, "#5b6573");
            s.Linie(Rand, Hoehe - 26, Breite - Rand, Hoehe - 26, "#dfe3e8", 0.4);
        }

        var objekte = new List<byte[]>();
        objekte.Add(Bytes("<< /Type /Catalog /Pages 2 0 R >>"));
        objekte.Add(Bytes("<< /Type /Pages /Kids [] /Count 0 >>"));
        objekte.Add(Bytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"));
        objekte.Add(Bytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"));

        var seitenNummern = new List<int>();
        foreach (var s in _seiten)
        {
            var nr = objekte.Count + 1;
            seitenNummern.Add(nr);
            var contentNr = nr + 1;
            objekte.Add(Bytes($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Breite:0.##} {Hoehe:0.##}] " +
                              $"/Resources << /Font << /F1 3 0 R /F2 4 0 R >> /XObject << {s.XObjects} >> >> " +
                              $"/Contents {contentNr} 0 R >>"));
            objekte.Add(StreamBytes(Bytes(s.Inhalt()), ""));
            foreach (var (name, jpeg) in s.Bilder)
            {
                var bildNr = objekte.Count + 1;
                objekte.Add(StreamBytes(Bytes(""), $"/Type /XObject /Subtype /Image /Width {jpeg.Breite} " +
                                                  $"/Height {jpeg.Hoehe} /ColorSpace /DeviceRGB /BitsPerComponent 8 " +
                                                  $"/Filter /DCTDecode", jpeg.Daten));
                s.BildNummern[name] = bildNr;
            }
        }

        var kids = string.Join(" ", seitenNummern.Select(n => $"{n} 0 R"));
        objekte[1] = Bytes($"<< /Type /Pages /Kids [{kids}] /Count {seitenNummern.Count} >>");
        // Ressourcen der Seiten mit den endgültigen Bildnummern neu schreiben
        for (var i = 0; i < _seiten.Count; i++)
        {
            var s = _seiten[i];
            var nr = seitenNummern[i];
            var xo = string.Join(" ", s.BildNummern.Select(p => $"/{p.Key} {p.Value} 0 R"));
            objekte[nr - 1] = Bytes($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Breite:0.##} {Hoehe:0.##}] " +
                                    $"/Resources << /Font << /F1 3 0 R /F2 4 0 R >> /XObject << {xo} >> >> " +
                                    $"/Contents {nr + 1} 0 R >>");
        }

        using var fs = new FileStream(pfad, FileMode.Create, FileAccess.Write);
        using var w = new BinaryWriter(fs, Encoding.Latin1);
        w.Write(Bytes("%PDF-1.4\n%âãÏÓ\n"));
        var offsets = new List<long> { 0 };
        for (var i = 0; i < objekte.Count; i++)
        {
            offsets.Add(fs.Position);
            w.Write(Bytes($"{i + 1} 0 obj\n"));
            w.Write(objekte[i]);
            w.Write(Bytes("\nendobj\n"));
        }
        var xref = fs.Position;
        w.Write(Bytes($"xref\n0 {objekte.Count + 1}\n0000000000 65535 f \n"));
        for (var i = 1; i <= objekte.Count; i++)
            w.Write(Bytes($"{offsets[i]:0000000000} 00000 n \n"));
        w.Write(Bytes($"trailer\n<< /Size {objekte.Count + 1} /Root 1 0 R /Info << /Title ({PdfSeite.Kodiere(_titel)}) " +
                      $"/Producer ({PdfSeite.Kodiere(_produzent)}) >> >>\nstartxref\n{xref}\n%%EOF\n"));
    }

    private static byte[] Bytes(string s) => Encoding.Latin1.GetBytes(s);

    private static byte[] StreamBytes(byte[] inhalt, string zusatz, byte[]? roh = null)
    {
        var daten = roh ?? inhalt;
        var kopf = $"<< /Length {daten.Length} {zusatz} >>\nstream\n";
        var ende = "\nendstream";
        var liste = new List<byte>();
        liste.AddRange(Bytes(kopf));
        liste.AddRange(daten);
        liste.AddRange(Bytes(ende));
        return liste.ToArray();
    }

    internal sealed record Jpeg(byte[] Daten, int Breite, int Hoehe);
}

/// <summary>Eine Seite mit Zeichenbefehlen.</summary>
public sealed class PdfSeite
{
    private readonly PdfDokument _doc;
    private readonly List<string> _ops = [];
    internal readonly List<(string Name, PdfDokument.Jpeg Bild)> Bilder = [];
    internal readonly Dictionary<string, int> BildNummern = [];
    private int _bildZaehler;

    internal PdfSeite(PdfDokument doc)
    {
        _doc = doc;
        Y = doc.Rand;
    }

    public double Y { get; set; }

    internal string XObjects => string.Join(" ", Bilder.Select(b => $"/{b.Name} {Bilder.Count} 0 R"));

    internal string Inhalt() => string.Join("\n", _ops);

    /// <summary>Zahlen im PDF immer mit Punkt, auch auf deutsch eingestellten PCs.</summary>
    public static IDisposable Invariant()
    {
        var alt = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        return new Zurueck(alt);
    }

    private sealed class Zurueck(System.Globalization.CultureInfo alt) : IDisposable
    {
        public void Dispose() => System.Globalization.CultureInfo.CurrentCulture = alt;
    }

    public static string Kodiere(string? text)
    {
        var sb = new StringBuilder();
        foreach (var c in text ?? "")
        {
            switch (c)
            {
                case '(' or ')' or '\\': sb.Append('\\').Append(c); break;
                case '€': sb.Append('\u0080'); break;
                case '‚': sb.Append('\u0082'); break;
                case '„': sb.Append('\u0093'); break;
                case '“': sb.Append('\u0094'); break;
                case '–': sb.Append('\u0096'); break;
                case '—': sb.Append('\u0097'); break;
                case '…': sb.Append('\u0085'); break;
                case '\n' or '\r': sb.Append(' '); break;
                default:
                    sb.Append(c <= 255 ? c : '?');
                    break;
            }
        }
        return sb.ToString();
    }

    private static string Farbe(string hex)
    {
        hex = hex.TrimStart('#');
        var r = Convert.ToInt32(hex[..2], 16) / 255.0;
        var g = Convert.ToInt32(hex.Substring(2, 2), 16) / 255.0;
        var b = Convert.ToInt32(hex.Substring(4, 2), 16) / 255.0;
        return $"{r:0.###} {g:0.###} {b:0.###}";
    }

    public double TextBreite(string text, double groesse = 9, bool fett = false)
    {
        var summe = 0.0;
        foreach (var c in text)
        {
            summe += c switch
            {
                ' ' => 0.278,
                'i' or 'l' or 'I' or '.' or ',' or ':' or ';' or '\'' => 0.28,
                'm' or 'M' or 'W' or 'w' => 0.86,
                >= 'A' and <= 'Z' => 0.70,
                >= '0' and <= '9' => 0.556,
                _ => 0.53,
            };
        }
        return summe * groesse * (fett ? 1.05 : 1.0);
    }

    public void Text(double x, double y, string text, double groesse = 9, bool fett = false, string farbe = "#1c1c1c")
    {
        using var _ = Invariant();
        if (string.IsNullOrEmpty(text)) return;
        var zeilen = text.Replace("\r", "").Split('\n');
        for (var i = 0; i < zeilen.Length; i++)
            _ops.Add($"BT /{(fett ? "F2" : "F1")} {groesse:0.##} Tf {Farbe(farbe)} rg " +
                     $"1 0 0 1 {x:0.##} {_doc.Hoehe - y - i * groesse * 1.25:0.##} Tm ({Kodiere(zeilen[i])}) Tj ET");
    }

    public void TextRechts(double xrechts, double y, string text, double groesse = 9, bool fett = false,
        string farbe = "#1c1c1c") => Text(xrechts - TextBreite(text, groesse, fett), y, text, groesse, fett, farbe);

    public void Linie(double x1, double y1, double x2, double y2, string farbe = "#dfe3e8", double staerke = 0.5)
    {
        using var _ = Invariant();
        _ops.Add($"{Farbe(farbe)} RG {staerke:0.##} w {x1:0.##} {_doc.Hoehe - y1:0.##} m " +
                 $"{x2:0.##} {_doc.Hoehe - y2:0.##} l S");
    }

    public void Rechteck(double x, double y, double breite, double hoehe, string? fuell = null,
        string? rand = null, double staerke = 0.5)
    {
        using var _ = Invariant();
        if (fuell is not null)
            _ops.Add($"{Farbe(fuell)} rg {x:0.##} {_doc.Hoehe - y - hoehe:0.##} {breite:0.##} {hoehe:0.##} re f");
        if (rand is not null)
            _ops.Add($"{Farbe(rand)} RG {staerke:0.##} w {x:0.##} {_doc.Hoehe - y - hoehe:0.##} " +
                     $"{breite:0.##} {hoehe:0.##} re S");
    }

    /// <summary>Bild aus JPEG-Daten (wird als DCTDecode eingebettet).</summary>
    public void Bild(byte[] jpeg, double x, double y, double breite, double hoehe)
    {
        using var _ = Invariant();
        var (w, h) = JpegMasse(jpeg);
        if (w <= 0 || h <= 0) return;
        var name = "Im" + (++_bildZaehler);
        Bilder.Add((name, new PdfDokument.Jpeg(jpeg, w, h)));
        _ops.Add($"q {breite:0.##} 0 0 {hoehe:0.##} {x:0.##} {_doc.Hoehe - y - hoehe:0.##} cm /{name} Do Q");
    }

    private static (int, int) JpegMasse(byte[] daten)
    {
        for (var i = 2; i + 9 < daten.Length;)
        {
            if (daten[i] != 0xFF) { i++; continue; }
            var marker = daten[i + 1];
            if (marker is 0xC0 or 0xC1 or 0xC2)
            {
                var h = daten[i + 5] * 256 + daten[i + 6];
                var w = daten[i + 7] * 256 + daten[i + 8];
                return (w, h);
            }
            if (marker is 0xD8 or 0xD9) { i += 2; continue; }
            var laenge = daten[i + 2] * 256 + daten[i + 3];
            if (laenge <= 0) break;
            i += 2 + laenge;
        }
        return (0, 0);
    }

    public List<string> Zeilen(string? text, double breite, double groesse, bool fett)
    {
        var liste = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return liste;
        foreach (var absatz in text.Replace("\r", "").Split('\n'))
        {
            var zeile = "";
            foreach (var wort in absatz.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var neu = zeile.Length == 0 ? wort : zeile + " " + wort;
                if (TextBreite(neu, groesse, fett) <= breite || zeile.Length == 0)
                {
                    zeile = neu;
                }
                else
                {
                    liste.Add(zeile);
                    zeile = wort;
                }
            }
            liste.Add(zeile);
        }
        return liste;
    }

    /// <summary>Umbruch mit fester Breite; setzt Y hinter den Text.</summary>
    public void Absatz(string text, double x, double breite, double groesse = 9, bool fett = false,
        string farbe = "#1c1c1c", double zeilenhoehe = 0)
    {
        var zh = zeilenhoehe > 0 ? zeilenhoehe : groesse * 1.25;
        foreach (var z in Zeilen(text, breite, groesse, fett))
        {
            Text(x, Y + groesse, z, groesse, fett, farbe);
            Y += zh;
        }
    }
}
