using System.Globalization;
using System.Text.Json.Nodes;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>
/// Tagesplan der Objekte: nur Anzeige und Soll-Berechnung. Gepflegt wird er im Leitstellen-Programm
/// (objekte.json → „plan“); hier wird er gelesen und – über den Tagesplan-Editor – auch geschrieben.
/// </summary>
public static partial class Tagesplan
{
    /// <summary>Arten eines Tagesplan-Eintrags in der Reihenfolge der Oberfläche.</summary>
    public static readonly (string K, string Text)[] Arten =
        [("K", "Kontrolle"), ("zu", "Kontrolle (Verschluss)"), ("auf", "Aufschluss"), ("W", "Wachkraft vor Ort")];

    public static string ArtText(string? art) =>
        Arten.FirstOrDefault(a => a.K == art).Text ?? art ?? "";

    /// <summary>Datum aus „TT.MM.JJJJ“ oder „JJJJ-MM-TT“; null bei leerem Text, Ausnahme bei Unsinn.</summary>
    public static DateTime? Datum(string? t)
    {
        t = (t ?? "").Trim();
        if (t.Length == 0) return null;
        if (DateTime.TryParseExact(t, ["dd.MM.yyyy", "yyyy-MM-dd"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var d))
            return d.Date;
        throw new FormatException($"Ungültiges Datum: '{t}'");
    }

    /// <summary>Datum als „TT.MM.JJJJ“; unlesbare Angaben bleiben stehen.</summary>
    public static string DatumText(string? t)
    {
        try
        {
            var d = Datum(t);
            return d is null ? (t ?? "").Trim() : d.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return (t ?? "").Trim();
        }
    }

    /// <summary>„Mo,Mi,Fr-So“ → „Mo,Mi,Fr-So“ (aufeinanderfolgende Tage zusammengefasst).</summary>
    public static string TageKurz(IEnumerable<string>? tage)
    {
        var idx = (tage ?? [])
            .Select(t => Array.IndexOf(PlanerKonstanten.Tage, t))
            .Where(i => i >= 0)
            .Distinct()
            .OrderBy(i => i)
            .ToList();
        var teile = new List<string>();
        var i = 0;
        while (i < idx.Count)
        {
            var j = i;
            while (j + 1 < idx.Count && idx[j + 1] == idx[j] + 1) j++;
            var t = PlanerKonstanten.Tage[idx[i]];
            if (j - i >= 2) t += "-" + PlanerKonstanten.Tage[idx[j]];
            else if (j > i) t += "," + PlanerKonstanten.Tage[idx[j]];
            teile.Add(t);
            i = j + 1;
        }
        return string.Join(",", teile);
    }

    /// <summary>„Jan-Mär“ bzw. „“ (= ganzjährig).</summary>
    public static string MonateKurz(IEnumerable<int>? monate)
    {
        var ms = (monate ?? []).Where(m => m is >= 1 and <= 12).Distinct().OrderBy(m => m).ToList();
        if (ms.Count == 0 || ms.Count == 12) return "";
        foreach (var start in ms)
        {
            var n = ms.Count;
            if (Enumerable.Range(0, n).All(k => ms.Contains(((start - 1 + k) % 12) + 1)))
                return n > 1
                    ? $"{PlanerKonstanten.Monate[start - 1]}-{PlanerKonstanten.Monate[(start - 2 + n) % 12]}"
                    : PlanerKonstanten.Monate[start - 1];
        }
        return string.Join(",", ms.Select(m => PlanerKonstanten.Monate[m - 1]));
    }

    /// <summary>Die Einträge eines Objekts (nur echte Objekte).</summary>
    public static List<JsonObject> Plan(JsonObject? o)
    {
        var liste = new List<JsonObject>();
        if (J.Array(o, "plan") is not { } arr) return liste;
        foreach (var x in arr) if (x is JsonObject e) liste.Add(e);
        return liste;
    }

    /// <summary>Ein Eintrag als Zeile: „3x K Mo-So · zu 29.11.2026“.</summary>
    public static string Zeile(JsonObject e, bool mitText = true)
    {
        var teile = new List<string>();
        var n = J.Zahl(e, "anzahl", 1);
        var max = J.Zahl(e, "max", 0);
        var art = J.Text(e, "art") is { Length: > 0 } a ? a : "K";
        if (max != 0 || n != 1 || art == "K") teile.Add(max != 0 ? $"{n}-{max}x" : $"{n}x");
        teile.Add(art);

        var zeit = J.Text(e, "zeit");
        if (zeit.Length > 0) teile.Add(zeit + (J.Text(e, "bis") is { Length: > 0 } bis ? "-" + bis : ""));

        var datum = J.Text(e, "datum");
        var tage = J.Liste(e, "tage");
        if (datum.Length > 0) teile.Add(DatumText(datum));
        else if (tage.Count > 0) teile.Add(TageKurz(tage));

        if (J.Haken(e, "feiertag")) teile.Add("+Feiertag");
        if (J.Text(e, "je") == "Woche") teile.Add("pro Woche");
        if (J.Text(e, "saison") is { Length: > 0 } saison)
            teile.Add(saison == "sommer" ? "Sommerzeit" : "Winterzeit");
        var monate = J.Zahlen(e, "monate");
        if (monate.Count > 0) teile.Add(MonateKurz(monate));

        var s = string.Join(" ", teile);
        return s + (mitText && J.Text(e, "text") is { Length: > 0 } txt ? " - " + txt : "");
    }

    /// <summary>Ein Eintrag in Worten für den Tagesplan-Editor: (Was, Wie oft, Wann, Uhrzeit, Zeitraum, Hinweis).</summary>
    public static (string Was, string Oft, string Wann, string Zeit, string Raum, string Hinweis) Beschreibung(JsonObject e)
    {
        var was = ArtText(J.Text(e, "art"));
        var n = J.Zahl(e, "anzahl", 1);
        var mx = J.Zahl(e, "max", 0);
        var oft = (mx != 0 ? $"{n}–{mx}×" : $"{n}×") + (J.Text(e, "je") == "Woche" ? " pro Woche" : " am Tag");
        if (J.Text(e, "art") != "K" && n == 1 && mx == 0 && J.Text(e, "je") != "Woche") oft = "einmal";

        string wann;
        var datum = J.Text(e, "datum");
        if (datum.Length > 0)
        {
            wann = "nur am " + DatumText(datum);
        }
        else
        {
            var tage = J.Liste(e, "tage");
            wann = tage.Count == 0 || tage.Count == 7
                ? "täglich"
                : TageKurz(tage).Replace("-", " bis ").Replace(",", ", ");
        }
        if (J.Haken(e, "feiertag")) wann += " + Feiertage";

        var zeit = J.Text(e, "zeit");
        if (J.Text(e, "bis") is { Length: > 0 } bisZeit) zeit += " bis " + bisZeit;

        var raum = new List<string>();
        if (J.Text(e, "saison") is { Length: > 0 } saison)
            raum.Add(saison == "sommer" ? "nur Sommerzeit" : "nur Winterzeit");
        var monate = J.Zahlen(e, "monate");
        if (monate.Count > 0) raum.Add(MonateKurz(monate).Replace("-", " bis "));

        return (was, oft, wann, zeit.Length > 0 ? zeit + " Uhr" : "",
            raum.Count > 0 ? string.Join(", ", raum) : "ganzjährig", J.Text(e, "text"));
    }

    /// <summary>Tagesplan ohne vergangene Sonderaufträge (zum Bearbeiten).</summary>
    public static List<JsonObject> OhneAlte(JsonArray? plan, DateTime? heute = null)
    {
        var tag = (heute ?? DateTime.Now).Date;
        var liste = new List<JsonObject>();
        if (plan is null) return liste;
        foreach (var x in plan)
        {
            if (x is not JsonObject e) continue;
            var datum = J.Text(e, "datum");
            if (datum.Length > 0)
            {
                try
                {
                    if (Datum(datum) is { } d && d < tag) continue;
                }
                catch (FormatException)
                {
                    // unlesbares Datum: Eintrag bleibt erhalten
                }
            }
            liste.Add((JsonObject)e.DeepClone());
        }
        return liste;
    }

    /// <summary>Welche Markierungen hat das Objekt in irgendeiner Tour? → Teilmenge von {„zu“, „auf“}.</summary>
    public static HashSet<string> Markiert(IEnumerable<JsonObject> touren, string oid)
    {
        var gefunden = new HashSet<string>();
        foreach (var t in touren)
        {
            var ids = J.Liste(t, "objekte");
            if (J.Zahlen(t, "verschluss").Any(i => i >= 0 && i < ids.Count && ids[i] == oid)) gefunden.Add("zu");
            if (J.Zahlen(t, "aufschluss").Any(i => i >= 0 && i < ids.Count && ids[i] == oid)) gefunden.Add("auf");
        }
        return gefunden;
    }

    /// <summary>„3x K Mo-So · zu Mo-Fr · zu 29.11.2026“; „“ ohne Tagesplan.</summary>
    public static string Kurz(JsonObject? o, DateTime? heute = null, bool mitText = false)
    {
        var tag = (heute ?? DateTime.Now).Date;
        var teile = new List<string>();
        foreach (var e in Plan(o))
        {
            var datum = J.Text(e, "datum");
            if (datum.Length > 0)
            {
                try
                {
                    if (Datum(datum) is { } d && d < tag) continue;
                }
                catch (FormatException)
                {
                    continue;
                }
            }
            teile.Add(Zeile(e, mitText));
        }
        return string.Join(" · ", teile);
    }

    /// <summary>Sonderobjekte stehen nur im Zeitraum gueltig_von..gueltig_bis in der Planung.</summary>
    public static bool Aktiv(JsonObject o, DateTime? today = null)
    {
        var tag = (today ?? DateTime.Now).Date;
        DateTime? von, bis;
        try
        {
            von = Datum(J.Text(o, "gueltig_von"));
            bis = Datum(J.Text(o, "gueltig_bis"));
        }
        catch (FormatException)
        {
            return true;
        }
        return !((von is not null && tag < von) || (bis is not null && tag > bis));
    }

    /// <summary>Soll (Nacht, Tag Sa/So) aus dem Tagesplan oder null.</summary>
    public static (int Nacht, int Tag)? Soll(JsonObject o)
    {
        var plan = Plan(o).Where(e => J.Text(e, "datum").Length == 0).ToList();
        if (plan.Count == 0) return null;

        int Besuche(int wd, int monat)
        {
            var sommer = monat is >= 4 and <= 10;
            int k = 0, zuN = 0, aufN = 0, woche = 0;
            foreach (var e in plan)
            {
                var tage = J.Liste(e, "tage");
                if (tage.Count > 0 && !tage.Contains(PlanerKonstanten.Tage[wd])) continue;
                var monate = J.Zahlen(e, "monate");
                if (monate.Count > 0 && !monate.Contains(monat)) continue;
                var saison = J.Text(e, "saison");
                if ((saison == "sommer" && !sommer) || (saison == "winter" && sommer)) continue;
                var art = J.Text(e, "art");
                if (art == "K")
                {
                    if (J.Text(e, "je") == "Woche") woche = 1;
                    else
                    {
                        var anzahl = J.Zahl(e, "anzahl", 0);
                        k += anzahl == 0 ? 1 : anzahl;   // 0 oder fehlend zählt als 1
                    }
                }
                else if (art == "zu") zuN += 1;
                else if (art == "auf") aufN += 1;
            }
            return Math.Max(k, Math.Max(Math.Max(zuN, aufN), woche));   // zu + auf am selben Tag = ein Stopp (beides markierbar)
        }

        int nacht = 0, tagZ = 0;
        for (var m = 1; m <= 12; m++)
        {
            var n = Enumerable.Range(0, 5).Max(wd => Besuche(wd, m));
            var t = Enumerable.Range(5, 2).Max(wd => Besuche(wd, m));
            nacht = Math.Max(nacht, n);
            tagZ = Math.Max(tagZ, t - n);
        }
        return (nacht, tagZ);
    }

    /// <summary>Tagesplan nur mit Wachkraft/Auf-/Verschluss, keine Kontrolle („K“).</summary>
    public static bool OhneKontrolle(JsonObject o) => Plan(o) is { Count: > 0 } p && !p.Any(e => J.Text(e, "art") == "K");

    public static bool SollAutomatisch(JsonObject o) => !J.Haken(o, "soll_fest") && Soll(o) is not null;

    public static int ObjSoll(JsonObject o, string art)
    {
        var schluessel = art.StartsWith("Tag", StringComparison.Ordinal) ? "soll_tag" : "soll_nacht";
        if (!J.Haken(o, "soll_fest") && Soll(o) is { } soll)
            return schluessel == "soll_tag" ? soll.Tag : soll.Nacht;
        return J.Zahl(o, schluessel, schluessel == "soll_tag" ? 2 : 3);
    }
}
