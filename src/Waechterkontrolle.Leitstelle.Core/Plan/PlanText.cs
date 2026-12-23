using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>
/// Eingabe und Auswertung der Tagespläne als Text.
/// Fehler in der Eingabe werden als <see cref="FormatException"/> mit dem Text für den Benutzer gemeldet (wie ValueError).
/// </summary>
public static partial class Tagesplan
{
    private static readonly string[] Tage = PlanerKonstanten.Tage;
    private static readonly string TagRe = string.Join("|", Tage);
    private static readonly string[] MonateLang = ["januar", "februar", "märz", "april", "mai", "juni", "juli", "august", "september", "oktober", "november", "dezember"];
    private static readonly Dictionary<string, int> MonatExtra = new() { ["mrz"] = 3, ["mae"] = 3, ["maerz"] = 3, ["mar"] = 3, ["oct"] = 10, ["dec"] = 12 };
    private static readonly Dictionary<string, string> ArtWorte = new()
    {
        ["k"] = "K", ["kontrolle"] = "K", ["kontrollen"] = "K", ["zu"] = "zu", ["vs"] = "zu", ["v"] = "zu", ["verschluss"] = "zu",
        ["verschließen"] = "zu", ["verschliessen"] = "zu", ["abschließen"] = "zu", ["abschliessen"] = "zu",
        ["auf"] = "auf", ["aufschließen"] = "auf", ["aufschliessen"] = "auf", ["w"] = "W", ["wache"] = "W", ["wachkraft"] = "W",
    };
    private static readonly HashSet<string> Fuell = ["sonder", "sonderauftrag", "sonderauftrag:", "uhr", "um", "am", "je", "pro", "tag", "tage", "täglich", "bis", "nur", "in", "der", "die", "von", "zur", "x", "mal"];
    private static readonly Dictionary<string, string> PlanSymbol = new() { ["K"] = "👁", ["zu"] = "🔒", ["auf"] = "🔓", ["W"] = "👤" };

    private static int I(string s) => int.Parse(s, CultureInfo.InvariantCulture);
    private static string Z2(string h, string m) => $"{I(h):00}:{m}";
    private static Regex R(string muster) => new(muster, RegexOptions.CultureInvariant);

    /// <summary>Tage a-b (auch über das Wochenende hinweg).</summary>
    private static IEnumerable<string> TageBereich(string a, string b)
    {
        int i = Array.IndexOf(Tage, a), j = Array.IndexOf(Tage, b);
        return Enumerable.Range(0, (j - i + 7) % 7 + 1).Select(k => Tage[(i + k) % 7]);
    }

    private static List<string> Sortiert(IEnumerable<string> tage) => tage.Distinct().OrderBy(t => Array.IndexOf(Tage, t)).ToList();

    /// <summary>Zeilen „HH:MM“ oder „HH:MM; Mo,Di,Fr“ oder „HH:MM; Mo-Fr“ → [{zeit, tage}]. Ohne Tage = täglich.</summary>
    public static List<(string Zeit, List<string> Tage)> ParseTermine(string text)
    {
        var aus = new List<(string, List<string>)>();
        foreach (var line in text.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            if (line.Trim().Length == 0) continue;
            var (zeit, tageTxt) = line.Contains(';') ? (line[..line.IndexOf(';')], line[(line.IndexOf(';') + 1)..]) : (line, "");
            var m = R(@"^\s*(\d{1,2}):(\d{2})\s*$").Match(zeit);
            if (!m.Success || I(m.Groups[1].Value) > 23 || I(m.Groups[2].Value) > 59)
                throw new FormatException($"Ungültige Uhrzeit: '{zeit.Trim()}' (Format HH:MM)");
            var tage = new List<string>();
            foreach (var tok in Regex.Split(tageTxt.Trim(), @"[,\s]+").Where(t => t.Length > 0))
            {
                if (tok.Contains('-'))
                {
                    var p = tok.Split('-', 2).Select(x => x.Trim()).ToArray();
                    if (!Tage.Contains(p[0]) || !Tage.Contains(p[1])) throw new FormatException($"Ungültige Tage: '{tok}' (Mo, Di, Mi, Do, Fr, Sa, So)");
                    tage.AddRange(TageBereich(p[0], p[1]));
                }
                else if (Tage.Contains(tok)) tage.Add(tok);
                else throw new FormatException($"Ungültiger Wochentag: '{tok}' (Mo, Di, Mi, Do, Fr, Sa, So)");
            }
            aus.Add((Z2(m.Groups[1].Value, m.Groups[2].Value), Sortiert(tage)));
        }
        return aus;
    }

    /// <summary>Zeilen „HH:MM-HH:MM“ oder „HH:MM-HH:MM; Mo-Fr“ → [{von, bis, tage}] (z. B. Pförtner oder Werkschutz 18:00-22:00).</summary>
    public static List<(string Von, string Bis, List<string> Tage)> ParseZeitfenster(string text)
    {
        var aus = new List<(string, string, List<string>)>();
        foreach (var line in text.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            if (line.Trim().Length == 0) continue;
            var (zeit, tageTxt) = line.Contains(';') ? (line[..line.IndexOf(';')], line[(line.IndexOf(';') + 1)..]) : (line, "");
            var m = R(@"^\s*(\d{1,2}):(\d{2})\s*[-–]\s*(\d{1,2}):(\d{2})\s*$").Match(zeit);
            if (!m.Success || I(m.Groups[1].Value) > 23 || I(m.Groups[3].Value) > 23 || I(m.Groups[2].Value) > 59 || I(m.Groups[4].Value) > 59)
                throw new FormatException($"Ungültiges Zeitfenster: '{zeit.Trim()}' (Format HH:MM-HH:MM)");
            var tage = tageTxt.Trim().Length > 0 ? ParseTermine("00:00; " + tageTxt)[0].Tage : [];
            aus.Add((Z2(m.Groups[1].Value, m.Groups[2].Value), Z2(m.Groups[3].Value, m.Groups[4].Value), tage));
        }
        return aus;
    }

    public static string ZeitfensterZeilen(IEnumerable<(string Von, string Bis, List<string> Tage)> f) =>
        string.Join("\n", f.Select(x => $"{x.Von}-{x.Bis}" + (x.Tage.Count > 0 ? "; " + string.Join(",", x.Tage) : "")));

    public static string TermineZeilen(IEnumerable<(string Zeit, List<string> Tage)> t) =>
        string.Join("\n", t.Select(x => x.Zeit + (x.Tage.Count > 0 ? "; " + string.Join(",", x.Tage) : "")));

    /// <summary>„März“, „Okt“, „Oktober.“ → 3 / 10, sonst null.</summary>
    public static int? Monat(string wort)
    {
        var w = wort.ToLowerInvariant().Trim('.');
        if (MonatExtra.TryGetValue(w, out var x)) return x;
        if (w.Length < 3) return null;
        for (var i = 0; i < MonateLang.Length; i++) if (MonateLang[i].StartsWith(w, StringComparison.Ordinal)) return i + 1;
        return null;
    }

    private static DateTime LetzterSonntag(int jahr, int monat)
    {
        var d = new DateTime(jahr, monat, 31);   // März und Oktober haben 31 Tage
        return d.AddDays(-((PlanerKonstanten.Wochentag(d) - 6 + 7) % 7));
    }

    /// <summary>Gilt am Tag die Sommerzeit? (EU-Regel: letzter Sonntag im März bis letzter Sonntag im Oktober)</summary>
    public static bool IstSommerzeit(DateTime tag) => LetzterSonntag(tag.Year, 3) <= tag.Date && tag.Date < LetzterSonntag(tag.Year, 10);

    private static string PlanNormalisieren(string s)
    {
        s = s.Replace("×", "x").Replace("–", "-").Replace("—", "-");
        s = R(@"(\d{1,2}:\d{2})\s*-\s*(\d{1,2}:\d{2})").Replace(s, "$1-$2");
        s = R($@"\b({TagRe})\.?\s*-\s*(?=(?:{TagRe})\b)").Replace(s, "$1-");
        s = R($@"\b({TagRe})\.?\s*(?:\+|/|&|\bund\b)\s*(?=(?:{TagRe}|F)\b)").Replace(s, "$1,");
        s = R(@"\b(\d+(?:-\d+)?)\s*x\b").Replace(s, "$1x");
        return R(@"\b([A-Za-zÄÖÜäöü]{3,})\.?\s*(?:-|\bbis\b)\s*([A-Za-zÄÖÜäöü]{3,})\.?").Replace(s, m =>
            Monat(m.Groups[1].Value) is { } a && Monat(m.Groups[2].Value) is { } b ? $"{PlanerKonstanten.Monate[a - 1]}-{PlanerKonstanten.Monate[b - 1]}" : m.Value);
    }

    private static List<int> MonatsBereich(int a, int b) => Enumerable.Range(0, (b - a + 12) % 12 + 1).Select(k => (a - 1 + k) % 12 + 1).ToList();

    /// <summary>
    /// Tagesplan eines Objekts, je Zeile ein Auftrag, z. B. „3x K Mo-So“, „2x K Sa,So Winterzeit“, „zu Mo-Fr - scharf schalten“,
    /// „auf 05:30 Mo-Fr“, „zu Mo-So Mär-Okt“, „2-3x K pro Woche“, „zu 29.11.2026 20:00“ (Sonderauftrag).
    /// </summary>
    public static List<JsonObject> ParsePlan(string text, DateTime? heute = null)
    {
        var h = (heute ?? DateTime.Today).Date;
        var aus = new List<JsonObject>();
        foreach (var rohLine in text.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            var s = PlanNormalisieren(rohLine.Trim());
            if (s.Length == 0) continue;
            var art = ""; var anzahl = 1; int? max = null; string? zeit = null, bis = null, saison = null, je = null; var feiertag = false;
            var tage = new List<string>(); DateTime? datum = null; var monate = new List<int>(); var rest = "";
            int? fuellPos = null;
            foreach (Match m in R(@"[^\s;,]+").Matches(s))
            {
                var tok = m.Value;
                var low = tok.ToLowerInvariant().TrimEnd(':');
                if (tok is "-" or ":") { rest = s[(m.Index + m.Length)..]; break; }
                if (Fuell.Contains(low)) { fuellPos ??= m.Index; continue; }
                var pos = m.Index; var fuellAlt = fuellPos; fuellPos = null;
                if (art.Length == 0 && ArtWorte.TryGetValue(low, out var a)) { art = a; continue; }
                var mm = R(@"^(\d+)(?:-(\d+))?x$").Match(low);
                if (mm.Success)
                {
                    anzahl = I(mm.Groups[1].Value);
                    if (mm.Groups[2].Success && I(mm.Groups[2].Value) > anzahl) max = I(mm.Groups[2].Value);
                    continue;
                }
                mm = R(@"^(\d{1,2}):(\d{2})(?:-(\d{1,2}):(\d{2}))?$").Match(tok);
                if (mm.Success)
                {
                    if (I(mm.Groups[1].Value) > 23 || I(mm.Groups[2].Value) > 59 || (mm.Groups[3].Success && (I(mm.Groups[3].Value) > 23 || I(mm.Groups[4].Value) > 59)))
                        throw new FormatException($"Ungültige Uhrzeit: '{tok}' (Format HH:MM)");
                    zeit = Z2(mm.Groups[1].Value, mm.Groups[2].Value);
                    if (mm.Groups[3].Success) bis = Z2(mm.Groups[3].Value, mm.Groups[4].Value);
                    continue;
                }
                mm = R(@"^(\d{1,2})\.(\d{1,2})\.(\d{2}|\d{4})?$").Match(tok);
                var iso = R(@"^\d{4}-\d{2}-\d{2}$").IsMatch(tok);
                if (mm.Success || iso)
                {
                    if (datum is not null) throw new FormatException($"Bitte nur ein Datum je Zeile: '{rohLine.Trim()}'");
                    if (mm.Success)
                    {
                        var j = mm.Groups[3].Success ? mm.Groups[3].Value : null;
                        var jahr = j is not null ? I(j) + (j.Length == 2 ? 2000 : 0) : h.Year;
                        try { datum = new DateTime(jahr, I(mm.Groups[2].Value), I(mm.Groups[1].Value)); }
                        catch (ArgumentOutOfRangeException) { throw new FormatException($"Ungültiges Datum: '{tok}'"); }
                        if (j is null && datum < h) datum = datum.Value.AddYears(1);   // „29.11.“ ohne Jahr: nächstes Vorkommen
                    }
                    else datum = Datum(tok);
                    continue;
                }
                var t = tok.TrimEnd('.');
                mm = R($@"^({TagRe})-({TagRe})$").Match(t);
                if (mm.Success) { tage.AddRange(TageBereich(mm.Groups[1].Value, mm.Groups[2].Value)); continue; }
                if (Tage.Contains(t)) { tage.Add(t); continue; }
                mm = R(@"^([A-Za-zÄÖÜäöü]+)-([A-Za-zÄÖÜäöü]+)$").Match(t);
                if (mm.Success && Monat(mm.Groups[1].Value) is { } ma && Monat(mm.Groups[2].Value) is { } mb) { monate.AddRange(MonatsBereich(ma, mb)); continue; }
                if (Monat(t) is { } mon && t.Length >= 3 && char.IsUpper(t[0])) { monate.Add(mon); continue; }
                if (low.StartsWith("sommer", StringComparison.Ordinal)) { saison = "sommer"; continue; }
                if (low.StartsWith("winter", StringComparison.Ordinal)) { saison = "winter"; continue; }
                if (low is "woche" or "wöchentlich" or "/woche" or "wo") { je = "Woche"; continue; }
                if (low.TrimStart('+') is "f" or "feiertag" or "feiertage" or "feiertagen") { feiertag = true; continue; }
                if (R(@"^\d{1,2}[:.]\d{2}$").IsMatch(tok)) throw new FormatException($"Ungültige Uhrzeit: '{tok}' (Format HH:MM)");
                rest = s[(fuellAlt ?? pos)..];   // Rest der Zeile = Hinweis
                break;
            }
            if (art.Length == 0) throw new FormatException($"Bitte angeben, was zu tun ist (K, zu, auf oder W): '{rohLine.Trim()}'");
            if (datum is not null && tage.Count > 0) throw new FormatException($"Entweder Wochentage oder ein Datum: '{rohLine.Trim()}'");
            // Feste Reihenfolge der Schlüssel: art, anzahl, max, zeit, bis, saison, je, feiertag, datum|tage, monate, text
            var e = new JsonObject { ["art"] = art, ["anzahl"] = anzahl };
            if (max is not null) e["max"] = max;
            if (zeit is not null) e["zeit"] = zeit;
            if (bis is not null) e["bis"] = bis;
            if (saison is not null) e["saison"] = saison;
            if (je is not null) e["je"] = je;
            if (feiertag) e["feiertag"] = true;
            if (datum is not null) e["datum"] = datum.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            else e["tage"] = new JsonArray(Sortiert(tage).Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
            if (monate.Count > 0 && monate.Distinct().Count() < 12) e["monate"] = new JsonArray(monate.Distinct().Order().Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
            rest = rest.Trim(' ', '-', ':', ';', ',');
            if (rest.Length > 0) e["text"] = rest;
            aus.Add(e);
        }
        return aus;
    }

    public static string PlanZeilen(IEnumerable<JsonObject>? plan) => string.Join("\n", (plan ?? []).Select(e => Zeile(e)));

    /// <summary>Gilt der Eintrag am Tag? (Wochentag/Datum, Sommer-/Winterzeit, Monate)</summary>
    public static bool Gilt(JsonObject e, DateTime tag)
    {
        var datum = J.Text(e, "datum");
        var tage = J.Liste(e, "tage");
        if (datum.Length > 0) { if (datum != tag.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) return false; }
        else if (tage.Count > 0 && !tage.Contains(Tage[PlanerKonstanten.Wochentag(tag)])) return false;
        var saison = J.Text(e, "saison");
        if (saison == "sommer" && !IstSommerzeit(tag)) return false;
        if (saison == "winter" && IstSommerzeit(tag)) return false;
        var monate = J.Zahlen(e, "monate");
        return monate.Count == 0 || monate.Contains(tag.Month);
    }

    public static List<JsonObject> FuerTag(JsonObject o, DateTime tag) => Plan(o).Where(e => Gilt(e, tag)).ToList();

    /// <summary>Was ist am Tag zu tun? z. B. „🔒 Verschließen (scharf schalten) · 👁 3× Kontrolle“ – leer, wenn nichts eingetragen ist.</summary>
    public static string TagText(JsonObject o, DateTime tag, bool symbole = true)
    {
        var heute = FuerTag(o, tag);
        var teile = new List<string>();
        foreach (var art in new[] { "zu", "auf", "W" })
            foreach (var e in heute.Where(e => J.Text(e, "art") == art))
            {
                var z = J.Text(e, "zeit").Length > 0 ? " " + J.Text(e, "zeit") + (J.Text(e, "bis").Length > 0 ? "-" + J.Text(e, "bis") : "") : "";
                var sym = symbole ? PlanSymbol[art] + " " : "";
                teile.Add($"{sym}{ArtText(art)}{z}" + (J.Text(e, "datum").Length > 0 ? " (Sonderauftrag)" : "") + (J.Text(e, "text").Length > 0 ? $" ({J.Text(e, "text")})" : ""));
            }
        int Anz(JsonObject e) => e["anzahl"] is null ? 1 : J.Zahl(e, "anzahl");
        int Mx(JsonObject e) => e["max"] is null ? Anz(e) : J.Zahl(e, "max");
        var kTag = heute.Where(e => J.Text(e, "art") == "K" && J.Text(e, "je") != "Woche").Sum(Anz);
        var kMax = heute.Where(e => J.Text(e, "art") == "K" && J.Text(e, "je") != "Woche").Sum(Mx);
        if (kTag > 0) teile.Add((symbole ? "👁 " : "") + (kMax > kTag ? $"{kTag}-{kMax}" : $"{kTag}") + "× Kontrolle");
        foreach (var e in heute.Where(e => J.Text(e, "art") == "K" && J.Text(e, "je") == "Woche"))
            teile.Add((symbole ? "👁 " : "") + Zeile(e, false).Replace("x K", "× Kontrolle"));
        if (teile.Count == 0 && Plan(o).Count > 0) return "– heute nichts –";
        return string.Join(" · ", teile);
    }

    /// <summary>Ver-/Aufschließen laut Tagesplan (am Tag bzw. überhaupt), das in keiner Tour markiert ist → „zu“, „auf“.</summary>
    public static List<string> OhneTour(JsonObject o, IEnumerable<JsonObject> touren, DateTime? tag = null)
    {
        var heuteIso = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var eintraege = tag is { } t ? FuerTag(o, t) : Plan(o).Where(e => J.Text(e, "datum").Length == 0 || string.CompareOrdinal(J.Text(e, "datum"), heuteIso) >= 0).ToList();
        var noetig = new[] { "zu", "auf" }.Where(a => eintraege.Any(e => J.Text(e, "art") == a)).ToList();
        if (noetig.Count == 0) return [];
        var da = Markiert(touren, J.Text(o, "id"));
        return noetig.Where(a => !da.Contains(a)).ToList();
    }

    /// <summary>Tabelle (aus Word/Excel kopiert, Tabulator-getrennt) einlesen: Objekt | Zeit Vorgaben | Zeit im Obj. | Anzahl | je | Tage | Was | Bemerkung | Schlüssel | TR | VS | SP | NR | Fragen.</summary>
    public static (Dictionary<string, List<JsonObject>> Plaene, List<string> Fehler) ListeImportieren(string text, DateTime? heute = null)
    {
        var plaene = new Dictionary<string, List<JsonObject>>(); var fehler = new List<string>();
        var nr = 0;
        foreach (var zeile in text.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            nr++;
            var c = zeile.Split('\t').Select(x => x.Trim()).ToArray();
            if (!c.Any(x => x.Length > 0) || c[0].StartsWith("objekt", StringComparison.OrdinalIgnoreCase)) continue;
            if (c.Length < 7) { fehler.Add($"Zeile {nr}: zu wenige Spalten (bitte die Tabelle direkt aus Word/Excel kopieren): {Kurz60(zeile)}"); continue; }
            var oid = Auswertung.CleanId(c[0]);
            string anzahl = c[3], je = c[4], tage = c[5], was = c[6];
            var hinweis = string.Join(" ", new[] { c.Length > 7 ? c[7] : "", c.Length > 13 ? c[13] : "" }.Where(x => x.Length > 0));
            if (oid.Length == 0 || was.Length == 0) { fehler.Add($"Zeile {nr}: Objekt oder 'Was' fehlt: {Kurz60(zeile)}"); continue; }
            var n = Regex.Replace(anzahl, @"\s", "");
            var kern = $"{was} " + (R(@"^\d+(-\d+)?$").IsMatch(n) ? $"{n}x " : "") + tage;
            if (je.StartsWith('w') || je.StartsWith('W')) kern += " pro Woche";
            JsonObject e;
            try { e = ParsePlan(kern, heute)[0]; }
            catch (Exception ex) when (ex is FormatException or ArgumentOutOfRangeException) { fehler.Add($"Zeile {nr} ({oid}): {ex.Message}"); continue; }
            // Sommer-/Winterzeit und Monate aus Bemerkung/Fragen, der Rest bleibt als Hinweis
            var rest = PlanNormalisieren(hinweis);
            if (Regex.IsMatch(rest, "sommerzeit", RegexOptions.IgnoreCase)) e["saison"] = "sommer";
            else if (Regex.IsMatch(rest, "winterzeit", RegexOptions.IgnoreCase)) e["saison"] = "winter";
            rest = Regex.Replace(rest, @"\b(nur\s+)?(in\s+der\s+)?(sommer|winter)zeit\b", "", RegexOptions.IgnoreCase);
            var mm = Regex.Match(rest, @"\b(von\s+)?([A-Za-zÄÖÜäöü]{3,})-([A-Za-zÄÖÜäöü]{3,})\b", RegexOptions.IgnoreCase);
            if (mm.Success && Monat(mm.Groups[2].Value) is { } a && Monat(mm.Groups[3].Value) is { } b)
            {
                e["monate"] = new JsonArray(MonatsBereich(a, b).Order().Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
                rest = rest[..mm.Index] + rest[(mm.Index + mm.Length)..];
            }
            rest = Regex.Replace(rest, @"\s+", " ").Trim(' ', '-', ':', ';', ',');
            if (rest.Length > 0) e["text"] = rest;
            if (!plaene.TryGetValue(oid, out var liste)) plaene[oid] = liste = [];
            if (!liste.Any(x => J.Gleich(x, e))) liste.Add(e);   // doppelte Zeilen nur einmal
        }
        return (plaene, fehler);
    }

    private static string Kurz60(string s) { s = s.Trim(); return s.Length > 60 ? s[..60] : s; }

    /// <summary>Foto in der App erlaubt? Ohne Angabe (ältere Einstellungen) nur bei wichtigen Arten.</summary>
    public static bool KatFoto(JsonObject k) => k["foto"] is not null ? J.Haken(k, "foto") : J.Haken(k, "wichtig");

    public static string KategorienZeilen(IEnumerable<JsonObject> kats) =>
        string.Join("\n", kats.Select(k => $"{J.Text(k, "name")}; {(J.Haken(k, "wichtig") ? "wichtig" : "normal")}; {(KatFoto(k) ? "Foto" : "kein Foto")}"));

    /// <summary>Zeilen „Name; wichtig|normal; Foto|kein Foto“. Fehlt die Foto-Angabe, gilt: Foto nur bei wichtig.</summary>
    public static List<JsonObject> ParseKategorien(string text)
    {
        var aus = new List<JsonObject>();
        foreach (var line in text.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            if (line.Trim().Length == 0) continue;
            var teile = line.Split(';').Select(t => t.Trim().ToLowerInvariant()).ToArray();
            var wichtig = teile.Length > 1 && teile[1] is "wichtig" or "j" or "ja" or "1" or "x";
            var foto = wichtig;
            if (teile.Length > 2 && teile[2].Length > 0)
                foto = !(teile[2].StartsWith("kein") || teile[2].StartsWith("ohne") || teile[2] is "nein" or "n" or "0" or "-");
            aus.Add(new JsonObject { ["name"] = line.Split(';')[0].Trim(), ["wichtig"] = wichtig, ["foto"] = foto });
        }
        return aus;
    }
}
