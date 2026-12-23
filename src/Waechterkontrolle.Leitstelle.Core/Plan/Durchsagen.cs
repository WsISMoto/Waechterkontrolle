using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>
/// Durchsagen an die Streifen (Nextcloud <c>Durchsagen/&lt;id&gt;.json</c>: id, zeit, text, fahrer, tour, von): kurzfristige Infos,
/// die nicht zu einem Objekt gehören („In Musterstadt brennt es, Touren umbauen“). Die App holt sie alle 30 Sekunden und zeigt ein
/// Popup mit „Gelesen“; leeres <c>fahrer</c> und <c>tour</c> = alle Streifen. Die Bestätigung kommt als Ereignis <c>durchsage_gelesen</c> zurück.
/// Zeitgesteuerte liegen in <c>DurchsagenGeplant/</c>, denn ältere App-Versionen würden sie in <c>Durchsagen/</c> sofort zeigen.
/// Zeit in ID und Feld <c>zeit</c> = Anzeigezeit, damit Gültigkeit und Aufräumen ab dann zählen.
/// </summary>
public static class Durchsagen
{
    public const string Ordner = "Durchsagen";
    public const string OrdnerGeplant = "DurchsagenGeplant";
    public const int AufbewahrenTage = 2;

    public static string NeueId(DateTime? jetzt = null) =>
        $"DS{(jetzt ?? DateTime.Now):yyyyMMddHHmmss}{Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(2))}";

    /// <summary>Schreibt die Durchsage und räumt alte weg. <paramref name="fahrer"/> (App-Kürzel) und <paramref name="tour"/> (Name) leer = alle, <paramref name="am"/> leer = sofort.</summary>
    public static JsonObject Senden(Dav dav, string text, string fahrer, string von, DateTime? jetzt = null, DateTime? am = null, string tour = "")
    {
        text = text.Trim();
        if (text.Length == 0) throw new PlanerFehler("Die Durchsage braucht einen Text.");
        var t = jetzt ?? DateTime.Now;
        if (am <= t) throw new PlanerFehler("Der geplante Zeitpunkt muss in der Zukunft liegen.");
        var zeit = am ?? t;
        var d = new JsonObject
        {
            ["id"] = NeueId(zeit), ["zeit"] = zeit.ToString("yyyy-MM-ddTHH:mm:sszzz"),
            ["text"] = text, ["revier"] = "", ["fahrer"] = fahrer.Trim(), ["tour"] = tour.Trim(), ["von"] = von.Trim(),
        };
        // Byte-Fassung: legt den Ordner Durchsagen/ beim ersten Mal selbst an
        dav.Schreiben($"{(am is null ? Ordner : OrdnerGeplant)}/{J.Text(d, "id")}.json", System.Text.Encoding.UTF8.GetBytes(Jsonhife.Serialisieren(d)), "application/json");
        AlteLoeschen(dav, t);
        return d;
    }

    /// <summary>Geplante Durchsagen, deren Zeitpunkt noch kommt, die nächste zuerst.</summary>
    public static List<(DateTime Am, JsonObject Durchsage)> Geplante(Dav dav, DateTime? jetzt = null)
    {
        var liste = new List<(DateTime Am, JsonObject Durchsage)>();
        foreach (var n in dav.Dateien(OrdnerGeplant))
            if (Zeit(n) is { } z && z > (jetzt ?? DateTime.Now) && dav.Get($"{OrdnerGeplant}/{n}") is { } inhalt)
                try
                {
                    if (JsonNode.Parse(inhalt) is JsonObject d) liste.Add((z, d));
                }
                catch (System.Text.Json.JsonException) { throw new PlanerFehler($"Die geplante Durchsage {n} ist nicht lesbar."); }
        return [.. liste.OrderBy(x => x.Am)];
    }

    /// <summary>Für die Anzeige; „Revier“ gibt es nur noch in Durchsagen von vor der Umstellung.</summary>
    public static string Empfaenger(JsonObject d) => J.Text(d, "fahrer") is { Length: > 0 } f ? "Fahrer " + f : J.Text(d, "tour") is { Length: > 0 } t ? "Tour " + t
        : J.Text(d, "revier") is { Length: > 0 } r ? "Revier " + r : "Alle Streifen";

    /// <summary>Nimmt eine geplante Durchsage zurück; die Handys merken es beim nächsten Abruf.</summary>
    public static void GeplanteLoeschen(Dav dav, string id) => dav.Loeschen($"{OrdnerGeplant}/{id}.json");

    /// <summary>Zeit aus dem Dateinamen <c>DSyyyyMMddHHmmss….json</c>.</summary>
    private static DateTime? Zeit(string name) =>
        name.StartsWith("DS") && name.EndsWith(".json") && name.Length >= 16
        && DateTime.TryParseExact(name.Substring(2, 14), "yyyyMMddHHmmss", null, System.Globalization.DateTimeStyles.None, out var z) ? z : null;

    /// <summary>Löscht Durchsagen, die älter als <see cref="AufbewahrenTage"/> sind (Zeit steckt im Dateinamen).</summary>
    public static void AlteLoeschen(Dav dav, DateTime jetzt)
    {
        foreach (var ordner in new[] { Ordner, OrdnerGeplant })
            foreach (var n in dav.Dateien(ordner))
                if (Zeit(n) < jetzt.AddDays(-AufbewahrenTage))
                    dav.Loeschen($"{ordner}/{n}");
    }
}
