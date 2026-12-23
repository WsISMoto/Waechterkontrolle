using System.Text.Json.Nodes;
using Waechterkontrolle.Common.Sicherheit;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>
/// Die lokalen Dateien der Leitstelle in %APPDATA%\Waechterkontrolle. Unbekannte Felder bleiben beim Speichern erhalten (JsonObject).
/// </summary>
public sealed class LeitstelleDaten
{
    private static readonly (string Name, JsonNode Wert)[] Standard =
    [
        ("url", ""), ("user", ""), ("password", ""), ("folder", Programm.DatenName), ("geometry", ""),
        ("archiv_dir", ""), ("archiv_monate", 3), ("smtp_host", ""), ("smtp_port", "465"), ("smtp_security", "SSL"),
        ("smtp_user", ""), ("smtp_password", ""), ("smtp_from", ""),
        ("signatur", "Mit freundlichen Grüßen"), ("auto_wachbuch", "1"),
    ];

    private LeitstelleDaten(string ordner) => Ordner = ordner;

    public string Ordner { get; }
    public JsonObject Einstellungen { get; private set; } = new();
    public List<JsonObject> Objekte { get; set; } = [];
    public List<JsonObject> Touren { get; set; } = [];
    public JsonObject Config { get; set; } = new();
    public JsonObject Status { get; set; } = new();

    /// <summary>sync_basis.json ({"objekte","touren","config"}); null = noch nie abgeglichen.</summary>
    public JsonObject? Basis { get; set; }

    public string Datei(string name) => Path.Combine(Ordner, name);

    /// <summary>Firmenlogo für die PDF-Wachbücher (auf Weiß), null = keins hinterlegt.</summary>
    public byte[]? LogoJpeg() => File.Exists(Datei("logo.jpg")) ? File.ReadAllBytes(Datei("logo.jpg")) : null;

    public string Cache => Datei("cache");

    public static string StandardOrdner() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Programm.DatenName);

    public static LeitstelleDaten Laden(string ordner)
    {
        Directory.CreateDirectory(ordner);
        var d = new LeitstelleDaten(ordner);
        d.Einstellungen = Jsonhife.Laden(d.Datei("settings.json")) as JsonObject ?? new JsonObject();
        foreach (var (name, wert) in Standard)
            if (!d.Einstellungen.ContainsKey(name))
                d.Einstellungen[name] = wert.DeepClone();
        d.Objekte = J.ObjektListe(Jsonhife.Laden(d.Datei("objekte.json")));
        d.Touren = J.ObjektListe(Jsonhife.Laden(d.Datei("touren.json")));
        d.Config = Jsonhife.Laden(d.Datei("config.json")) as JsonObject
                   ?? new JsonObject { ["fahrzeuge"] = new JsonArray(), ["mitarbeiter"] = new JsonArray() };
        d.Status = Jsonhife.Laden(d.Datei("status.json")) as JsonObject ?? new JsonObject();
        d.Basis = Jsonhife.Laden(d.Datei("sync_basis.json")) as JsonObject;
        return d;
    }

    /// <summary>Kennwörter liegen in settings.json nur verschlüsselt (Windows-DPAPI, an den Benutzer gebunden).</summary>
    private static bool Geheim(string name) => name is "password" or "smtp_password";

    public string Einstellung(string name) => Geheim(name) ? Geheimnis.Lesen(J.Text(Einstellungen, name)) : J.Text(Einstellungen, name);
    public void EinstellungSetzen(string name, string wert) => J.Setzen(Einstellungen, name, Geheim(name) ? Geheimnis.Schuetzen(wert) : wert);
    public void EinstellungenSpeichern() => Jsonhife.Speichern(Datei("settings.json"), Einstellungen);
    public void ObjekteSpeichern() => Jsonhife.Speichern(Datei("objekte.json"), J.AlsArray(Objekte));
    public void TourenSpeichern() => Jsonhife.Speichern(Datei("touren.json"), J.AlsArray(Touren));
    public void ConfigSpeichern() => Jsonhife.Speichern(Datei("config.json"), Config);
    public void StatusSpeichern() => Jsonhife.Speichern(Datei("status.json"), Status);

    public void BasisSpeichern()
    {
        if (Basis is not null) Jsonhife.Speichern(Datei("sync_basis.json"), Basis);
    }
}
