using System.Globalization;
using System.Net.Http;
using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;
using Waechterkontrolle.Leitstelle.Core.Wachbuch;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>Automatische Aktualisierung der Kunden-Wachbücher in der Nextcloud, auch ohne Fenster („--auto“, Aufgabenplanung).</summary>
public static class Automatik
{
    /// <summary>
    /// Ereignisse holen und die Wachbücher des laufenden Monats (in den ersten Tagen auch des Vormonats) neu erstellen. → Anzahl.
    /// <paramref name="nurGeaenderte"/>: unveränderte PDFs nicht noch einmal hochladen.
    /// </summary>
    public static int WachbuchLauf(Dav dav, LeitstelleDaten d, IReadOnlyList<JsonObject> objekte, JsonObject status, bool nurGeaenderte = false) =>
        KundenWachbuch.Auto(dav, objekte, status, d.Cache, firma: J.Text(d.Config, "firma"), logoJpeg: d.LogoJpeg(), nurGeaenderte: nurGeaenderte);

    /// <summary>--auto: Status abgleichen, Wachbücher aktualisieren, Ergebnis in auto.log. → Meldung.</summary>
    public static string Headless(string datenordner, DateTime jetzt)
    {
        string msg;
        try
        {
            var s = Sitzung.Laden(datenordner);
            var dav = s.NeuesDav() ?? throw new InvalidOperationException("Nextcloud-Zugang fehlt");
            try
            {
                var neu = Abgleich.StatusSync(dav, (JsonObject)s.Daten.Status.DeepClone());   // erst abgleichen, dann ersetzen
                s.Daten.Status.Clear();
                foreach (var (k, v) in neu) s.Daten.Status[k] = v?.DeepClone();
                s.Daten.StatusSpeichern();
            }
            catch (Exception e) when (e is PlanerFehler or IOException or HttpRequestException) { /* nur Status; Wachbücher trotzdem */ }
            var n = WachbuchLauf(dav, s.Daten, s.Daten.Objekte.ToList(), s.Daten.Status);
            s.Daten.EinstellungSetzen("auto_wachbuch_last", jetzt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            s.Daten.EinstellungenSpeichern();
            msg = $"{n} Wachbuch/Wachbücher aktualisiert";
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or HttpRequestException or PlanerFehler or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
        {
            msg = $"FEHLER: {e.Message}";
        }
        try { File.AppendAllText(Path.Combine(datenordner, "auto.log"), $"{jetzt:yyyy-MM-dd HH:mm:ss} {msg}\n"); }
        catch (IOException) { /* Protokoll nicht schreibbar */ }
        return msg;
    }
}
