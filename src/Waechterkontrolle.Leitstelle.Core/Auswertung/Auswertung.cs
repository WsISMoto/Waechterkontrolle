using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core.Ereignisse;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>Eine Zeile der Einsatzliste.</summary>
public sealed class EinsatzZeile
{
    public string Id { get; init; } = "";
    public string Revier { get; init; } = "";
    public string Tour { get; init; } = "";
    public string Fahrer { get; init; } = "";
    public string Beifahrer { get; init; } = "";
    public string Fahrzeug { get; init; } = "";
    public string Funk { get; init; } = "";
    public string Bodycam { get; init; } = "";
    public DateTimeOffset Start { get; init; }
    public DateTimeOffset? Ende { get; init; }
    public int Objekte { get; init; }
    public List<Ereignis> Ereignisse { get; init; } = [];
}

/// <summary>Ergebnis der Wochenauswertung (Mo–So).</summary>
public sealed class Wochenergebnis
{
    public List<(string Tag, string Tour, string Crew, string Objekt, string Name, int Fehlt)> Verpasst { get; } = [];
    public List<(string Tag, string Tour, string Crew, string Objekt, string Name, string Text)> NichtDurchgefuehrt { get; } = [];
    public List<(string Tag, string Tour, string Crew, string Objekt, string Name, string Kp, string KpName, int Besuch)> KpFehlt { get; } = [];
    /// <summary>Je Kontrolle (Nr. von Geplant) eine Zeile je Kontrollpunkt; „Gescannt“ = Uhrzeit oder Hinweis.</summary>
    public List<(string Tag, string Tour, string Crew, string Objekt, string Name, int Nr, int Geplant, string Stand, string Kp, string KpName, string Gescannt, bool Fehlt)> Kontrollen { get; } = [];
    public List<(string Tag, string Crew, string Objekt, string Name, string Text)> Alarmfahrten { get; } = [];
    public List<(string Tag, string Tour, string Crew, string Objekt, string Text)> Termine { get; } = [];
    public SortedDictionary<string, MitarbeiterZahlen> Mitarbeiter { get; } = new(StringComparer.Ordinal);
}

public sealed class MitarbeiterZahlen
{
    public int Einsaetze, Geplant, Erledigt, Nicht, Verpasst, Scans, KpFehlt, Alarm;
}

/// <summary>Auswertungen über Ereignisse: Einsätze, Kontrollpunkte, Woche, Kundenansicht.</summary>
public static class Auswertung
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Anzeigetexte der Ereignisarten.</summary>
    public static readonly IReadOnlyDictionary<string, string> Art = new Dictionary<string, string>
    {
        ["vorkommnis"] = "Vorkommnis", ["kontrolle"] = "Kontrolle ohne Besonderheiten", ["kontrollpunkt"] = "Kontrollpunkt geprüft",
        ["start"] = "Kontrolle gestartet", ["ende"] = "Kontrolle beendet", ["objekt_hinzu"] = "Objekt hinzugefügt",
        ["termin_verpasst"] = "Termin verpasst", ["nicht_durchgefuehrt"] = "Kontrolle nicht durchgeführt",
        ["durchsage_gelesen"] = "Durchsage gelesen", ["alarm_ankunft"] = "Alarmfahrt: am Objekt angekommen", ["alarmfahrt"] = "Alarmfahrt", ["besuch_ende"] = "Objekt abgeschlossen",
    };

    public static string ArtText(string typ) => Art.GetValueOrDefault(typ, typ);

    public static readonly string[] BesuchTypen = ["vorkommnis", "kontrolle", "kontrollpunkt", "alarmfahrt"];

    private static int Besuch(Ereignis e) => int.TryParse(e["besuch"], out var b) ? b : 0;

    // ---------------------------------------------------------------- Einsätze

    /// <summary>Letztes „ende“ – aber nur, wenn danach nicht wieder gestartet wurde (fortgesetzte Tour).</summary>
    public static Ereignis? EinsatzEnde(IReadOnlyList<Ereignis> evs)
    {
        var ende = evs.Where(e => e.Typ == "ende").MaxBy(e => e.Zeit);
        return ende is not null && evs.Any(e => e.Typ == "start" && e.Zeit > ende.Zeit) ? null : ende;
    }

    private static string Doppelt(Ereignis? start, string a, string b)
    {
        if (start is null) return "";
        return start[b].Length > 0 ? string.Join(" | ", new[] { start[a], start[b] }.Where(x => x.Length > 0)) : start[a];
    }

    public static List<EinsatzZeile> Einsaetze(IEnumerable<Ereignis> events)
    {
        var rows = new List<EinsatzZeile>();
        foreach (var g in events.GroupBy(e => e.Einsatz))
        {
            var evs = g.ToList();
            var start = evs.FirstOrDefault(e => e.Typ == "start");
            var ende = EinsatzEnde(evs);
            var first = evs.MinBy(e => e.Zeit)!;
            rows.Add(new EinsatzZeile
            {
                Id = g.Key, Revier = first["revier"], Tour = start?["tour"] ?? "", Fahrer = start?["fahrer"] ?? "", Beifahrer = start?["beifahrer"] ?? "",
                Fahrzeug = start?["fahrzeug"] ?? "", Funk = Doppelt(start, "funk", "bfunk"), Bodycam = Doppelt(start, "bodycam", "bbodycam"),
                Start = (start ?? first).Zeit, Ende = ende?.Zeit, Objekte = evs.Select(e => e.Objekt).Where(o => o.Length > 0).Distinct().Count(), Ereignisse = evs,
            });
        }
        return [.. rows.OrderByDescending(r => r.Start)];
    }

    /// <summary>Besatzung je Einsatz (Fahrer, Beifahrer).</summary>
    public static Dictionary<string, string> CrewMap(IEnumerable<Ereignis> events)
    {
        var aus = new Dictionary<string, string>();
        foreach (var e in events.Where(e => e.Typ == "start"))
            aus[e.Einsatz] = string.Join(", ", new[] { e["fahrer"], e["beifahrer"] }.Where(x => x.Length > 0));
        return aus;
    }

    // ---------------------------------------------------------------- Kontrollpunkte

    public static bool KpPflicht(JsonObject kp, int besuch)
    {
        var v = J.Text(kp, "pflicht").Trim().ToLowerInvariant();
        if (v is "alle" or "ja" or "immer") return true;
        return v.Length > 0 && v is not ("nein" or "-") && v.Split(',').Select(x => x.Trim()).Contains(besuch.ToString(Inv));
    }

    /// <summary>Ist der Kontrollpunkt an diesem Tag fällig? „tage“ wie „Mo,Mi“ oder „Mo-Fr“, leer = täglich.</summary>
    public static bool KpTagOk(JsonObject kp, DateTime tag)
    {
        var t = J.Text(kp, "tage").Trim();
        if (t.Length == 0) return true;
        try { return Tagesplan.ParseTermine("00:00; " + t)[0].Tage.Contains(PlanerKonstanten.Tage[((int)tag.DayOfWeek + 6) % 7]); }
        catch (FormatException) { return true; }   // unlesbare Angabe: lieber prüfen als übersehen
    }

    public static string CleanId(string s) => s.Trim().Replace("|", "-").Replace("/", "-");

    /// <summary>Zeilen „KP-ID; Name; Standort“ (oder nur „Name“) → Kontrollpunkte.</summary>
    public static List<JsonObject> ParseKpLines(string oid, string text)
    {
        var kps = new List<JsonObject>();
        var n = 0;
        var zeilen = text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None).Where(l => l.Trim().Length > 0).ToList();
        // Automatische IDs dürfen keine ausdrücklich eingetragene ID treffen (QR-Aufkleber!), auch wenn Zeilen gelöscht wurden
        var belegt = zeilen.Select(l => l.Split(';').Length > 1 ? CleanId(l.Split(';')[0]) : "").Where(i => i.Length > 0).ToHashSet();
        foreach (var line in zeilen)
        {
            n++;
            var parts = line.Split(';').Select(p => p.Trim()).ToArray();
            JsonObject kp;
            if (parts.Length == 1) kp = new() { ["id"] = $"{oid}-{n:00}", ["name"] = parts[0], ["standort"] = parts[0] };
            else
            {
                kp = new() { ["id"] = parts[0].Length > 0 ? CleanId(parts[0]) : FreieId(oid, n, belegt), ["name"] = parts[1], ["standort"] = parts.Length > 2 ? parts[2] : parts[1] };
                if (parts.Length > 3 && parts[3].Length > 0) kp["pflicht"] = parts[3].ToLowerInvariant();
                if (parts.Length > 4 && parts[4].Length > 0) kp["tage"] = parts[4];
            }
            kps.Add(kp);
        }
        return kps;
    }

    private static string FreieId(string oid, int ab, HashSet<string> belegt)
    {
        while (belegt.Contains($"{oid}-{ab:00}")) ab++;
        belegt.Add($"{oid}-{ab:00}");
        return $"{oid}-{ab:00}";
    }

    public static string KpLines(IEnumerable<JsonObject> kps) =>
        string.Join("\n", kps.Select(k => $"{J.Text(k, "id")}; {J.Text(k, "name")}; {J.Text(k, "standort")}" + (J.Text(k, "pflicht").Length > 0 || J.Text(k, "tage").Length > 0 ? $"; {J.Text(k, "pflicht")}" : "") + (J.Text(k, "tage").Length > 0 ? $"; {J.Text(k, "tage")}" : "")));

    /// <summary>Letzter Scan und Anzahl je Kontrollpunkt der letzten <paramref name="tage"/> Tage; unbekannte Punkte hängen hinten an.</summary>
    public static List<(string Objekt, string ObjektName, string KpId, string KpName, string Standort, Ereignis? Letzter, int Anzahl)> KpUebersicht(
        IEnumerable<JsonObject> objekte, IEnumerable<Ereignis> events, int tage = 30, DateTimeOffset? jetzt = null)
    {
        var seit = (jetzt ?? DateTimeOffset.Now).AddDays(-tage);
        var letzter = new Dictionary<(string, string), Ereignis>();
        var anzahl = new Dictionary<(string, string), int>();
        foreach (var e in events)
        {
            if (e.Typ != "kontrollpunkt" || e.Zeit < seit) continue;
            var key = (e.Objekt, e["kp"]);
            anzahl[key] = anzahl.GetValueOrDefault(key) + 1;
            if (!letzter.TryGetValue(key, out var l) || e.Zeit > l.Zeit) letzter[key] = e;
        }
        var rows = new List<(string, string, string, string, string, Ereignis?, int)>();
        var gesehen = new HashSet<(string, string)>();
        foreach (var o in objekte)
            foreach (var kp in (o["kontrollpunkte"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var key = (J.Text(o, "id"), J.Text(kp, "id"));
                gesehen.Add(key);
                rows.Add((key.Item1, J.Text(o, "name"), key.Item2, J.Text(kp, "name"), J.Text(kp, "standort"), letzter.GetValueOrDefault(key), anzahl.GetValueOrDefault(key)));
            }
        foreach (var (key, e) in letzter)
            if (!gesehen.Contains(key)) rows.Add((key.Item1, "(Objekt nicht angelegt)", key.Item2, "", e["kpStandort"], e, anzahl[key]));
        return rows;
    }

    // ---------------------------------------------------------------- Wochenauswertung

    public static Wochenergebnis Woche(IEnumerable<JsonObject> objekte, IEnumerable<Ereignis> events, DateOnly montag)
    {
        var ende = montag.AddDays(7);
        var objmap = new Dictionary<string, JsonObject>();
        foreach (var o in objekte) objmap[J.Text(o, "id")] = o;
        var res = new Wochenergebnis();
        string Name(string oid, Ereignis? e = null) => J.Text(objmap.GetValueOrDefault(oid), "name") is { Length: > 0 } n ? n : e?["objektName"] ?? "";
        var wk = events.Where(e => DateOnly.FromDateTime(e.Ortszeit) >= montag && DateOnly.FromDateTime(e.Ortszeit) < ende);
        foreach (var gr in wk.GroupBy(e => e.Einsatz))
        {
            var evs = gr.ToList();
            var start = evs.FirstOrDefault(e => e.Typ == "start");
            if (start is null) continue;
            var crew = string.Join(", ", new[] { start["fahrer"], start["beifahrer"] }.Where(x => x.Length > 0));
            var tag = start.Ortszeit.ToString("dd.MM.yyyy", Inv);
            var tour = start["tour"];
            var fahrer = start["fahrer"] is { Length: > 0 } f ? f : "?";
            if (!res.Mitarbeiter.TryGetValue(fahrer, out var m)) res.Mitarbeiter[fahrer] = m = new MitarbeiterZahlen();
            m.Einsaetze++;
            var done = new Dictionary<string, HashSet<int>>();
            var skipped = new Dictionary<string, int>();
            var scans = new Dictionary<(string, string, int), DateTime>();   // erster Scan
            foreach (var e in evs)
            {
                var oid = e.Objekt;
                var b = Besuch(e);
                if (Array.IndexOf(BesuchTypen, e.Typ) >= 0 && oid.Length > 0 && e.Typ != "alarmfahrt")
                {
                    if (!done.TryGetValue(oid, out var set)) done[oid] = set = [];
                    set.Add(b);
                }
                if (e.Typ == "nicht_durchgefuehrt")
                {
                    skipped[oid] = skipped.GetValueOrDefault(oid) + 1;
                    res.NichtDurchgefuehrt.Add((tag, tour, crew, oid, Name(oid, e), e["text"]));
                    m.Nicht++;
                }
                if (e.Typ == "kontrollpunkt")
                {
                    var key = (oid, e["kp"], b);
                    if (!scans.TryGetValue(key, out var alt) || e.Ortszeit < alt) scans[key] = e.Ortszeit;
                    m.Scans++;
                }
                if (e.Typ == "alarmfahrt")
                {
                    res.Alarmfahrten.Add((tag, crew, oid, Name(oid, e), Text(e).Replace("\n", " | ")));
                    m.Alarm++;
                }
                if (e.Typ == "termin_verpasst") res.Termine.Add((tag, tour, crew, oid, e["text"]));
            }
            var geplant = new Dictionary<string, int>();
            foreach (var oid in J.Liste(start.Daten, "geplant")) geplant[oid] = geplant.GetValueOrDefault(oid) + 1;
            var beendet = EinsatzEnde(evs) is not null;
            foreach (var (oid, n) in geplant)
            {
                m.Geplant += n;
                var bs = done.GetValueOrDefault(oid) ?? [];
                var d = bs.Count(x => x != 0) is var c and > 0 ? c : (bs.Count > 0 ? 1 : 0);
                var nd = skipped.GetValueOrDefault(oid);
                m.Erledigt += Math.Min(n, d);
                var fehlt = n - d - nd;
                if (fehlt > 0 && beendet)   // laufende Kontrollen sind noch nicht „verpasst“
                {
                    m.Verpasst += fehlt;
                    res.Verpasst.Add((tag, tour, crew, oid, J.Text(objmap.GetValueOrDefault(oid), "name"), fehlt));
                }
            }
            foreach (var (oid, bs) in done)
            {
                if (!objmap.TryGetValue(oid, out var o)) continue;
                foreach (var b in (bs.Count > 0 ? bs.Order() : new[] { 0 }.AsEnumerable()).ToList())
                    foreach (var kp in (o["kontrollpunkte"] as JsonArray ?? []).OfType<JsonObject>())
                    {
                        if (!KpPflicht(kp, b == 0 ? 1 : b) || !KpTagOk(kp, TagDatum(tag))) continue;
                        var kid = J.Text(kp, "id");
                        if (scans.ContainsKey((oid, kid, b)) || scans.ContainsKey((oid, kid, 0)) || (b == 0 && scans.Keys.Any(x => x.Item1 == oid && x.Item2 == kid))) continue;
                        m.KpFehlt++;
                        res.KpFehlt.Add((tag, tour, crew, oid, J.Text(o, "name"), kid, J.Text(kp, "name") is { Length: > 0 } kn ? kn : J.Text(kp, "standort"), b == 0 ? 1 : b));
                    }
            }
            // Übersicht je Kontrolle: auch geplante, aber nicht durchgeführte (nur nach Tourende)
            foreach (var oid in done.Keys.Union(beendet ? geplant.Keys : Enumerable.Empty<string>()))
            {
                if (!objmap.TryGetValue(oid, out var o)) continue;
                var gefahren = (done.GetValueOrDefault(oid) ?? []).Select(x => Math.Max(1, x)).ToHashSet();
                var soll = geplant.GetValueOrDefault(oid);
                var nummern = beendet ? gefahren.Union(Enumerable.Range(1, soll)) : gefahren;
                foreach (var nr in nummern.Order())
                {
                    var durchgefuehrt = gefahren.Contains(nr);
                    var zeilen = new List<(string Kid, string Name, DateTime? Zeit)>();
                    foreach (var kp in (o["kontrollpunkte"] as JsonArray ?? []).OfType<JsonObject>())
                    {
                        var kid = J.Text(kp, "id");
                        DateTime? zeit = scans.TryGetValue((oid, kid, nr), out var z) || scans.TryGetValue((oid, kid, 0), out z) ? z : null;
                        if (zeit is null && !(KpPflicht(kp, nr) && KpTagOk(kp, TagDatum(tag)))) continue;
                        zeilen.Add((kid, J.Text(kp, "name") is { Length: > 0 } kn ? kn : J.Text(kp, "standort"), zeit));
                    }
                    var fehlt = zeilen.Count(x => x.Zeit is null);
                    var stand = !durchgefuehrt ? "Kontrolle nicht durchgeführt" : fehlt == 0 ? "alle gescannt" : $"{fehlt} nicht gescannt";
                    foreach (var x in zeilen)
                        res.Kontrollen.Add((tag, tour, crew, oid, J.Text(o, "name"), nr, soll, stand, x.Kid, x.Name,
                            x.Zeit?.ToString("HH:mm", Inv) ?? "✗ nicht gescannt", x.Zeit is null));
                }
            }
        }
        static DateTime TagDatum(string tag) => DateTime.TryParseExact(tag, "dd.MM.yyyy", Inv, System.Globalization.DateTimeStyles.None, out var d) ? d : DateTime.MinValue;
        static string Schluessel(string tag) => tag[6..] + tag[3..5] + tag[..2];
        static void Sortieren<T>(List<T> liste, Func<T, string> tag, Func<T, string> zweit)
        {
            var sortiert = liste.OrderBy(x => Schluessel(tag(x)), StringComparer.Ordinal).ThenBy(zweit, StringComparer.Ordinal).ToList();   // stabile Reihenfolge
            liste.Clear(); liste.AddRange(sortiert);
        }
        Sortieren(res.Verpasst, x => x.Tag, x => x.Tour);
        Sortieren(res.NichtDurchgefuehrt, x => x.Tag, x => x.Tour);
        Sortieren(res.KpFehlt, x => x.Tag, x => x.Tour);
        Sortieren(res.Kontrollen, x => x.Tag, x => $"{x.Tour}\u0001{x.Objekt}\u0001{x.Nr:000}");
        Sortieren(res.Alarmfahrten, x => x.Tag, x => x.Crew);
        Sortieren(res.Termine, x => x.Tag, x => x.Tour);
        return res;
    }

    // ---------------------------------------------------------------- Korrekturen, Sichtung, Kundenansicht

    /// <summary>Eintrag mit internen Korrekturen (Objekt/Text/Art) aus status.json; das Original bleibt unverändert.</summary>
    public static Ereignis Korr(Ereignis e, JsonObject? status)
    {
        if (status?[e["id"]] is not JsonObject st || st["korrektur"] is not JsonObject k) return e;
        var c = (JsonObject)e.Daten.DeepClone();
        foreach (var f in new[] { "objekt", "objektName", "text", "kategorie" })
            if (k[f] is { } w && w.ToString() is { Length: > 0 } t) c[f] = t;
        return e.MitDaten(c, true);
    }

    private static bool Gesichtet(JsonObject? status, string id) => status?[id] is JsonObject s && J.Haken(s, "gesichtet");

    /// <summary>Wichtige Ereignisse, die intern noch nicht gesichtet wurden (älteste zuerst).</summary>
    public static List<Ereignis> UngesichtetWichtig(IEnumerable<Ereignis> events, JsonObject? status) =>
        [.. events.OrderBy(e => e.Zeit).Where(e => J.Haken(e.Daten, "wichtig") && e.Typ is "vorkommnis" or "alarmfahrt" && !Gesichtet(status, e["id"]))];

    public static string WachbuchVon(JsonObject o) => J.Text(o, "wachbuch").Trim() is { Length: > 0 } w ? w : J.Text(o, "id");

    /// <summary>Alle Objektnummern, die ins Wachbuch <paramref name="oid"/> schreiben (oid selbst zuerst).</summary>
    public static List<string> WachbuchTeile(IEnumerable<JsonObject> objekte, string oid) =>
        [oid, .. objekte.Where(o => J.Text(o, "id") != oid && WachbuchVon(o) == oid).Select(o => J.Text(o, "id"))];

    /// <summary>Einträge für das Kunden-Wachbuch: wichtige erst nach internem Sichten, interne Korrekturen angewendet.</summary>
    public static List<Ereignis> KundenEreignisse(IEnumerable<Ereignis> events, string oid, int jahr, int monat, JsonObject? status, IEnumerable<string>? teile = null)
    {
        var ts = new HashSet<string>(teile ?? [oid]);
        return [.. events.Select(x => Korr(x, status)).OrderBy(e => e.Zeit)
            .Where(e => ts.Contains(e.Objekt) && e.Typ is "vorkommnis" or "kontrolle" or "kontrollpunkt" or "alarmfahrt"
                        && e.Zeit.Year == jahr && e.Zeit.Month == monat
                        && !(J.Haken(e.Daten, "wichtig") && !Gesichtet(status, e["id"]))
                        // steht schon (ggf. korrigiert) im abgeschlossenen Leitstellen-Eintrag – nicht doppelt
                        && !(status?[e["id"]] is JsonObject s && J.Haken(s, "wachbuch_zu")))];
    }

    /// <summary>IDs, die Fahrer selbst eingegeben haben und die noch nicht in der Objektliste stehen.</summary>
    public static List<JsonObject> UnbekannteObjekte(IEnumerable<JsonObject> objekte, IEnumerable<Ereignis> events)
    {
        var bekannt = objekte.Select(o => J.Text(o, "id")).ToHashSet();
        var gefunden = new Dictionary<string, JsonObject>();
        foreach (var e in events.OrderBy(e => e.Zeit))
        {
            var oid = e.Objekt;
            if (oid.Length == 0 || bekannt.Contains(oid)) continue;
            if (!gefunden.TryGetValue(oid, out var f))
                gefunden[oid] = f = new() { ["id"] = oid, ["name"] = "", ["adresse"] = "", ["email"] = "", ["gruppe"] = "", ["kontrollpunkte"] = new JsonArray(), ["link"] = "", ["neu"] = true };
            if (e["objektName"].Length > 0) f["name"] = e["objektName"];
        }
        return [.. gefunden.Values];
    }

    // ---------------------------------------------------------------- Texte

    public static string Text(Ereignis e)
    {
        switch (e.Typ)
        {
            case "kontrollpunkt": return $"Kontrollpunkt {e["kp"]} – {e["kpStandort"]}".Trim(' ', '–');
            case "kontrolle": return e["text"].Length > 0 ? e["text"].Replace("Objekt verschlossen", "Kontrolle (Verschluss)").Replace("Objekt aufgeschlossen", "Aufschluss") : "Kontrolle ohne Besonderheiten";
            case "objekt_hinzu" or "alarm_ankunft": return e["text"];
            case "nicht_durchgefuehrt": return "Nicht durchgeführt: " + (e["text"].Length > 0 ? e["text"] : "ohne Angabe");
            case "alarmfahrt":
                var teile = new List<string>();
                if (e["ankunft"].Length > 0) teile.Add($"Am Objekt angekommen: {e["ankunft"]} Uhr");
                if (e["vorkommnis"].Length > 0) teile.Add($"Vorkommnis: {e["vorkommnis"]}");
                if (e["massnahme"].Length > 0) teile.Add($"Maßnahme: {e["massnahme"]}");
                return teile.Count > 0 ? string.Join("\n", teile) : e["text"];
        }
        var (kat, txt) = (e["kategorie"], e["text"]);
        return kat.Length > 0 && txt.Length > 0 ? $"{kat}: {txt}" : kat.Length > 0 ? kat : txt;
    }

    /// <summary>Gleiche Kontrolle = gleicher Einsatz, gleiches Objekt, gleicher Besuch.</summary>
    public static string KontrollSchluessel(Ereignis e) =>
        e.Typ is "vorkommnis" or "kontrolle" or "kontrollpunkt" && e.Einsatz.Length > 0 && e.Objekt.Length > 0 && e["besuch"].Length > 0
            ? $"K|{e.Einsatz}|{e.Objekt}|{e["besuch"]}"
            : "E|" + (e["id"].Length > 0 ? e["id"] : Guid.NewGuid().ToString());

    /// <summary>Ereignisse je Kontrolle zusammenfassen; Reihenfolge = erstes Auftreten, innerhalb zeitlich sortiert.</summary>
    public static List<List<Ereignis>> KontrollGruppen(IEnumerable<Ereignis> events)
    {
        var gruppen = new List<List<Ereignis>>();
        var idx = new Dictionary<string, int>();
        foreach (var e in events)
        {
            var k = KontrollSchluessel(e);
            if (!idx.TryGetValue(k, out var i)) { idx[k] = i = gruppen.Count; gruppen.Add([]); }
            gruppen[i].Add(e);
        }
        return [.. gruppen.Select(g => g.OrderBy(e => e.Zeit).ToList())];
    }

    public static string GruppenText(IReadOnlyList<Ereignis> g, string sep = "\n") =>
        g.Count == 1 ? Text(g[0]) : string.Join(sep, g.Select(e => $"{e.Ortszeit:HH:mm} {Text(e)}".Replace("\n", " – ")));

    public static string GruppenArt(IReadOnlyList<Ereignis> g) => g.Count == 1 ? ArtText(g[0].Typ) : $"Kontrolle ({g.Count} Einträge)";

    public static string FotoHinweis(IReadOnlyList<int> nummern)
    {
        if (nummern.Count == 0) return "";
        if (nummern.Count == 1) return $"Foto {nummern[0]}";
        if (nummern.SequenceEqual(Enumerable.Range(nummern[0], nummern[^1] - nummern[0] + 1))) return $"Fotos {nummern[0]}–{nummern[^1]}";
        return "Fotos " + string.Join(", ", nummern);
    }

    public static string FotoBezug(Ereignis e)
    {
        var art = e.Typ == "vorkommnis" && e["kategorie"].Length > 0 ? e["kategorie"] : Art.GetValueOrDefault(e.Typ) is { Length: > 0 } a ? a : Text(e);
        return $"{e.Ortszeit:HH:mm} {art}".Trim();
    }

    public static string FotoPfad(string cache, Ereignis e, string datei) =>
        Path.Combine(e.Basis.Length > 0 ? e.Basis : cache, "Fotos", e.Revier.Length > 0 ? e.Revier : e["revier"], datei);

    /// <summary>Fotos in der Reihenfolge der Kunden-Mail, ab 1 durchnummeriert. Mit <paramref name="cache"/> nur Fotos, die auf dem PC liegen.</summary>
    public static List<(int Nr, Ereignis Ereignis, string Datei, string? Pfad)> FotoListe(string? cache, IEnumerable<Ereignis> events)
    {
        var aus = new List<(int, Ereignis, string, string?)>();
        foreach (var g in KontrollGruppen(events.OrderBy(e => e.Zeit)))
            foreach (var e in g)
                foreach (var f in J.Liste(e.Daten, "fotos"))
                {
                    var pfad = cache is null ? null : FotoPfad(cache, e, f);
                    if (cache is not null && !File.Exists(pfad)) continue;
                    aus.Add((aus.Count + 1, e, f, pfad));
                }
        return aus;
    }

    /// <summary>Alle Ereignisse als CSV (Semikolon, UTF-8 mit BOM).</summary>
    public static string ZeitText(Ereignis e) => e.Ortszeit.ToString("yyyy-MM-dd HH:mm:ss", Inv);
}
