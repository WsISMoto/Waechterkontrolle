using System.Globalization;
using System.Text.Json.Nodes;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>
/// Kurzfristiges Objekt, das nur bis zu einem Datum zusätzlich angefahren wird. Technisch ein normales Sonderobjekt
/// (gueltig_bis): Nach Fristende fliegt es beim Veröffentlichen aus allen Touren (Stammdaten.AbgelaufeneAusTouren).
/// </summary>
public static class Zusatzobjekt
{
    /// <summary>Freie ID „Z100“ bis „Z999“. Zufällig, damit zwei PCs, die gleichzeitig anlegen, nicht dieselbe ID vergeben.</summary>
    public static string NaechsteId(IEnumerable<JsonObject> objekte)
    {
        var belegt = objekte.Select(o => J.Text(o, "id")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var bis = 1000; ; bis *= 2)
            for (var v = 0; v < 50; v++)
                if ($"Z{Random.Shared.Next(100, bis)}" is var id && !belegt.Contains(id)) return id;
    }

    /// <summary>Objekt anlegen (noch nicht in die Liste eingetragen). kontrollen = Besuche je Tour der gewählten Art.</summary>
    public static JsonObject Erzeugen(IEnumerable<JsonObject> objekte, string id, string name, string adresse, string wachbuch,
        int kontrollen, string art, DateTime bis, string revier, string hinweis, DateTime? heute = null)
    {
        id = Auswertung.CleanId(id);
        if (id.Length == 0) throw new PlanerFehler("Bitte eine ID eintragen.");
        if (objekte.Any(o => string.Equals(J.Text(o, "id"), id, StringComparison.OrdinalIgnoreCase))) throw new PlanerFehler("Diese ID gibt es schon.");
        if (name.Trim().Length == 0) throw new PlanerFehler("Bitte einen Namen eintragen.");
        if (kontrollen < 1) throw new PlanerFehler("Mindestens 1 Kontrolle je Tour.");
        if (bis.Date < (heute ?? DateTime.Today).Date) throw new PlanerFehler("Das Datum „bis“ liegt in der Vergangenheit.");
        var tag = art.StartsWith("Tag", StringComparison.Ordinal);
        return new JsonObject
        {
            ["id"] = id, ["name"] = name.Trim(), ["adresse"] = adresse.Trim(), ["email"] = "", ["gruppe"] = "",
            ["hinweis"] = hinweis.Trim(), ["info"] = "", ["link"] = "", ["revier"] = revier,
            ["wachbuch"] = wachbuch.Trim().Length > 0 ? Auswertung.CleanId(wachbuch) : "",
            ["kontrollpunkte"] = J.AlsArray(Auswertung.ParseKpLines(id, $"{id}-01; {name.Trim()}; {name.Trim()}; alle")),
            ["soll_fest"] = false, ["soll_nacht"] = tag ? 0 : kontrollen, ["soll_tag"] = tag ? kontrollen : 0,
            ["gueltig_bis"] = bis.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["hausverbote"] = false,
        };
    }
}
