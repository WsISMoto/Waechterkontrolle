using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>
/// Stopps einer Tour. Ein Eintrag ist die Objekt-ID mit Markierungen: „1201!“ = an diesem Stopp verschließen,
/// „1001+“ = aufschließen, „1201!+“ = beides. Gespeichert wird im JSON getrennt (objekte + verschluss/aufschluss).
/// Hinter <see cref="InfoTrenner"/> steht die Info für den Fahrer an diesem Stopp (JSON: infos).
/// </summary>
public static partial class Marken
{
    [GeneratedRegex(@"[,;\n]+")]
    private static partial Regex Trenner();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Leerraum();

    /// <summary>„1201!+“ → („1201“, true, true).</summary>
    public static (string Id, bool Zu, bool Auf) Split(string s)
    {
        var t = (s ?? "").Split(InfoTrenner)[0].TrimEnd();
        var zu = false;
        var auf = false;
        while (t.Length > 0 && (t[^1] == '!' || t[^1] == '+'))
        {
            if (t[^1] == '!') zu = true;
            else auf = true;
            t = t[..^1].TrimEnd();
        }
        return (t, zu, auf);
    }

    public static string Mit(string id, bool zu = false, bool auf = false) =>
        id + (zu ? "!" : "") + (auf ? "+" : "");

    public static string Toggle(string eintrag, char zeichen)
    {
        var (id, zu, auf) = Split(eintrag);
        return MitInfo(Mit(id, zeichen == '!' ? !zu : zu, zeichen == '+' ? !auf : auf), Info(eintrag));
    }

    /// <summary>Einträge des Editors aus der gespeicherten Tour.</summary>
    public static List<string> AusTour(JsonObject tour)
    {
        var zu = J.Zahlen(tour, "verschluss").ToHashSet();
        var auf = J.Zahlen(tour, "aufschluss").ToHashSet();
        var infos = Infos(tour);
        return J.Liste(tour, "objekte").Select((id, i) => MitInfo(Mit(id, zu.Contains(i), auf.Contains(i)), infos.GetValueOrDefault(i, ""))).ToList();
    }

    /// <summary>→ (IDs, Indizes verschließen, Indizes aufschließen)</summary>
    public static (List<string> Ids, List<int> Zu, List<int> Auf) InTour(IEnumerable<string> eintraege)
    {
        var ids = new List<string>();
        var zu = new List<int>();
        var auf = new List<int>();
        var i = 0;
        foreach (var e in eintraege)
        {
            var (id, z, a) = Split(e);
            ids.Add(id);
            if (z) zu.Add(i);
            if (a) auf.Add(i);
            i++;
        }
        return (ids, zu, auf);
    }

    /// <summary>
    /// „1201,1204,1201,137“ → (IDs in Reihenfolge, unbekannte). Mehrfach genannte IDs bleiben erhalten
    /// (= mehrfach anfahren); fehlende führende Nullen werden ergänzt, wenn die ID eindeutig ist.
    /// </summary>
    public static (List<string> Ids, List<string> Unbekannt) ParseIds(string text, IEnumerable<string> bekannteIds)
    {
        var bekannt = bekannteIds.ToList();
        var ohneNullen = new Dictionary<string, List<string>>();
        foreach (var k in bekannt)
        {
            var s = k.TrimStart('0');
            if (!ohneNullen.TryGetValue(s, out var liste)) ohneNullen[s] = liste = [];
            liste.Add(k);
        }

        string? Aufloesen(string t)
        {
            if (bekannt.Contains(t)) return t;
            var s = t.TrimStart('0');
            return ohneNullen.TryGetValue(s, out var liste) && liste.Count == 1 ? liste[0] : null;
        }

        var ids = new List<string>();
        var unbekannt = new List<string>();
        foreach (var roh in Trenner().Split(text))
        {
            var t = roh.Trim();
            if (t.Length == 0) continue;
            t = Leerraum().Replace(t, " ");
            var r = Aufloesen(t);
            if (r is not null) { ids.Add(r); continue; }
            var teile = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (teile.Length > 1)
            {
                foreach (var q in teile)
                {
                    var rq = Aufloesen(q);
                    if (rq is not null) ids.Add(rq);
                    else unbekannt.Add(q);
                }
            }
            else
            {
                unbekannt.Add(t);
            }
        }
        return (ids, unbekannt);
    }

    /// <summary>Wie <see cref="ParseIds"/>, aber „1201!“ / „1201+“ bleiben als Markierung erhalten.</summary>
    public static (List<string> Eintraege, List<string> Unbekannt) ParseEintraege(string text, IEnumerable<string> bekannteIds)
    {
        var eintraege = new List<string>();
        var unbekannt = new List<string>();
        foreach (var roh in Trenner().Split(text))
        {
            var tok = roh.Trim();
            if (tok.Length == 0) continue;
            var (id, zu, auf) = Split(tok);
            var (ids, unk) = ParseIds(id, bekannteIds);
            eintraege.AddRange(ids.Select(i => Mit(i, zu, auf)));
            unbekannt.AddRange(unk);
        }
        return (eintraege, unbekannt);
    }

    public static string NeueTourId() => $"t{(long)(DateTime.UtcNow - DateTime.UnixEpoch).TotalMilliseconds}";
}

public static partial class Marken
{
    /// <summary>Stopps mit diesen Objekt-IDs aus der Tour nehmen; die Markierungen (verschluss/aufschluss) wandern mit.</summary>
    public static void AusTourEntfernen(JsonObject tour, ISet<string> oids)
    {
        var ids = J.Liste(tour, "objekte");
        var infos = Infos(tour);
        var behalten = Enumerable.Range(0, ids.Count).Where(i => !oids.Contains(ids[i])).ToList();
        foreach (var key in new[] { "verschluss", "aufschluss" })
        {
            if (!tour.ContainsKey(key)) continue;
            var marks = J.Zahlen(tour, key).ToHashSet();
            tour[key] = new JsonArray(behalten.Select((alt, neu) => (alt, neu)).Where(p => marks.Contains(p.alt)).Select(p => (JsonNode)JsonValue.Create(p.neu)!).ToArray());
        }
        tour["objekte"] = new JsonArray(behalten.Select(i => (JsonNode)JsonValue.Create(ids[i])!).ToArray());
        InfosSetzen(tour, behalten.Select(i => MitInfo(ids[i], infos.GetValueOrDefault(i, ""))));
    }
}

/// <summary>
/// Info für den Fahrer an einem einzelnen Stopp („hier aufteilen“, „Haus bewohnt“). Im JSON der Tour:
/// <c>infos: [{ "stopp": 2, "id": "1201", "text": "…" }]</c>, stopp = Index in „objekte“.
/// </summary>
public static partial class Marken
{
    public const char InfoTrenner = '\u001F';

    public static string Info(string eintrag) => eintrag.IndexOf(InfoTrenner) is var i and >= 0 ? eintrag[(i + 1)..] : "";

    /// <summary>Info am Eintrag setzen (leer = entfernen); Zeilenumbrüche werden zu Leerzeichen.</summary>
    public static string MitInfo(string eintrag, string info)
    {
        var ohne = eintrag.Split(InfoTrenner)[0];
        var text = Leerraum().Replace(info, " ").Trim();
        return text.Length > 0 ? ohne + InfoTrenner + text : ohne;
    }

    /// <summary>
    /// Infos der gespeicherten Tour: Index → Text. Passt die ID nicht mehr zum Stopp (ältere Programmversion hat die
    /// Reihenfolge geändert), wird die Info weggelassen statt beim falschen Objekt gezeigt.
    /// </summary>
    public static Dictionary<int, string> Infos(JsonObject tour)
    {
        var ids = J.Liste(tour, "objekte");
        var infos = new Dictionary<int, string>();
        foreach (var e in J.ObjektListe(tour["infos"]))
        {
            var i = J.Zahl(e, "stopp", -1);
            if (i >= 0 && i < ids.Count && ids[i] == J.Text(e, "id") && J.Text(e, "text").Length > 0) infos[i] = J.Text(e, "text");
        }
        return infos;
    }

    /// <summary>Infos der Einträge in die Tour schreiben; ohne Infos entfällt das Feld.</summary>
    public static void InfosSetzen(JsonObject tour, IEnumerable<string> eintraege)
    {
        var infos = eintraege.Select((e, i) => (Id: Split(e).Id, Text: Info(e), Stopp: i)).Where(x => x.Text.Length > 0)
            .Select(x => (JsonNode)new JsonObject { ["stopp"] = x.Stopp, ["id"] = x.Id, ["text"] = x.Text }).ToArray();
        if (infos.Length > 0) tour["infos"] = new JsonArray(infos);
        else tour.Remove("infos");
    }

    /// <summary>Nach „IDs eingeben“ (Text ohne Infos): der n-te Stopp eines Objekts behält die Info des bisherigen n-ten Stopps.</summary>
    public static List<string> InfosUebernehmen(IEnumerable<string> alt, IEnumerable<string> neu)
    {
        var vorrat = alt.GroupBy(e => Split(e).Id).ToDictionary(g => g.Key, g => new Queue<string>(g.Select(Info)));
        return neu.Select(e => vorrat.TryGetValue(Split(e).Id, out var q) && q.Count > 0 ? MitInfo(e, q.Dequeue()) : e).ToList();
    }
}
