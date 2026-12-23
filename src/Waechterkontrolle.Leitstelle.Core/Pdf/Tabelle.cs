namespace Waechterkontrolle.Leitstelle.Core.Pdf;

/// <summary>Tabellen mit Zeilenumbruch und Seitenumbruch auf einer <see cref="PdfDokument"/>-Seite.</summary>
public static class PdfTabelle
{
    public const double Mm = 72 / 25.4;

    /// <summary>Überschrift + Tabelle ab <paramref name="y"/>; neue Seite bei Bedarf (Kopf wird wiederholt). → neues y.</summary>
    public static double Zeichnen(PdfDokument doc, double y, string titel, string[] kopf, IReadOnlyList<string[]> zeilen, double[] breitenMm,
        string kopfFarbe = "#1F3A5F", double schrift = 8.5)
    {
        const double Pad = 3, Fuss = 40, Anfang = 50;
        var s = doc.Aktuell;
        double Zh() => schrift * 1.25;
        if (y + 40 > doc.Hoehe - Fuss) { s = doc.NeueSeite(); y = Anfang; }
        s.Text(doc.Rand, y + 12, titel, 12, true, "#1F3A5F");
        y += 20;
        var w = breitenMm.Select(b => b * Mm).ToArray();
        double X(int i) => doc.Rand + w.Take(i).Sum();

        void Kopfzeile()
        {
            s.Rechteck(doc.Rand, y, w.Sum(), Zh() + 2 * Pad, kopfFarbe);
            for (var i = 0; i < kopf.Length; i++) s.Text(X(i) + Pad, y + Pad + schrift, kopf[i], schrift, true, "#ffffff");
            y += Zh() + 2 * Pad;
        }
        Kopfzeile();
        var daten = zeilen.Count > 0 ? zeilen : [["(keine)", .. new string[kopf.Length - 1]]];
        var n = 0;
        foreach (var z in daten)
        {
            var spalten = Enumerable.Range(0, kopf.Length).Select(i => s.Zeilen(Rein(i < z.Length ? z[i] : ""), w[i] - 2 * Pad - 4, schrift, false)).ToList();
            var hoehe = Math.Max(1, spalten.Max(l => l.Count)) * Zh() + 2 * Pad;
            if (y + hoehe > doc.Hoehe - Fuss) { s = doc.NeueSeite(); y = Anfang; Kopfzeile(); }
            if (++n % 2 == 0) s.Rechteck(doc.Rand, y, w.Sum(), hoehe, "#f3f5f8");
            for (var i = 0; i < kopf.Length; i++)
                for (var k = 0; k < spalten[i].Count; k++) s.Text(X(i) + Pad, y + Pad + schrift + k * Zh(), spalten[i][k], schrift);
            s.Linie(doc.Rand, y + hoehe, doc.Rand + w.Sum(), y + hoehe, "#cfd6e0", 0.4);
            y += hoehe;
        }
        return y + 10;
    }

    /// <summary>Standardschrift kennt nur Windows-Latin-1: „→“ und „✓“ ersetzen.</summary>
    public static string Rein(string? t) => (t ?? "").Replace("→", "->").Replace("✓", "x");
}
