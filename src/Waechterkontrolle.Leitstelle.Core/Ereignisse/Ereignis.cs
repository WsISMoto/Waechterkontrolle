using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;

namespace Waechterkontrolle.Leitstelle.Core.Ereignisse;

/// <summary>Ein Ereignis der Streife-App (Datei Ereignisse/&lt;revier&gt;/&lt;name&gt;.json) mit eingelesener Zeit.</summary>
public sealed class Ereignis
{
    public required JsonObject Daten { get; init; }
    public required DateTimeOffset Zeit { get; init; }
    public string Datei { get; init; } = "";
    public string Revier { get; init; } = "";

    /// <summary>Monatsordner des Archivs, falls das Ereignis aus dem Archiv stammt (Fotos liegen dort).</summary>
    public string Basis { get; init; } = "";

    /// <summary>Mit internen Korrekturen aus status.json angewendet (<see cref="Auswertung.Korr"/>).</summary>
    public bool Korrigiert { get; init; }

    public Ereignis MitBasis(string basis) =>
        new() { Daten = Daten, Zeit = Zeit, Datei = Datei, Revier = Revier, Basis = basis, Korrigiert = Korrigiert };

    public Ereignis MitDaten(JsonObject daten, bool korrigiert) =>
        new() { Daten = daten, Zeit = Zeit, Datei = Datei, Revier = Revier, Basis = Basis, Korrigiert = korrigiert };

    public string Typ => J.Text(Daten, "typ");
    public string Einsatz => J.Text(Daten, "einsatz");
    public string Objekt => J.Text(Daten, "objekt");
    public string this[string feld] => J.Text(Daten, feld);

    /// <summary>Als Ortszeit ohne Zeitzone (zum Sortieren und Anzeigen).</summary>
    public DateTime Ortszeit => Zeit.LocalDateTime;

    public static Ereignis Aus(JsonObject daten, string datei = "", string revier = "") => new()
    {
        Daten = daten,
        // ohne Zeitzone gilt die Ortszeit
        Zeit = DateTimeOffset.Parse(J.Text(daten, "zeit"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal),
        Datei = datei,
        Revier = revier,
    };
}

/// <summary>Ereignisse aus dem lokalen Zwischenspeicher und aus der Nextcloud (core.load_events/sync_events).</summary>
public static class EreignisSpeicher
{
    private static readonly Lock Sperre = new();
    private static readonly Dictionary<string, Ereignis> Gelesen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Alle Ereignisse im Zwischenspeicher, neueste zuerst; unlesbare Dateien werden übersprungen.</summary>
    public static List<Ereignis> Laden(string cache)
    {
        lock (Sperre)
        {
            var aus = new List<Ereignis>();
            var gesehen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var basis = Path.Combine(cache, "Ereignisse");
            if (Directory.Exists(basis))
                foreach (var ordner in Directory.GetDirectories(basis))
                    foreach (var pfad in Directory.GetFiles(ordner, "*.json"))
                    {
                        gesehen.Add(pfad);
                        if (!Gelesen.TryGetValue(pfad, out var e))
                        {
                            try
                            {
                                if (JsonNode.Parse(File.ReadAllText(pfad)) is not JsonObject o) continue;
                                e = Ereignis.Aus(o, Path.GetFileName(pfad), Path.GetFileName(ordner));
                            }
                            catch (Exception x) when (x is IOException or UnauthorizedAccessException or JsonException or FormatException)
                            {
                                continue;   // beschädigt oder gerade gesperrt – nächstes Mal wieder
                            }
                            Gelesen[pfad] = e;
                        }
                        aus.Add(e);
                    }
            foreach (var k in Gelesen.Keys.Where(k => k.StartsWith(basis, StringComparison.OrdinalIgnoreCase) && !gesehen.Contains(k)).ToList())
                Gelesen.Remove(k);
            return OhneErsetzte(aus).OrderByDescending(e => e.Zeit).ToList();
        }
    }

    /// <summary>In der App geänderte Einträge: die neue Fassung trägt „ersetzt“ = ID der alten, die alte entfällt.</summary>
    public static List<Ereignis> OhneErsetzte(List<Ereignis> ereignisse)
    {
        var alt = ereignisse.Select(e => e["ersetzt"]).Where(s => s.Length > 0).ToHashSet();
        return alt.Count == 0 ? ereignisse : ereignisse.Where(e => !alt.Contains(e["id"])).ToList();
    }

    /// <summary>Neue Ereignisse samt Fotos holen. Fehlt ein Foto noch, wird das Ereignis beim nächsten Mal erneut versucht.</summary>
    public static List<Ereignis> Abholen(Dav dav, string cache)
    {
        var neu = new List<Ereignis>();
        var reviere = dav.Liste("Ereignisse").Select(e => e.Name).Where(n => !n.Contains('.')).ToList();
        if (reviere.Count == 0) reviere = ["1", "2", "3", "4"];
        foreach (var revier in reviere.Where(SichererName))
        {
            var ordner = Path.Combine(cache, "Ereignisse", revier);
            Directory.CreateDirectory(ordner);
            foreach (var name in dav.Dateien($"Ereignisse/{revier}"))
            {
                if (!name.EndsWith(".json", StringComparison.Ordinal) || !SichererName(name)
                    || File.Exists(Path.Combine(ordner, name))) continue;
                var roh = dav.Get($"Ereignisse/{revier}/{name}");
                if (roh is null) continue;
                Ereignis e;
                try
                {
                    if (JsonNode.Parse(Encoding.UTF8.GetString(roh)) is not JsonObject o) continue;
                    e = Ereignis.Aus(o, name, revier);
                }
                catch (Exception x) when (x is JsonException or FormatException)
                {
                    continue;
                }
                var vollstaendig = true;
                foreach (var foto in J.Liste(e.Daten, "fotos").Where(SichererName))
                {
                    var ziel = Path.Combine(cache, "Fotos", revier, foto);
                    if (File.Exists(ziel)) continue;
                    var b = dav.Get($"Fotos/{revier}/{foto}");
                    if (b is null) { vollstaendig = false; continue; }
                    Schreiben(ziel, b);
                }
                if (!vollstaendig) continue;
                Schreiben(Path.Combine(ordner, name), roh);
                neu.Add(e);
            }
        }
        return neu;
    }

    /// <summary>Namen kommen vom Server – keine Pfadangaben zulassen.</summary>
    private static bool SichererName(string n) =>
        n.Length > 0 && n is not ("." or "..") && n.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private static void Schreiben(string pfad, byte[] inhalt)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(pfad)!);
        File.WriteAllBytes(pfad + ".tmp", inhalt);
        File.Move(pfad + ".tmp", pfad, overwrite: true);
    }
}
