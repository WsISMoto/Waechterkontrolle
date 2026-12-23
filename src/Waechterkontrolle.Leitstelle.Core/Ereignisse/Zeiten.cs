namespace Waechterkontrolle.Leitstelle.Core.Ereignisse;

public sealed record Besuch(string Einsatz, string Objekt, string Nr, string ObjektName, string Fahrzeug, string Fahrer,
    string Beifahrer, DateTime Beginn, DateTime Ende, double Minuten, bool Geschaetzt, double? FahrtMin, bool FahrtGeschaetzt);

public sealed record ZeitSumme(string Art, string Gruppe, int Besuche, double MinutenSchnitt, int Geschaetzt, int Fahrten, double? FahrtSchnitt);

/// <summary>Zeit am Objekt und Fahrtzeit je Besuch (core.besuchs_zeiten und Folgefunktionen).</summary>
public static class Zeiten
{
    private static readonly string[] Typen = ["vorkommnis", "kontrolle", "kontrollpunkt", "nicht_durchgefuehrt"];

    public static List<Besuch> Berechnen(IEnumerable<Ereignis> ereignisse)
    {
        var ergebnis = new List<Besuch>();
        foreach (var einsatz in ereignisse.Where(e => e.Einsatz.Length > 0).GroupBy(e => e.Einsatz))
        {
            var starts = einsatz.Where(e => e.Typ == "start").ToList();
            var pausen = einsatz.Where(e => e.Typ is "start" or "ende").Select(e => e.Ortszeit).ToList();
            var liste = new List<Besuch>();
            var gruppen = einsatz
                .Where(e => e.Objekt.Length > 0 && e["besuch"].Length > 0 && (Typen.Contains(e.Typ) || e.Typ == "besuch_ende"))
                .GroupBy(e => (e.Objekt, Nr: e["besuch"]));
            foreach (var g in gruppen)
            {
                var inhalt = g.Where(e => e.Typ != "besuch_ende").ToList();
                if (inhalt.Count == 0) continue;
                var beginn = inhalt.Min(e => e.Ortszeit);
                var enden = g.Where(e => e.Typ == "besuch_ende").Select(e => e.Ortszeit).ToList();
                var ende = enden.Count > 0 ? enden.Max() : inhalt.Max(e => e.Ortszeit);
                if (ende < beginn) ende = beginn;
                var erstes = inhalt.Min(e => e.Zeit);
                // Besatzung = letztes „start“ davor (fortgesetzte Tour = neue Besatzung)
                var crew = starts.Where(s => s.Zeit <= erstes).OrderByDescending(s => s.Zeit).FirstOrDefault()
                           ?? starts.OrderBy(s => s.Zeit).FirstOrDefault();
                liste.Add(new Besuch(einsatz.Key, g.Key.Objekt, g.Key.Nr, inhalt[0]["objektName"], crew?["fahrzeug"] ?? "",
                    crew?["fahrer"] ?? "", crew?["beifahrer"] ?? "", beginn, ende, Runden((ende - beginn).TotalMinutes),
                    enden.Count == 0, null, false));
            }
            liste = [.. liste.OrderBy(b => b.Beginn)];
            for (var i = liste.Count - 1; i > 0; i--)
            {
                var (vor, b) = (liste[i - 1], liste[i]);
                if (vor.Ende <= b.Beginn && !pausen.Any(p => vor.Ende < p && p < b.Beginn))
                    liste[i] = b with { FahrtMin = Runden((b.Beginn - vor.Ende).TotalMinutes), FahrtGeschaetzt = vor.Geschaetzt };
            }
            ergebnis.AddRange(liste);
        }
        return [.. ergebnis.OrderBy(b => b.Beginn)];
    }

    /// <summary>von/bis einschließlich; fahrer passt auf Fahrer oder Beifahrer; leer = alle.</summary>
    public static List<Besuch> Filtern(IEnumerable<Besuch> besuche, DateOnly? von = null, DateOnly? bis = null,
        string fahrzeug = "", string fahrer = "", string objekt = "") =>
        besuche.Where(b => (von is null || DateOnly.FromDateTime(b.Beginn) >= von)
                           && (bis is null || DateOnly.FromDateTime(b.Beginn) <= bis)
                           && (fahrzeug.Length == 0 || b.Fahrzeug == fahrzeug)
                           && (objekt.Length == 0 || b.Objekt == objekt)
                           && (fahrer.Length == 0 || b.Fahrer == fahrer || b.Beifahrer == fahrer)).ToList();

    public static List<ZeitSumme> Zusammenfassen(IReadOnlyList<Besuch> besuche)
    {
        static string O(string s) => s.Length > 0 ? s : "(ohne)";
        (string Art, Func<Besuch, string> Schluessel)[] arten =
        [
            ("Fahrzeug", b => O(b.Fahrzeug)),
            ("Fahrer", b => O(b.Fahrer)),
            ("Fahrzeug + Fahrer", b => $"{O(b.Fahrzeug)} / {O(b.Fahrer)}"),
        ];
        var zeilen = new List<ZeitSumme>();
        foreach (var (art, schluessel) in arten)
            foreach (var g in besuche.GroupBy(schluessel).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var fahrten = g.Where(b => b.FahrtMin is not null).Select(b => b.FahrtMin!.Value).ToList();
                zeilen.Add(new ZeitSumme(art, g.Key, g.Count(), Runden(g.Average(b => b.Minuten)), g.Count(b => b.Geschaetzt),
                    fahrten.Count, fahrten.Count > 0 ? Runden(fahrten.Average()) : null));
            }
        return zeilen;
    }

    private static double Runden(double x) => Math.Round(x, 1, MidpointRounding.ToEven);
}
