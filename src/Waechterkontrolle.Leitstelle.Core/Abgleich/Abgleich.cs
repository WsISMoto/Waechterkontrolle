using System.Text.Json;
using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>Fehler, dessen Text dem Benutzer angezeigt wird.</summary>
public class PlanerFehler(string text) : Exception(text);

/// <summary>Die Datei wurde in der Nextcloud zwischenzeitlich von einem anderen PC geändert.</summary>
public sealed class KonfliktFehler(string datei) : PlanerFehler($"Die Datei {datei} wurde in der Nextcloud zwischenzeitlich geändert.");

/// <summary>
/// Drei-Wege-Abgleich der Touren (wie im Leitstellen-Programm): Jede Seite merkt sich den zuletzt gemeinsamen
/// Stand (Basis). Was nur hier geändert wurde, wird hochgeladen; was nur ein anderer PC geändert hat, wird übernommen.
/// Hochgeladen wird nur mit passendem ETag (If-Match) – schreibt ein anderer PC gleichzeitig, wird neu gelesen.
/// Von objekte.json werden ausschließlich hier bearbeitete Tagespläne (Feld „plan“) hochgeladen.
/// </summary>
public static partial class Abgleich
{
    public sealed record Ergebnis(
        List<JsonObject> Touren,
        List<JsonObject> Objekte,
        JsonObject Config,
        bool ObjekteGefunden,
        List<string> Konflikte,
        bool Hochgeladen);

    private sealed class Marker
    {
        public static readonly Marker Fehlt = new();
        public static readonly Marker Unbekannt = new();
        public static readonly Marker Null = new();   // JSON null – ein Wert, kein fehlendes Feld
    }

    private static object Wert(JsonObject o, string k) =>
        o.TryGetPropertyValue(k, out var v) ? (object?)v ?? Marker.Null : Marker.Fehlt;

    public static List<JsonObject> MergeListe(List<JsonObject>? basis, IList<JsonObject> lokal,
        IList<JsonObject> remote, List<string>? konflikte = null)
    {
        konflikte ??= [];
        var bm = basis is null ? null : basis.ToDictionary(Schluessel, e => (JsonNode)e);
        var lm = lokal.ToDictionary(Schluessel, e => (JsonNode)e);
        var rm = remote.ToDictionary(Schluessel, e => (JsonNode)e);

        var reihenfolge = rm.Keys.Concat(lm.Keys.Where(k => !rm.ContainsKey(k))).ToList();
        var ergebnis = new List<JsonObject>();
        foreach (var k in reihenfolge)
        {
            object b = bm is null ? Marker.Unbekannt : bm.TryGetValue(k, out var bb) ? bb : Marker.Fehlt;
            object lo = lm.TryGetValue(k, out var l) ? l : Marker.Fehlt;
            object re = rm.TryGetValue(k, out var r) ? r : Marker.Fehlt;

            object v;
            if (GleichWert(lo, re))
            {
                v = lo;
            }
            else if (ReferenceEquals(b, Marker.Unbekannt))
            {
                if (ReferenceEquals(lo, Marker.Fehlt) || ReferenceEquals(re, Marker.Fehlt))
                    v = ReferenceEquals(lo, Marker.Fehlt) ? re : lo;
                else
                    v = MergeDict(Marker.Unbekannt, (JsonObject)lo, (JsonObject)re, konflikte, k);
            }
            else if (GleichWert(lo, b))
            {
                v = re;
            }
            else if (GleichWert(re, b))
            {
                v = lo;
            }
            else if (ReferenceEquals(lo, Marker.Fehlt) || ReferenceEquals(re, Marker.Fehlt))
            {
                // hier gelöscht, dort geändert: die Änderung bleibt erhalten
                v = ReferenceEquals(lo, Marker.Fehlt) ? re : lo;
            }
            else if (ReferenceEquals(b, Marker.Fehlt) || lo is not JsonObject || re is not JsonObject)
            {
                v = lo is JsonObject loObj && re is JsonObject reObj
                    ? MergeDict(Marker.Unbekannt, loObj, reObj, konflikte, k)
                    : lo;
            }
            else
            {
                v = MergeDict((JsonObject)b, (JsonObject)lo, (JsonObject)re, konflikte, k);
            }

            if (!ReferenceEquals(v, Marker.Fehlt)) ergebnis.Add((JsonObject)v);
        }
        return ergebnis;
    }

    private static bool GleichWert(object a, object b) => (a, b) switch
    {
        (Marker ma, Marker mb) => ReferenceEquals(ma, mb),
        (JsonNode na, JsonNode nb) => J.Gleich(na, nb),
        _ => false,
    };

    private static bool Leer(object v)
    {
        if (ReferenceEquals(v, Marker.Fehlt) || ReferenceEquals(v, Marker.Null)) return true;
        if (v is JsonValue w && w.GetValueKind() == JsonValueKind.Number) return false;
        return v is JsonNode n && J.IstLeer(n);
    }

    private static object MergeWert(object b, object lo, object re, List<string> konflikte, string wo)
    {
        if (GleichWert(lo, re)) return lo;
        if (ReferenceEquals(b, Marker.Unbekannt))
        {
            if (Leer(lo)) return re;
            if (Leer(re)) return lo;
            return re;
        }
        if (GleichWert(lo, b)) return re;
        if (GleichWert(re, b)) return lo;
        konflikte.Add(wo);
        return lo;
    }

    private static object MergeDict(object b, JsonObject lo, JsonObject re, List<string> konflikte, string wo)
    {
        var ergebnis = new JsonObject();
        var schluessel = re.Select(k => k.Key)
            .Concat(lo.Select(k => k.Key).Where(k => !re.ContainsKey(k)));
        foreach (var k in schluessel)
        {
            object bk = ReferenceEquals(b, Marker.Unbekannt)
                ? Marker.Unbekannt
                : b is JsonObject bo ? Wert(bo, k) : Marker.Fehlt;

            var wert = MergeWert(bk, Wert(lo, k), Wert(re, k), konflikte, $"{wo}.{k}");
            if (ReferenceEquals(wert, Marker.Null)) ergebnis[k] = null;
            else if (!ReferenceEquals(wert, Marker.Fehlt)) ergebnis[k] = ((JsonNode)wert).DeepClone();
        }
        return ergebnis;
    }

    private static string Schluessel(JsonObject e) =>
        e.TryGetPropertyValue("id", out var v) && v is not null ? J.Text(e, "id") : J.Kanonisch(e);

    /// <summary>Welche Tagespläne wurden hier geändert? → {Objekt-ID: neuer Plan}</summary>
    public static Dictionary<string, List<JsonObject>> PlanAenderungen(
        IEnumerable<JsonObject>? basis, IEnumerable<JsonObject>? lokal)
    {
        var alt = new Dictionary<string, string>();
        foreach (var o in basis ?? [])
            if (o is not null) alt[J.Text(o, "id")] = J.Kanonisch(J.Array(o, "plan"));

        var aenderungen = new Dictionary<string, List<JsonObject>>();
        foreach (var o in lokal ?? [])
        {
            if (o is null) continue;
            var id = J.Text(o, "id");
            if (!alt.TryGetValue(id, out var stand)) continue;
            if (J.Kanonisch(J.Array(o, "plan")) != stand) aenderungen[id] = Tagesplan.Plan(o);
        }
        return aenderungen;
    }

    /// <summary>
    /// Hier geänderte Tagespläne in die Objektliste der Nextcloud übernehmen – NUR das Feld „plan“.
    /// Objekte, die inzwischen gelöscht wurden, bleiben gelöscht.
    /// </summary>
    public static List<JsonObject> PlanAnwenden(IEnumerable<JsonObject> remote,
        IReadOnlyDictionary<string, List<JsonObject>> aenderungen,
        IEnumerable<JsonObject>? basis, List<string> konflikte)
    {
        var alt = new Dictionary<string, string>();
        foreach (var o in basis ?? [])
            if (o is not null) alt[J.Text(o, "id")] = J.Kanonisch(J.Array(o, "plan"));

        var ergebnis = remote.Select(o => (JsonObject)o.DeepClone()).ToList();
        foreach (var o in ergebnis)
        {
            var id = J.Text(o, "id");
            if (!aenderungen.TryGetValue(id, out var neu)) continue;
            var neuArray = J.AlsArray(neu);
            if (J.Gleich(J.Array(o, "plan"), neuArray)) continue;
            if (alt.TryGetValue(id, out var stand) && J.Kanonisch(J.Array(o, "plan")) != stand)
                konflikte.Add($"{id}.plan");
            o["plan"] = neuArray;
        }
        return ergebnis;
    }

    private static List<JsonObject> LiesListe(byte[]? roh, string name)
    {
        if (roh is null || roh.Length == 0) return [];
        try
        {
            var knoten = JsonNode.Parse(roh);
            if (knoten is JsonArray) return J.ObjektListe(knoten);
        }
        catch (JsonException)
        {
            // unten als beschädigt gemeldet
        }
        throw new PlanerFehler($"{name} in der Nextcloud ist beschädigt und wird nicht überschrieben.");
    }

    private static JsonObject LiesObjekt(byte[]? roh, string name)
    {
        if (roh is null || roh.Length == 0) return new JsonObject();
        try
        {
            if (JsonNode.Parse(roh) is JsonObject o) return o;
        }
        catch (JsonException)
        {
            // unten als beschädigt gemeldet
        }
        throw new PlanerFehler($"{name} in der Nextcloud hat ein unerwartetes Format und wird nicht überschrieben.");
    }

    /// <summary>
    /// Touren mit der Nextcloud abgleichen. Von objekte.json werden nur hier bearbeitete Tagespläne
    /// (Feld „plan“) hochgeladen; alles andere an den Objekten und config.json wird nur gelesen.
    /// </summary>
    public static Ergebnis Sync(Dav dav, IList<JsonObject> touren, List<JsonObject>? basis,
        IList<JsonObject>? objekteLokal = null, List<JsonObject>? objekteBasis = null, int versuche = 3)
    {
        var aenderungen = objekteBasis is not null
            ? PlanAenderungen(objekteBasis, objekteLokal)
            : [];

        for (var versuch = 0; versuch < versuche; versuch++)
        {
            var (rohObjekte, etagObjekte) = dav.Lesen("objekte.json");
            var objekte = LiesListe(rohObjekte, "objekte.json");
            var config = LiesObjekt(dav.Get("config.json"), "config.json");
            var (rohTouren, etagTouren) = dav.Lesen("touren.json");
            var remote = LiesListe(rohTouren, "touren.json");

            var konflikte = new List<string>();
            var hochgeladen = false;

            if (aenderungen.Count > 0 && rohObjekte is not null)   // objekte.json wird nie neu angelegt, nur geändert
            {
                var neuObjekte = PlanAnwenden(objekte, aenderungen, objekteBasis, konflikte);
                if (!J.GleichFolge(neuObjekte, objekte))
                {
                    try
                    {
                        dav.Schreiben("objekte.json", Jsonhife.Serialisieren(J.AlsArray(neuObjekte)),
                            nurWennETag: etagObjekte);
                        hochgeladen = true;
                    }
                    catch (KonfliktFehler)
                    {
                        continue;
                    }
                    objekte = neuObjekte;
                }
            }

            // Datei fehlt oder ist leer: kein „alles gelöscht“ – der Stand dieses PCs bleibt und wird wieder hochgeladen
            var zusammengefuehrt = MergeListe(rohTouren is { Length: > 0 } ? basis : null, touren, remote, konflikte);
            if (!J.GleichFolge(zusammengefuehrt, remote) || (rohTouren is null && zusammengefuehrt.Count > 0))
            {
                try
                {
                    dav.Schreiben("touren.json", Jsonhife.Serialisieren(J.AlsArray(zusammengefuehrt)),
                        nurWennETag: etagTouren, nurWennNeu: rohTouren is null);
                    hochgeladen = true;
                }
                catch (KonfliktFehler)
                {
                    aenderungen.Clear();        // Tagespläne sind schon oben – jetzt nur noch die Touren
                    objekteBasis = null;
                    continue;
                }
            }

            return new Ergebnis(zusammengefuehrt, objekte, config, rohObjekte is not null, konflikte, hochgeladen);
        }

        throw new PlanerFehler("Die Touren werden gerade von einem anderen PC geändert – nächster Versuch beim nächsten Abgleich.");
    }
}
