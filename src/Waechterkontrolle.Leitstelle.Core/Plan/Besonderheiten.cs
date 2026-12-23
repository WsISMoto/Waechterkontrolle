using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>
/// Besonderheiten (Nextcloud <c>Besonderheiten/&lt;id&gt;.json</c>): von Leitstelle und App je Eintrag eine Datei; die App zeigt gültige Einträge
/// gelb beim Objekt. Einträge der Streife prüft die Leitstelle. Gelöscht wird nur hier: 14 Tage nach Ablauf (ungeprüfte App-Einträge nie).
/// </summary>
public static class Besonderheiten
{
    public const string Ordner = "Besonderheiten";

    public static string NeueId(DateTime? jetzt = null) =>
        $"BS{(jetzt ?? DateTime.Now):yyyyMMddHHmmss}{Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(2))}";

    public static bool Gilt(JsonObject b, DateOnly? heute = null)
    {
        var h = (heute ?? DateOnly.FromDateTime(DateTime.Today)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var bis = J.Text(b, "bis"); if (bis.Length == 0) bis = "9999";
        return string.CompareOrdinal(J.Text(b, "ab"), h) <= 0 && string.CompareOrdinal(h, bis) <= 0;
    }

    /// <summary>Von der Streife eingetragen und von der Leitstelle noch nicht geprüft.</summary>
    public static bool Offen(JsonObject b) => J.Text(b, "quelle") == "App" && J.Text(b, "geprueft").Length == 0;

    /// <summary>Alle Besonderheiten holen, lange Abgelaufene löschen, Cache schreiben. Sortiert: ungeprüfte zuerst, dann Objekt, Ende.</summary>
    public static List<JsonObject> Sync(Dav dav, string cacheOrdner, DateOnly? heute = null)
    {
        var grenze = (heute ?? DateOnly.FromDateTime(DateTime.Today)).AddDays(-14).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var liste = new List<JsonObject>();
        foreach (var n in dav.Dateien(Ordner))
        {
            if (!n.EndsWith(".json")) continue;
            var raw = dav.Get($"{Ordner}/{n}");
            JsonObject? b = null;
            try { if (raw is { Length: > 0 }) b = JsonNode.Parse(Encoding.UTF8.GetString(raw).TrimStart('\uFEFF')) as JsonObject; }
            catch (JsonException) { /* unlesbarer Eintrag wird übersprungen */ }
            if (b is null) continue;
            b["id"] = n[..^5];
            var bis = J.Text(b, "bis"); if (bis.Length == 0) bis = "9999";
            if (string.CompareOrdinal(bis, grenze) < 0 && !Offen(b)) { dav.Loeschen($"{Ordner}/{n}"); continue; }
            liste.Add(b);
        }
        liste = [.. liste.OrderBy(b => !Offen(b)).ThenBy(b => J.Text(b, "objekt"), StringComparer.Ordinal).ThenBy(b => J.Text(b, "bis"), StringComparer.Ordinal)];
        Directory.CreateDirectory(cacheOrdner);
        Jsonhife.Speichern(Path.Combine(cacheOrdner, "besonderheiten.json"), J.AlsArray(liste));
        return liste;
    }

    public static List<JsonObject> CacheLaden(string cacheOrdner) =>
        J.ObjektListe(Jsonhife.Laden(Path.Combine(cacheOrdner, "besonderheiten.json")));

    public static JsonObject Speichern(Dav dav, JsonObject b)
    {
        if (J.Text(b, "id").Length == 0) b["id"] = NeueId();
        dav.Schreiben($"{Ordner}/{J.Text(b, "id")}.json", Jsonhife.Serialisieren(b));
        return b;
    }

    public static void Loeschen(Dav dav, JsonObject b) => dav.Loeschen($"{Ordner}/{J.Text(b, "id")}.json");
}
