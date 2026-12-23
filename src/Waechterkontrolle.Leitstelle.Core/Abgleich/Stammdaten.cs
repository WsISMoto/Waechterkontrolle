using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>
/// Abgleich zwischen mehreren Leitstellen-PCs: Status (gesichtet/gemailt/Korrektur) je Feld nach Zeitstempel,
/// Stammdaten (Objekte, Touren, Konfiguration) per Drei-Wege-Abgleich. Das Dateiformat bleibt gleich – die App liest dieselben Dateien.
/// </summary>
public static partial class Abgleich
{
    public const string StatusRemote = "leitstelle-status.json";
    public static readonly string[] Daten = ["objekte", "touren", "config"];

    private static double Jetzt() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    /// <summary>Status-Felder eines Ereignisses setzen und mit Zeitstempel versehen.</summary>
    public static void StatusSetzen(JsonObject status, string eid, params (string Feld, JsonNode? Wert)[] felder)
    {
        if (status[eid] is not JsonObject st) status[eid] = st = new JsonObject();
        if (st["_ts"] is not JsonObject ts) st["_ts"] = ts = new JsonObject();
        foreach (var (k, v) in felder)
        {
            st[k] = v?.DeepClone();
            ts[k] = Jetzt();
        }
    }

    private static double Zeit(JsonObject? ts, string k) => ts?[k] is JsonValue v && v.TryGetValue<double>(out var d) ? d : 0;

    /// <summary>Zwei Status-Stände zusammenführen; je Feld gewinnt der neuere Zeitstempel (gleich/ohne Zeitstempel: a).</summary>
    public static JsonObject StatusMerge(JsonObject a, JsonObject b)
    {
        var aus = new JsonObject();
        foreach (var eid in a.Select(p => p.Key).Concat(b.Select(p => p.Key).Where(k => !a.ContainsKey(k))))
        {
            var x = a[eid] as JsonObject ?? new JsonObject();
            var y = b[eid] as JsonObject ?? new JsonObject();
            var tx = x["_ts"] as JsonObject; var ty = y["_ts"] as JsonObject;
            var m = new JsonObject(); var tm = new JsonObject();
            var felder = x.Select(p => p.Key).Concat(y.Select(p => p.Key)).Where(k => k != "_ts").Distinct();
            foreach (var k in felder)
            {
                bool vonX = x.ContainsKey(k) && !y.ContainsKey(k) || x.ContainsKey(k) && y.ContainsKey(k) && !(Zeit(ty, k) > Zeit(tx, k));
                m[k] = (vonX ? x[k] : y[k])?.DeepClone();
                var t = (vonX ? tx : ty)?[k];
                if (t is JsonValue tv && tv.TryGetValue<double>(out var d) && d != 0) tm[k] = t.DeepClone();
            }
            if (tm.Count > 0) m["_ts"] = tm;
            aus[eid] = m;
        }
        return aus;
    }

    /// <summary>Status mit der Nextcloud abgleichen. Ein unlesbarer Remote-Stand wird nie überschrieben.</summary>
    public static JsonObject StatusSync(Dav dav, JsonObject lokal)
    {
        var raw = dav.Get(StatusRemote);
        JsonObject remote = new();
        if (raw is { Length: > 0 })
        {
            JsonNode? n;
            try { n = JsonNode.Parse(Encoding.UTF8.GetString(raw)); }
            catch (JsonException) { throw new PlanerFehler("Die Statusdatei in Nextcloud ist beschädigt oder kein gültiges UTF-8-JSON. Sie wurde aus Sicherheitsgründen nicht überschrieben."); }
            remote = n as JsonObject ?? throw new PlanerFehler("Die Statusdatei in Nextcloud enthält kein JSON-Objekt und wurde nicht überschrieben.");
        }
        var zusammen = StatusMerge(lokal, remote);
        if (!J.Gleich(zusammen, remote)) dav.Schreiben(StatusRemote, Jsonhife.Serialisieren(zusammen));
        return zusammen;
    }

    /// <summary>Konfiguration zusammenführen. Der QR-Schlüssel der Nextcloud gewinnt immer (sonst passen gedruckte QR-Codes nicht).</summary>
    public static JsonObject MergeConfig(JsonObject? basis, JsonObject lokal, JsonObject remote, List<string>? konflikte = null)
    {
        konflikte ??= [];
        var ergebnis = new JsonObject();
        var schluessel = remote.Select(k => k.Key).Concat(lokal.Select(k => k.Key).Where(k => !remote.ContainsKey(k)));
        foreach (var k in schluessel)
        {
            object bk = basis is null ? Marker.Unbekannt : Wert(basis, k);
            object lk = Wert(lokal, k), rk = Wert(remote, k);
            var v = k == "qrKey" && !Leer(rk) ? rk : MergeWert(bk, lk, rk, konflikte, k);
            if (ReferenceEquals(v, Marker.Null)) ergebnis[k] = null;
            else if (!ReferenceEquals(v, Marker.Fehlt)) ergebnis[k] = ((JsonNode)v).DeepClone();
        }
        return ergebnis;
    }

    /// <summary>Alle Stammdaten zusammenführen. <paramref name="basis"/> null = keine Basis bekannt.</summary>
    public static (List<JsonObject> Objekte, List<JsonObject> Touren, JsonObject Config) MergeDaten(
        (List<JsonObject> Objekte, List<JsonObject> Touren, JsonObject Config)? basis,
        (List<JsonObject> Objekte, List<JsonObject> Touren, JsonObject Config) lokal,
        (List<JsonObject> Objekte, List<JsonObject> Touren, JsonObject Config) remote, List<string>? konflikte = null)
    {
        konflikte ??= [];
        return (MergeListe(basis?.Objekte, lokal.Objekte, remote.Objekte, konflikte),
                MergeListe(basis?.Touren, lokal.Touren, remote.Touren, konflikte),
                MergeConfig(basis?.Config, lokal.Config, remote.Config, konflikte));
    }

    /// <summary>
    /// Stammdaten mit der Nextcloud abgleichen. Hochgeladen wird nur, wenn die Datei seit dem Lesen unverändert ist (ETag);
    /// schreibt ein anderer PC gleichzeitig, wird neu gelesen und neu zusammengeführt.
    /// </summary>
    public static (List<JsonObject> Objekte, List<JsonObject> Touren, JsonObject Config, List<string> Konflikte, List<string> Hochgeladen) DatenSync(
        Dav dav, (List<JsonObject> Objekte, List<JsonObject> Touren, JsonObject Config) lokal,
        (List<JsonObject> Objekte, List<JsonObject> Touren, JsonObject Config)? basis, int versuche = 3)
    {
        for (var v = 0; v < versuche; v++)
        {
            var listen = new Dictionary<string, List<JsonObject>>();
            JsonObject remoteConfig = new();
            var etags = new Dictionary<string, string?>(); var da = new Dictionary<string, bool>();
            foreach (var f in Daten)
            {
                var (raw, etag) = dav.Lesen($"{f}.json");
                etags[f] = etag; da[f] = raw is not null;
                if (raw is null || Encoding.UTF8.GetString(raw).Trim().Length == 0) continue;
                JsonNode? n;
                try { n = JsonNode.Parse(Encoding.UTF8.GetString(raw).TrimStart('\uFEFF')); }
                catch (JsonException) { throw new PlanerFehler($"{f}.json in der Nextcloud ist beschädigt und wird nicht überschrieben."); }
                if (f == "config") remoteConfig = n as JsonObject ?? throw new PlanerFehler($"{f}.json in der Nextcloud hat ein unerwartetes Format und wird nicht überschrieben.");
                else listen[f] = (n as JsonArray ?? throw new PlanerFehler($"{f}.json in der Nextcloud hat ein unerwartetes Format und wird nicht überschrieben.")).OfType<JsonObject>().ToList();
            }
            var remote = (listen.GetValueOrDefault("objekte") ?? [], listen.GetValueOrDefault("touren") ?? [], remoteConfig);
            var konflikte = new List<string>();
            // Datei fehlt oder ist leer: kein „alles gelöscht“ – der Stand dieses PCs bleibt und wird wieder hochgeladen
            var m = (Objekte: MergeListe(listen.ContainsKey("objekte") ? basis?.Objekte : null, lokal.Objekte, remote.Item1, konflikte),
                Touren: MergeListe(listen.ContainsKey("touren") ? basis?.Touren : null, lokal.Touren, remote.Item2, konflikte),
                Config: MergeConfig(remoteConfig.Count > 0 ? basis?.Config : null, lokal.Config, remote.Item3, konflikte));
            var hoch = new List<string>();
            try
            {
                foreach (var f in Daten)
                {
                    JsonNode neu = f == "objekte" ? J.AlsArray(m.Objekte) : f == "touren" ? J.AlsArray(m.Touren) : m.Config;
                    JsonNode alt = f == "objekte" ? J.AlsArray(remote.Item1) : f == "touren" ? J.AlsArray(remote.Item2) : remote.Item3;
                    if (J.Gleich(neu, alt) && da[f]) continue;
                    if (!da[f] && J.IstLeer(neu)) continue;
                    dav.Schreiben($"{f}.json", Jsonhife.Serialisieren(neu), nurWennETag: etags[f], nurWennNeu: !da[f]);
                    hoch.Add(f);
                }
            }
            catch (KonfliktFehler) { continue; }
            return (m.Objekte, m.Touren, m.Config, konflikte, hoch);
        }
        throw new PlanerFehler("Die Stammdaten werden gerade von einem anderen PC geändert – nächster Versuch beim nächsten Abgleich.");
    }
}
