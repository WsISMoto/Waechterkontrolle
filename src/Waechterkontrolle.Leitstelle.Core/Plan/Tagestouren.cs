using System.Globalization;
using System.Text.Json.Nodes;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>
/// Eine Tagestour fasst alle Touren eines Reviers (einer Art) für bestimmte Tage zusammen und ist freigegeben:
/// Feld „tage“ (ISO-Daten), „quelle“ (IDs der Touren), „freigegeben“ (Zeitpunkt). Die App zeigt nur noch die
/// heute gültigen Tagestouren (Nachttouren bis 12 Uhr des Folgetags). Touren ohne „tage“ sind Vorlagen.
/// </summary>
public static class Tagestouren
{
    public static bool IstTagestour(JsonObject t) => J.Liste(t, "tage").Count > 0;

    /// <summary>Touren ohne feste Tage – Wochentouren („wochentage“) sind schon fest eingeplant.</summary>
    public static List<JsonObject> Vorlagen(IEnumerable<JsonObject> touren) =>
        touren.Where(t => !IstTagestour(t) && J.Liste(t, "wochentage").Count == 0).ToList();

    public static string Id(IReadOnlyList<string> tage, string art, string revier) =>
        $"tag-{tage[0]}-{(art == "Nacht" ? "n" : "t")}-{(revier.Length > 0 ? revier : "alle")}";

    public static string Name(IReadOnlyList<string> tage, string art, string revier)
    {
        var ds = tage.OrderBy(x => x, StringComparer.Ordinal)
            .Select(x => DateTime.ParseExact(x, "yyyy-MM-dd", CultureInfo.InvariantCulture))
            .ToList();
        string Wt(DateTime d) => PlanerKonstanten.Tage[PlanerKonstanten.Wochentag(d)];
        var tag = ds.Count == 1
            ? $"{Wt(ds[0])} {ds[0].ToString("dd.MM.", CultureInfo.InvariantCulture)}"
            : $"{string.Join("/", ds.Select(Wt))} {ds[0].ToString("dd.", CultureInfo.InvariantCulture)}–{ds[^1].ToString("dd.MM.", CultureInfo.InvariantCulture)}";
        return $"{(art == "Nacht" ? "Nacht" : "Tag")} {tag} · {(revier.Length > 0 ? "Revier " + revier : "alle Reviere")}";
    }

    /// <summary>Welche Tagestouren würden entstehen? → (Revier, Vorlagen, Einträge mit Markierungen)</summary>
    public static List<(string Revier, List<JsonObject> Quellen, List<string> Eintraege)> Vorschau(
        IEnumerable<JsonObject> touren, string art)
    {
        var gruppen = new Dictionary<string, List<JsonObject>>();
        foreach (var t in Vorlagen(touren))
        {
            var artTour = J.Text(t, "art") is { Length: > 0 } a ? a : "Nacht";
            if (artTour != art || J.Liste(t, "objekte").Count == 0) continue;
            var rev = J.Text(t, "revier");
            if (!gruppen.TryGetValue(rev, out var liste)) gruppen[rev] = liste = [];
            liste.Add(t);
        }

        var ergebnis = new List<(string, List<JsonObject>, List<string>)>();
        foreach (var rev in gruppen.Keys
                     .OrderBy(k => k.Length == 0 ? 1 : 0)
                     .ThenBy(k => k.PadLeft(4, '0'), StringComparer.Ordinal))
        {
            var quellen = gruppen[rev];
            var eintraege = new List<string>();
            var schon = new HashSet<string>();
            foreach (var t in quellen)
            {
                foreach (var e in Marken.AusTour(t))
                {
                    var (oid, zu, auf) = Marken.Split(e);
                    if (schon.Contains(oid))
                    {
                        // in einer anderen Tour schon dabei: nur die Markierungen und Infos übernehmen
                        for (var i = 0; i < eintraege.Count; i++)
                        {
                            var (xo, xz, xa) = Marken.Split(eintraege[i]);
                            if (xo == oid)
                            {
                                var infos = new[] { Marken.Info(eintraege[i]), Marken.Info(e) }.Where(x => x.Length > 0).Distinct();
                                eintraege[i] = Marken.MitInfo(Marken.Mit(xo, xz || zu, xa || auf), string.Join(" · ", infos));
                                break;
                            }
                        }
                        continue;
                    }
                    eintraege.Add(e);
                }
                schon.UnionWith(J.Liste(t, "objekte"));
            }
            ergebnis.Add((rev, quellen, eintraege));
        }
        return ergebnis;
    }

    /// <summary>
    /// Je Revier eine Tagestour aus allen Vorlagen bilden und freigeben (gleiche Tage/Art/Revier → ersetzt).
    /// Ändert <paramref name="touren"/>. → Liste der neuen/geänderten Tagestouren.
    /// </summary>
    public static List<JsonObject> Freigeben(List<JsonObject> touren, IReadOnlyList<string> tage, string art,
        DateTime? jetzt = null)
    {
        var sortiert = tage.OrderBy(x => x, StringComparer.Ordinal).ToList();
        var zeit = (jetzt ?? DateTime.Now).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        var neu = new List<JsonObject>();
        foreach (var (rev, quellen, eintraege) in Vorschau(touren, art))
        {
            var (ids, zu, auf) = Marken.InTour(eintraege);
            var tid = Id(sortiert, art, rev);
            var t = touren.FirstOrDefault(x => J.Text(x, "id") == tid);
            if (t is null)
            {
                t = new JsonObject { ["id"] = tid };
                touren.Add(t);
            }
            J.Setzen(t, "name", Name(sortiert, art, rev));
            J.Setzen(t, "revier", rev);
            J.Setzen(t, "art", art);
            t["objekte"] = new JsonArray(ids.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray());
            t["verschluss"] = new JsonArray(zu.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray());
            t["aufschluss"] = new JsonArray(auf.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray());
            Marken.InfosSetzen(t, eintraege);
            t["tage"] = new JsonArray(sortiert.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
            t["quelle"] = new JsonArray(quellen.Select(q => (JsonNode?)JsonValue.Create(J.Text(q, "id"))).ToArray());
            J.Setzen(t, "freigegeben", zeit);
            neu.Add(t);
        }
        return neu;
    }

    /// <summary>
    /// Ausgewählte Touren (Vorlagen) einzeln für mehrere Tage freigeben – jede behält ihren Namen (N1, S1 …), nichts wird zusammengefasst.
    /// Bestehende Tagestouren derselben Vorlage verlieren die überschneidenden Tage (leer → entfernt). → neue Tagestouren.
    /// </summary>
    public static List<JsonObject> FreigebenAuswahl(List<JsonObject> touren, IEnumerable<string> tourIds, IReadOnlyList<string> tage, DateTime? jetzt = null)
    {
        var tageNeu = tage.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        if (tageNeu.Count == 0) throw new PlanerFehler("Bitte mindestens einen Tag wählen.");
        var zeit = (jetzt ?? DateTime.Now).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        var neu = new List<JsonObject>();
        foreach (var id in tourIds.Distinct())
        {
            var quelle = Vorlagen(touren).FirstOrDefault(t => J.Text(t, "id") == id);
            if (quelle is null) continue;
            foreach (var alt in touren.Where(t => IstTagestour(t) && J.Liste(t, "quelle").Contains(id)).ToList())
            {
                var rest = J.Liste(alt, "tage").Where(d => !tageNeu.Contains(d)).ToList();
                if (rest.Count == 0) touren.Remove(alt);
                else alt["tage"] = new JsonArray(rest.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
            }
            var tid = $"tag-{tageNeu[0]}-{tageNeu[^1]}-{id}";
            while (touren.Any(t => J.Text(t, "id") == tid)) tid += "x";
            var t = new JsonObject { ["id"] = tid };
            foreach (var k in new[] { "name", "revier", "art", "dienst", "gruppe" }) if (quelle[k] is { } v) t[k] = v.DeepClone();
            foreach (var k in new[] { "objekte", "verschluss", "aufschluss" }) t[k] = quelle[k]?.DeepClone() ?? new JsonArray();
            if (quelle["infos"] is { } infos) t["infos"] = infos.DeepClone();
            t["tage"] = new JsonArray(tageNeu.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
            t["quelle"] = new JsonArray((JsonNode?)JsonValue.Create(id));
            t["freigegeben"] = zeit;
            touren.Add(t);
            neu.Add(t);
        }
        return neu;
    }

    /// <summary>Tagestouren, deren letzter Tag länger als <paramref name="tageHalten"/> Tage zurückliegt, entfernen.</summary>
    public static int Aufraeumen(List<JsonObject> touren, DateTime? heute = null, int tageHalten = 3)
    {
        var grenze = ((heute ?? DateTime.Today).Date.AddDays(-tageHalten)).ToString("yyyy-MM-dd");
        var alt = touren.Where(t => IstTagestour(t) && J.Liste(t, "tage").Max(x => x) is { } m && string.CompareOrdinal(m, grenze) < 0).ToList();
        foreach (var t in alt) touren.Remove(t);
        return alt.Count;
    }
}
