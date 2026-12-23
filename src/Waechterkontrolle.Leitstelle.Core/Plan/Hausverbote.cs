using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;
using Waechterkontrolle.Leitstelle.Core.Wachbuch;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>
/// Hausverbote (Nextcloud <c>Hausverbote/&lt;id&gt;.json</c> und Fotos <c>&lt;id&gt;_&lt;n&gt;.jpg</c>), nur bei Objekten mit „hausverbote“.
/// Nach Ablauf („bis“ einschließlich) löscht jedes Programm den Eintrag samt Fotos (Datenschutz).
/// Beim Speichern erst JSON, dann Fotos – ein Foto ohne JSON ist immer ein Überbleibsel.
/// </summary>
public static class Hausverbote
{
    public const string Ordner = "Hausverbote";

    public static string NeueId(DateTime? jetzt = null) =>
        $"HV{(jetzt ?? DateTime.Now):yyyyMMddHHmmss}{Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(2))}";

    /// <summary>Ablaufdatum oder null, wenn es fehlt/ungültig ist.</summary>
    public static DateOnly? Bis(JsonObject h)
    {
        try { return Tagesplan.Datum(J.Text(h, "bis")) is { } d ? DateOnly.FromDateTime(d) : null; }
        catch (FormatException) { return null; }
    }

    /// <summary>Vorbei (Tag nach „bis“). Ohne gültiges Datum nie löschen.</summary>
    public static bool Abgelaufen(JsonObject h, DateOnly? heute = null) =>
        Bis(h) is { } b && b < (heute ?? DateOnly.FromDateTime(DateTime.Today));

    /// <summary>„HV2026…_2.jpg“ → „HV2026…“</summary>
    public static string FotoId(string name)
    {
        var i = name.LastIndexOf('_');
        if (i >= 0) return name[..i];
        var p = name.LastIndexOf('.');
        return p >= 0 ? name[..p] : name;
    }

    public static (List<JsonObject> Aktive, List<JsonObject> Abgelaufene) Aufteilen(IEnumerable<JsonObject> liste, DateOnly? heute = null)
    {
        var l = liste.ToList();
        return (l.Where(h => !Abgelaufen(h, heute)).ToList(), l.Where(h => Abgelaufen(h, heute)).ToList());
    }

    /// <summary>Hausverbote holen, Abgelaufenes überall löschen, Fotos zwischenspeichern. → gültige Hausverbote (nach Objekt, Ablauf).</summary>
    public static List<JsonObject> Sync(Dav dav, string cacheOrdner, DateOnly? heute = null)
    {
        Directory.CreateDirectory(cacheOrdner);
        var namen = dav.Dateien(Ordner);
        var liste = new List<JsonObject>(); var abgelaufen = new List<JsonObject>();
        foreach (var n in namen.Where(n => n.EndsWith(".json")))
        {
            var raw = dav.Get($"{Ordner}/{n}");
            if (raw is null) continue;
            JsonObject? h;
            try { h = JsonNode.Parse(Encoding.UTF8.GetString(raw).TrimStart('\uFEFF')) as JsonObject; }
            catch (JsonException) { continue; }
            if (h is null) continue;
            h["id"] = n[..^5];
            (Abgelaufen(h, heute) ? abgelaufen : liste).Add(h);
        }
        foreach (var h in abgelaufen)   // erst die Fotos, dann das JSON
        {
            foreach (var n in namen.Where(n => n.EndsWith(".jpg") && FotoId(n) == J.Text(h, "id"))) dav.Loeschen($"{Ordner}/{n}");
            dav.Loeschen($"{Ordner}/{J.Text(h, "id")}.json");
        }
        var jsonIds = namen.Where(n => n.EndsWith(".json")).Select(n => n[..^5]).ToHashSet();
        foreach (var n in namen.Where(n => n.EndsWith(".jpg") && !jsonIds.Contains(FotoId(n)))) dav.Loeschen($"{Ordner}/{n}");   // Foto ohne Eintrag
        var brauche = new HashSet<string>();
        foreach (var h in liste)
            foreach (var f in J.Liste(h, "fotos").Where(namen.Contains))
            {
                brauche.Add(f);
                var p = Path.Combine(cacheOrdner, KundenWachbuch.SafeName(f));
                if (File.Exists(p)) continue;
                if (dav.Get($"{Ordner}/{f}") is { Length: > 0 } b) File.WriteAllBytes(p, b);
            }
        foreach (var p in Directory.GetFiles(cacheOrdner))
        {
            var n = Path.GetFileName(p);
            if (brauche.Contains(n) || n == "hausverbote.json") continue;
            try { File.Delete(p); } catch (IOException) { /* gesperrt: nächstes Mal */ }
        }
        liste = [.. liste.OrderBy(h => J.Text(h, "objekt"), StringComparer.Ordinal).ThenBy(h => J.Text(h, "bis"), StringComparer.Ordinal)];
        Jsonhife.Speichern(Path.Combine(cacheOrdner, "hausverbote.json"), J.AlsArray(liste));
        return liste;
    }

    /// <summary>Zwischengespeicherte Liste (offline); Abgelaufenes wird nicht angezeigt.</summary>
    public static List<JsonObject> CacheLaden(string cacheOrdner, DateOnly? heute = null) =>
        Aufteilen(J.ObjektListe(Jsonhife.Laden(Path.Combine(cacheOrdner, "hausverbote.json"))), heute).Aktive;

    /// <summary>Eintrag hochladen (erst JSON, dann neue Fotos). <paramref name="neueFotos"/>: fertige JPEG-Bytes (bereits verkleinert).</summary>
    public static JsonObject Speichern(Dav dav, JsonObject h, IEnumerable<byte[]>? neueFotos = null, string? cacheOrdner = null)
    {
        h = (JsonObject)h.DeepClone();
        if (J.Text(h, "id").Length == 0) h["id"] = NeueId();
        var id = J.Text(h, "id");
        var fotos = J.Liste(h, "fotos");
        var nr = fotos.Select(f => Regex.Match(f, @"_(\d+)\.jpg$")).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max();
        var daten = new List<(string Name, byte[] Roh)>();
        foreach (var roh in neueFotos ?? [])
        {
            var fn = $"{id}_{++nr}.jpg";
            daten.Add((fn, roh));
            fotos.Add(fn);
        }
        h["fotos"] = new JsonArray(fotos.Select(f => (JsonNode)JsonValue.Create(f)!).ToArray());
        dav.Schreiben($"{Ordner}/{id}.json", Jsonhife.Serialisieren(h));
        foreach (var (fn, roh) in daten)
        {
            dav.Schreiben($"{Ordner}/{fn}", roh, "image/jpeg");
            if (cacheOrdner is not null)
            {
                Directory.CreateDirectory(cacheOrdner);
                File.WriteAllBytes(Path.Combine(cacheOrdner, KundenWachbuch.SafeName(fn)), roh);
            }
        }
        return h;
    }

    public static JsonObject FotoLoeschen(Dav dav, JsonObject h, string fn, string? cacheOrdner = null)
    {
        h = (JsonObject)h.DeepClone();
        h["fotos"] = new JsonArray(J.Liste(h, "fotos").Where(f => f != fn).Select(f => (JsonNode)JsonValue.Create(f)!).ToArray());
        dav.Schreiben($"{Ordner}/{J.Text(h, "id")}.json", Jsonhife.Serialisieren(h));
        dav.Loeschen($"{Ordner}/{fn}");
        CacheLoeschen(cacheOrdner, fn);
        return h;
    }

    /// <summary>Hausverbot endgültig löschen (JSON und Fotos).</summary>
    public static void Aufheben(Dav dav, JsonObject h, string? cacheOrdner = null)
    {
        foreach (var fn in J.Liste(h, "fotos")) { dav.Loeschen($"{Ordner}/{fn}"); CacheLoeschen(cacheOrdner, fn); }
        dav.Loeschen($"{Ordner}/{J.Text(h, "id")}.json");
    }

    private static void CacheLoeschen(string? ordner, string fn)
    {
        if (ordner is null) return;
        try { File.Delete(Path.Combine(ordner, KundenWachbuch.SafeName(fn))); } catch (IOException) { /* egal */ }
    }
}
