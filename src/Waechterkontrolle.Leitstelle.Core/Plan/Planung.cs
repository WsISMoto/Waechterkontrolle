using System.Text.Json.Nodes;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>Wer plant wie oft? (planung, tagesplanung).</summary>
public static class Planung
{
    /// <summary>Dienst einer Tour; ältere Touren ohne „dienst“ werden aus der Art abgeleitet.</summary>
    public static string DienstVon(JsonObject t)
    {
        var d = J.Text(t, "dienst");
        if (PlanerKonstanten.Dienste.Contains(d)) return d;
        return J.Text(t, "art").StartsWith("Tag", StringComparison.Ordinal) ? "Tagesrevier" : "Nachtrevier";
    }

    public static string ArtFuerDienst(string dienst) => dienst == "Tagesrevier" ? "Tag (Sa/So)" : "Nacht";

    public static List<string> WochentageVon(JsonObject t)
    {
        var eigene = J.Liste(t, "wochentage");
        return PlanerKonstanten.Tage.Where(d => eigene.Contains(d)).ToList();
    }

    public static bool IstWochentour(JsonObject t) => J.Liste(t, "wochentage").Count > 0 && !Tagestouren.IstTagestour(t);

    /// <summary>Wochentouren für Wochentag wd (0 = Montag), sortiert nach Dienst, Revier, Name.</summary>
    public static List<JsonObject> TourenAm(IEnumerable<JsonObject> touren, int wd)
    {
        var tag = PlanerKonstanten.Tage[wd];
        return touren
            .Where(t => IstWochentour(t) && J.Liste(t, "wochentage").Contains(tag))
            .OrderBy(t => Array.IndexOf(PlanerKonstanten.Dienste, DienstVon(t)))
            .ThenBy(t => (J.Text(t, "revier") is { Length: > 0 } r ? r : "~").PadLeft(4, '0'), StringComparer.Ordinal)
            .ThenBy(t => J.Text(t, "name").ToLowerInvariant(), StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Je Objekt: wie oft ist es in Touren dieser Gruppe geplant, wie oft soll es? Eine Gruppe (Planvariante) ist abgeschottet:
    /// nur ihre Touren zählen (Touren ohne Gruppe bilden eine eigene). Kontroll-Objekte zählen jeden Eintrag; Objekte nur mit
    /// Verschließen/Aufschließen zählen die Besuche als Maximum aus Verschließ-, Aufschließ- und unmarkierten Einträgen.
    /// liveIds: Einträge (mit Marken) der gerade bearbeiteten Tour; skipId: deren gespeicherter Stand zählt nicht.
    /// </summary>
    public static List<(JsonObject Objekt, int Geplant, int Soll, string Touren)> Berechnen(
        IEnumerable<JsonObject> objekte, IEnumerable<JsonObject> touren, string revier, string art,
        IEnumerable<string>? liveIds = null, string? skipId = null, DateTime? today = null, string? liveName = null, string gruppe = "")
    {
        var alle = new Dictionary<string, int>();
        var zuC = new Dictionary<string, int>();
        var aufC = new Dictionary<string, int>();
        var plainC = new Dictionary<string, int>();
        var namen = new Dictionary<string, List<string>>();
        void Zaehle(string name, IReadOnlyList<string> ids, ICollection<int> zu, ICollection<int> auf)
        {
            var n = name.Trim().Length > 0 ? name.Trim() : "neue Tour";
            for (var i = 0; i < ids.Count; i++)
            {
                var oid = ids[i];
                alle[oid] = alle.GetValueOrDefault(oid) + 1;
                if (zu.Contains(i)) zuC[oid] = zuC.GetValueOrDefault(oid) + 1;
                if (auf.Contains(i)) aufC[oid] = aufC.GetValueOrDefault(oid) + 1;
                if (!zu.Contains(i) && !auf.Contains(i)) plainC[oid] = plainC.GetValueOrDefault(oid) + 1;
                if (!namen.TryGetValue(oid, out var l)) namen[oid] = l = [];
                if (!l.Contains(n)) l.Add(n);
            }
        }

        foreach (var t in touren)
        {
            if ((skipId is not null && J.Text(t, "id") == skipId) || J.Liste(t, "tage").Count > 0) continue;
            var artTour = J.Text(t, "art") is { Length: > 0 } a ? a : "Nacht";
            var revierTour = J.Text(t, "revier");
            if (!string.Equals(J.Text(t, "gruppe").Trim(), gruppe.Trim(), StringComparison.OrdinalIgnoreCase)
                || artTour != art
                || (revier.Length > 0 && revierTour.Length > 0 && revierTour != revier))
                continue;
            Zaehle(J.Text(t, "name"), J.Liste(t, "objekte"), J.Zahlen(t, "verschluss"), J.Zahlen(t, "aufschluss"));
        }

        if (liveIds is not null)
        {
            var (ids, zu, auf) = Marken.InTour(liveIds);
            Zaehle(liveName ?? "", ids, zu, auf);
        }

        var rows = new List<(JsonObject, int, int, string)>();
        foreach (var o in objekte.OrderBy(x => J.Text(x, "id"), StringComparer.Ordinal))
        {
            if (!Tagesplan.Aktiv(o, today)) continue;
            var revierObjekt = J.Text(o, "revier");
            if (revier.Length > 0 && revierObjekt.Length > 0 && revierObjekt != revier) continue;
            var soll = Tagesplan.ObjSoll(o, art);
            if (soll <= 0) continue;
            var id = J.Text(o, "id");
            var geplant = Tagesplan.OhneKontrolle(o)
                ? Math.Max(zuC.GetValueOrDefault(id), Math.Max(aufC.GetValueOrDefault(id), plainC.GetValueOrDefault(id)))
                : alle.GetValueOrDefault(id);
            rows.Add((o, geplant, soll, string.Join(", ", namen.GetValueOrDefault(id) ?? [])));
        }
        return rows;
    }

    /// <summary>
    /// Was braucht ein Objekt an Wochentag wd? → (Besuche, braucht Verschließen, braucht Aufschließen).
    /// Wöchentliche Einträge („pro Woche“) und Sonderaufträge zählen hier nicht.
    /// </summary>
    public static (int Besuche, bool BrauchtZu, bool BrauchtAuf) Tagesbedarf(JsonObject o, int wd, int? monat = null)
    {
        var m = monat ?? DateTime.Now.Month;
        var plan = Tagesplan.Plan(o).Where(e => J.Text(e, "datum").Length == 0).ToList();
        if (plan.Count > 0 && !J.Haken(o, "soll_fest"))
        {
            var sommer = m is >= 4 and <= 10;
            int k = 0, zu = 0, auf = 0;
            foreach (var e in plan)
            {
                var tage = J.Liste(e, "tage");
                if (tage.Count > 0 && !tage.Contains(PlanerKonstanten.Tage[wd])) continue;
                var monate = J.Zahlen(e, "monate");
                if (monate.Count > 0 && !monate.Contains(m)) continue;
                var saison = J.Text(e, "saison");
                if ((saison == "sommer" && !sommer) || (saison == "winter" && sommer)) continue;
                var art = J.Text(e, "art");
                if (art == "K" && J.Text(e, "je") != "Woche")
                {
                    var anzahl = J.Zahl(e, "anzahl", 0);
                    k += anzahl == 0 ? 1 : anzahl;
                }
                else if (art == "zu") zu += 1;
                else if (art == "auf") auf += 1;
            }
            return (Math.Max(k, Math.Max(zu, auf)), zu > 0, auf > 0);
        }

        var besuche = Tagesplan.ObjSoll(o, "Nacht")
                      + (wd >= 5 ? Tagesplan.ObjSoll(o, "Tag (Sa/So)") : 0);
        return (besuche, false, false);
    }

    /// <summary>
    /// Planung eines Wochentags über alle Touren dieses Tages (alle Dienste, alle Reviere).
    /// live: (Tour-ID, Einträge, Wochentage) der Tour im Editor – ersetzt deren gespeicherten Stand.
    /// fehlt: Hinweise wie „🔒 Verschließen“.
    /// </summary>
    public static List<(JsonObject Objekt, int Geplant, int Soll, List<string> Fehlt)> Tagesplanung(
        IEnumerable<JsonObject> objekte, IEnumerable<JsonObject> touren, int wd,
        (string? TourId, IReadOnlyList<string> Eintraege, IReadOnlyList<string> Wochentage)? live = null,
        DateTime? today = null)
    {
        var tage = new List<(List<string> Ids, HashSet<int> Zu, HashSet<int> Auf)>();
        foreach (var t in TourenAm(touren, wd))
        {
            if (live is { } l && l.TourId is not null && J.Text(t, "id") == l.TourId) continue;
            tage.Add((J.Liste(t, "objekte"), J.Zahlen(t, "verschluss").ToHashSet(), J.Zahlen(t, "aufschluss").ToHashSet()));
        }
        if (live is { } vz && vz.Wochentage.Contains(PlanerKonstanten.Tage[wd]))
        {
            var (ids, zu, auf) = Marken.InTour(vz.Eintraege);
            tage.Add((ids, zu.ToHashSet(), auf.ToHashSet()));
        }

        var zaehl = new Dictionary<string, int>();
        var zuC = new Dictionary<string, int>();
        var aufC = new Dictionary<string, int>();
        var hatZu = new HashSet<string>();
        var hatAuf = new HashSet<string>();
        foreach (var (ids, zu, auf) in tage)
        {
            for (var i = 0; i < ids.Count; i++)
            {
                var oid = ids[i];
                zaehl[oid] = zaehl.GetValueOrDefault(oid) + 1;
                if (zu.Contains(i)) { hatZu.Add(oid); zuC[oid] = zuC.GetValueOrDefault(oid) + 1; }
                if (auf.Contains(i)) { hatAuf.Add(oid); aufC[oid] = aufC.GetValueOrDefault(oid) + 1; }
            }
        }

        // Nachttouren vom Vortag schließen am Morgen dieses Tages auf (Sonntagabend-Start → Montag früh)
        foreach (var t in TourenAm(touren, (wd + 6) % 7))
        {
            if (J.Text(t, "art") is { Length: > 0 } a && a != "Nacht") continue;
            if (live is { } l2 && l2.TourId is not null && J.Text(t, "id") == l2.TourId) continue;
            var ids = J.Liste(t, "objekte");
            foreach (var i in J.Zahlen(t, "aufschluss"))
                if (i >= 0 && i < ids.Count) hatAuf.Add(ids[i]);
        }
        if (live is { } vl && vl.Wochentage.Contains(PlanerKonstanten.Tage[(wd + 6) % 7]))
        {
            var (ids, _, auf) = Marken.InTour(vl.Eintraege);
            foreach (var i in auf) if (i >= 0 && i < ids.Count) hatAuf.Add(ids[i]);
        }

        var monat = (today ?? DateTime.Now).Month;
        var rows = new List<(JsonObject, int, int, List<string>)>();
        foreach (var o in objekte.OrderBy(x => J.Text(x, "id"), StringComparer.Ordinal))
        {
            if (!Tagesplan.Aktiv(o, today)) continue;
            var oid = J.Text(o, "id");
            var (soll, brauchtZu, brauchtAuf) = Tagesbedarf(o, wd, monat);
            if (soll <= 0 && !zaehl.ContainsKey(oid)) continue;
            var fehlt = new List<string>();
            if (brauchtZu && !hatZu.Contains(oid)) fehlt.Add("🔒 Verschließen");
            if (brauchtAuf && !hatAuf.Contains(oid)) fehlt.Add("🔓 Aufschließen");
            // reines Zu-/Aufschließen: abends und morgens in zwei Touren ist nicht „2 von 1“ (wie in Berechnen)
            var geplant = zaehl.GetValueOrDefault(oid);
            var marken = Math.Max(zuC.GetValueOrDefault(oid), aufC.GetValueOrDefault(oid));
            if (Tagesplan.OhneKontrolle(o) && marken > 0) geplant = marken;
            rows.Add((o, geplant, soll, fehlt));
        }
        return rows;
    }

    /// <summary>Tage einer Freigabe: das Datum; mit wochenende = das nächste Wochenende ab diesem Datum (Sa + So).</summary>
    public static List<string> FreigabeTage(DateTime start, bool wochenende = false)
    {
        if (!wochenende) return [start.ToString("yyyy-MM-dd")];
        var tageBisSa = (5 - PlanerKonstanten.Wochentag(start) + 7) % 7;
        var sa = start.AddDays(tageBisSa);
        return [sa.ToString("yyyy-MM-dd"), sa.AddDays(1).ToString("yyyy-MM-dd")];
    }
}
