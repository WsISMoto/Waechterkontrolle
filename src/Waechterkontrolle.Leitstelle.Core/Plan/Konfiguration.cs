using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>Einmalige Ergänzungen/Umbenennungen der Vorkommnis-Arten in config.json (tuer_tor, platzverweis_ergaenzen, scharf_ergaenzen).</summary>
public static class Konfiguration
{
    public const string ScharfKategorie = "Scharfschaltung nicht möglich";

    /// <summary>Vorkommnis-Arten, wenn noch keine eingestellt sind (DEFAULT_KATEGORIEN).</summary>
    public static List<JsonObject> Standardkategorien() =>
        new (string Name, bool Wichtig)[]
        {
            ("Fenster/Türen/Tore verschlossen", false), ("Tür/Tor/Fenster offen vorgefunden", false), ("Fenster/Tür/Tor defekt oder beschädigt", true),
            ("Vandalismus", true), ("Einbruch / Einbruchsversuch", true), ("Person angetroffen", false), ("Platzverweis erteilt", false),
            ("Alarmfahrt", false), (ScharfKategorie, true), ("Sonstiges", false),
        }.Select(k => new JsonObject { ["name"] = k.Name, ["wichtig"] = k.Wichtig, ["foto"] = k.Wichtig }).ToList();

    /// <summary>„Tür“ → „Tür/Tor“, „Türen“ → „Türen/Tore“ (nur wo noch kein Tor genannt ist).</summary>
    public static string TuerTor(string name)
    {
        if (Regex.IsMatch(name, @"\bTore?\b")) return name;
        name = Regex.Replace(name, @"\bTüren\b", "Türen/Tore");
        return Regex.Replace(name, @"\bTür\b", "Tür/Tor");
    }

    /// <summary>Einmalig: in den Vorkommnis-Arten aus „Tür“ „Tür/Tor“ machen. → true, wenn geändert.</summary>
    public static bool TuerTorUmbenennen(JsonObject cfg)
    {
        if (J.Haken(cfg, "tuerTorUmbenannt")) return false;
        cfg["tuerTorUmbenannt"] = true;
        if (cfg["kategorien"] is JsonArray a)
            foreach (var k in a.OfType<JsonObject>())
                if (J.Text(k, "name") is { Length: > 0 } n) k["name"] = TuerTor(n);
        return true;
    }

    private static bool ArtErgaenzen(JsonObject cfg, string merker, string name, bool wichtig, bool foto)
    {
        if (J.Haken(cfg, merker)) return false;
        cfg[merker] = true;
        var anfang = name.ToLowerInvariant().Split(' ')[0];
        if (cfg["kategorien"] is JsonArray kats && kats.Count > 0 && kats[0] is JsonObject
            && !kats.OfType<JsonObject>().Any(k => J.Text(k, "name").ToLowerInvariant().StartsWith(anfang)))
        {
            var i = kats.ToList().FindIndex(k => k is JsonObject o && J.Text(o, "name").ToLowerInvariant().StartsWith("sonstig"));
            kats.Insert(i < 0 ? kats.Count : i, new JsonObject { ["name"] = name, ["wichtig"] = wichtig, ["foto"] = foto });
        }
        return true;
    }

    public static bool PlatzverweisErgaenzen(JsonObject cfg) => ArtErgaenzen(cfg, "platzverweisErgaenzt", "Platzverweis erteilt", false, false);

    public static bool ScharfErgaenzen(JsonObject cfg) => ArtErgaenzen(cfg, "scharfErgaenzt", ScharfKategorie, true, true);
}
