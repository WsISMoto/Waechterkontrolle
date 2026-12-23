using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Waechterkontrolle.Leitstelle.Core.Ereignisse;
using Waechterkontrolle.Leitstelle.Core.Mail;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;
using Waechterkontrolle.Leitstelle.Core.Wachbuch;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>Kleinigkeiten rund um Touren und Objekte : CSV-Import, Karten-Link, abgelaufene Objekte, Admin-Änderungen der App.</summary>
public static class Stammdaten
{
    public static readonly TimeSpan BefehlGueltig = TimeSpan.FromHours(20);

    private static readonly (string Feld, string[] Namen)[] Aliase =
    [
        ("id", ["id", "kd.-nr", "kd.-nr.", "kundennummer", "ident", "identnummer", "objekt", "objekt-id"]),
        ("name", ["name", "firma", "objektname"]),
        ("adresse", ["adresse", "anschrift", "straße", "strasse"]),
        ("email", ["email", "e-mail", "mail"]),
        ("gruppe", ["gruppe", "revier", "tour"]),
    ];

    /// <summary>Datei (UTF-8, mit oder ohne BOM) lesen und mit Kopfzeile in Zeilen von Feldern zerlegen.</summary>
    private static List<Dictionary<string, string>> LeseDictCsv(string pfad, char[] kandidaten, bool leereSchluesselWeglassen)
    {
        var roh = File.ReadAllBytes(pfad);
        var text = new UTF8Encoding(false).GetString(roh.AsSpan(roh.Length >= 3 && roh[0] == 0xEF && roh[1] == 0xBB && roh[2] == 0xBF ? 3 : 0));
        var zeilen = Regex.Split(text, @"\r\n|\n|\r").ToList();
        if (text.Trim().Length == 0) return [];
        var kopf = zeilen[0];
        // erstes Zeichen gewinnt bei Gleichstand (">=" zugunsten des ersten Kandidaten)
        var trenner = kandidaten[0];
        if (kopf.Count(c => c == kandidaten[0]) < kopf.Count(c => c == kandidaten[1])) trenner = kandidaten[1];
        var felder = zeilen.Where(z => z.Length > 0).Select(z => CsvZeile(z, trenner)).ToList();
        var namen = felder[0].Select(k => k.Trim().ToLowerInvariant()).ToList();
        var aus = new List<Dictionary<string, string>>();
        foreach (var f in felder.Skip(1))
        {
            var r = new Dictionary<string, string>();
            for (var i = 0; i < namen.Count; i++)
            {
                if (leereSchluesselWeglassen && namen[i].Length == 0) continue;
                r[namen[i]] = i < f.Count ? f[i].Trim() : "";
            }
            aus.Add(r);
        }
        return aus;
    }

    /// <summary>Eine CSV-Zeile mit Anführungszeichen („""“ = ein Anführungszeichen).</summary>
    private static List<string> CsvZeile(string zeile, char trenner)
    {
        var felder = new List<string>();
        var f = new StringBuilder();
        var imText = false;
        for (var i = 0; i < zeile.Length; i++)
        {
            var c = zeile[i];
            if (imText)
            {
                if (c == '"' && i + 1 < zeile.Length && zeile[i + 1] == '"') { f.Append('"'); i++; }
                else if (c == '"') imText = false;
                else f.Append(c);
            }
            else if (c == '"' && f.Length == 0) imText = true;
            else if (c == trenner) { felder.Add(f.ToString()); f.Clear(); }
            else f.Append(c);
        }
        felder.Add(f.ToString());
        return felder;
    }

    /// <summary>
    /// CSV „Tour;Revier;Objekte“ (Objekte = IDs mit Komma, Mehrfachnennung = mehrfach anfahren). Unbekannte IDs werden als leere
    /// Objekte angelegt (Name später ergänzen). Gleicher Tourname = ersetzt. → (neue Touren, neue Objekte)
    /// </summary>
    public static (int NeueTouren, int NeueObjekte) ImportTourenCsv(string pfad, List<JsonObject> objekte, List<JsonObject> touren)
    {
        var bekannt = objekte.Select(o => J.Text(o, "id")).ToHashSet();
        int neuT = 0, neuO = 0;
        foreach (var r in LeseDictCsv(pfad, [';', '\t'], false))
        {
            var name = r.GetValueOrDefault("tour") is { Length: > 0 } t ? t : r.GetValueOrDefault("name") ?? "";
            var ids = Regex.Split(r.GetValueOrDefault("objekte") ?? "", @"[,\n]+").Where(x => x.Trim().Length > 0).Select(x => Regex.Replace(x.Trim(), @"\s+", " ")).ToList();
            if (name.Length == 0 || ids.Count == 0) continue;
            var (ohneMarken, marks, auf) = Marken.InTour(ids);
            foreach (var i in ohneMarken)
                if (bekannt.Add(i))
                {
                    objekte.Add(new JsonObject
                    {
                        ["id"] = i, ["name"] = "", ["adresse"] = "", ["email"] = "", ["gruppe"] = "", ["kontrollpunkte"] = new JsonArray(),
                        ["termine"] = new JsonArray(), ["link"] = "",
                    });
                    neuO++;
                }
            var tour = touren.FirstOrDefault(x => J.Text(x, "name") == name);
            if (tour is null)
            {
                tour = new JsonObject { ["id"] = $"t{touren.Count}{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}", ["name"] = name };
                touren.Add(tour);
                neuT++;
            }
            tour["revier"] = r.GetValueOrDefault("revier") ?? "";
            tour["objekte"] = new JsonArray(ohneMarken.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
            tour["verschluss"] = new JsonArray(marks.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
            tour["aufschluss"] = new JsonArray(auf.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
        }
        return (neuT, neuO);
    }

    /// <summary>CSV mit Kopfzeile (; oder , getrennt) importieren. IDs bleiben Text (führende Nullen). → (neu, aktualisiert)</summary>
    public static (int Neu, int Aktualisiert) ImportObjekteCsv(string pfad, List<JsonObject> bestand)
    {
        var nachId = bestand.ToDictionary(o => J.Text(o, "id"));
        int neu = 0, akt = 0;
        foreach (var r in LeseDictCsv(pfad, [';', ','], true))
        {
            var vals = Aliase.ToDictionary(a => a.Feld, a => a.Namen.Select(n => r.GetValueOrDefault(n) ?? "").FirstOrDefault(v => v.Length > 0) ?? "");
            if (vals["id"].Length == 0) continue;
            var oid = Auswertung.CleanId(vals["id"]);
            if (nachId.TryGetValue(oid, out var o)) akt++;
            else
            {
                o = new JsonObject { ["id"] = oid, ["kontrollpunkte"] = new JsonArray(), ["link"] = "" };
                bestand.Add(o);
                nachId[oid] = o;
                neu++;
            }
            foreach (var k in new[] { "name", "adresse", "email", "gruppe" })
            {
                if (vals[k].Length > 0) o[k] = vals[k];
                if (!o.ContainsKey(k)) o[k] = "";
            }
        }
        return (neu, akt);
    }

    /// <summary>
    /// Objekt-ID ändern: das Objekt selbst und alle Stopps in den Touren. → Zahl der geänderten Stopps.
    /// Fehler (PlanerFehler), wenn die neue ID leer ist oder schon vergeben ist.
    /// </summary>
    public static int ObjektUmbenennen(IEnumerable<JsonObject> objekte, IEnumerable<JsonObject> touren, string alt, string neu)
    {
        neu = neu.Trim();
        if (neu.Length == 0) throw new PlanerFehler("Die ID darf nicht leer sein.");
        var liste = objekte.ToList();
        if (liste.Any(o => J.Text(o, "id") == neu)) throw new PlanerFehler($"Die ID {neu} gibt es schon.");
        var obj = liste.FirstOrDefault(o => J.Text(o, "id") == alt) ?? throw new PlanerFehler($"Objekt {alt} nicht gefunden.");
        var n = 0;
        foreach (var t in touren)
        {
            if (t["objekte"] is not JsonArray ids) continue;
            for (var i = 0; i < ids.Count; i++)
                if (ids[i] is JsonValue v && v.TryGetValue<string>(out var sid) && sid == alt) { ids[i] = neu; n++; }
            foreach (var e in J.ObjektListe(t["infos"]).Where(e => J.Text(e, "id") == alt)) e["id"] = neu;
        }
        obj["id"] = neu;
        return n;
    }

    /// <summary>OpenStreetMap-Link zum Ereignis (leer ohne Koordinaten).</summary>
    public static string KartenLink(JsonObject e)
    {
        if (!double.TryParse(J.Text(e, "lat"), NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            || !double.TryParse(J.Text(e, "lon"), NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)) return "";
        FormattableString s = $"https://www.openstreetmap.org/?mlat={lat:F6}&mlon={lon:F6}#map=18/{lat:F6}/{lon:F6}";
        return s.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Abgelaufene Sonderobjekte aus allen Touren nehmen (beim Veröffentlichen). → Anzahl entfernter Stopps.</summary>
    public static int AbgelaufeneAusTouren(IEnumerable<JsonObject> objekte, IEnumerable<JsonObject> touren, DateTime? heute = null)
    {
        var abg = objekte.Where(o => !Tagesplan.Aktiv(o, heute)).Select(o => J.Text(o, "id")).ToHashSet();
        var n = 0;
        foreach (var t in touren)
        {
            var ids = J.Liste(t, "objekte");
            n += ids.Count(abg.Contains);
            if (ids.Any(abg.Contains)) Marken.AusTourEntfernen(t, abg);
        }
        return n;
    }

    // ---------------------------------------------------------------- Admin-Änderungen aus der Streife-App

    /// <summary>Admin-Änderungen aus Nextcloud (Ordner Aenderungen), nur die der letzten 20 Stunden, älteste zuerst.</summary>
    public static List<JsonObject> AdminBefehle(Dav dav, DateTimeOffset? jetzt = null)
    {
        var grenze = (jetzt ?? DateTimeOffset.UtcNow).ToUnixTimeMilliseconds() - (long)BefehlGueltig.TotalMilliseconds;
        var aus = new List<JsonObject>();
        foreach (var n in dav.Dateien("Aenderungen"))
        {
            if (!n.EndsWith(".json")) continue;
            if (!long.TryParse(n.Split('_', 2)[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var t)) continue;
            if (t < grenze) continue;
            var raw = dav.Get($"Aenderungen/{n}");
            if (raw is not { Length: > 0 }) continue;
            try { if (JsonNode.Parse(Encoding.UTF8.GetString(raw)) is JsonObject b) aus.Add(b); }
            catch (JsonException) { /* unlesbare Änderung überspringen */ }
        }
        return [.. aus.OrderBy(Millisekunden)];
    }

    /// <summary>Zeitstempel einer Änderung in Millisekunden (JSON-Zahl, ganz oder mit Nachkommastellen).</summary>
    private static long Millisekunden(JsonObject b) =>
        b["zeit"] is JsonValue v ? v.TryGetValue<long>(out var l) ? l : v.TryGetValue<double>(out var d) ? (long)d : 0 : 0;

    public static void AdminBefehleLoeschen(Dav dav)
    {
        foreach (var n in dav.Dateien("Aenderungen").Where(n => n.EndsWith(".json"))) dav.Loeschen($"Aenderungen/{n}");
    }

    /// <summary>Lesbare Zeile zu einer Admin-Änderung.</summary>
    public static string BefehlText(JsonObject b, IEnumerable<JsonObject> objekte, IEnumerable<JsonObject> touren)
    {
        var on = objekte.GroupBy(o => J.Text(o, "id")).ToDictionary(g => g.Key, g => J.Text(g.Last(), "name"));
        var tn = touren.GroupBy(t => J.Text(t, "id")).ToDictionary(g => g.Key, g => J.Text(g.Last(), "name") is { Length: > 0 } n ? n : g.Key);
        var wann = DateTimeOffset.FromUnixTimeMilliseconds(Millisekunden(b)).ToLocalTime().ToString("dd.MM. HH:mm", CultureInfo.InvariantCulture);
        var oid = J.Text(b, "oid");
        var obj = $"{oid} {on.GetValueOrDefault(oid, "")}".Trim();
        string Tour(string id) => tn.GetValueOrDefault(id, id);
        var tour = Tour(J.Text(b, "tourId"));
        var typ = J.Text(b, "typ");
        var wer = J.Text(b, "von").Length > 0 ? $" (von {J.Text(b, "von")})" : "";
        return typ switch
        {
            "entfernen" => $"{wann}  {obj} aus „{tour}“ entfernt{wer}",
            "hinzufuegen" => $"{wann}  {obj} zu „{tour}“ hinzugefügt{wer}",
            "verschieben" => $"{wann}  {obj} von „{tour}“ an „{Tour(J.Text(b, "nach"))}“ übergeben{wer}",
            "zuweisen" => $"{wann}  „{tour}“ zugewiesen an {(J.Text(b, "fahrer") is { Length: > 0 } f ? f : "– (Zuweisung gelöscht)")}{wer}",
            "tour_neu" => $"{wann}  neue Tour „{J.Text(b, "name")}“ angelegt{wer}",
            _ => $"{wann}  {typ}",
        };
    }
}

/// <summary>Text und Anhänge der Mail an den Kunden bei einer Meldung.</summary>
public static class KundenMeldung
{
    /// <summary>Text der Kunden-Mail. Mit Fotos steht hinter jeder Meldung, welche Fotos (Nummern wie im Anhang) dazugehören.</summary>
    public static string Text(JsonObject obj, IReadOnlyList<Ereignis> events, string? signatur, bool mitFotos, string? cache = null)
    {
        var nr = new Dictionary<Ereignis, List<int>>();
        if (mitFotos)
            foreach (var (n, e, _, _) in Auswertung.FotoListe(cache, events))
            {
                if (!nr.TryGetValue(e, out var l)) nr[e] = l = [];
                l.Add(n);
            }
        string Zeile(Ereignis e) => Auswertung.Text(e) + (Auswertung.FotoHinweis(nr.GetValueOrDefault(e) ?? []) is { Length: > 0 } h ? $" ({h})" : "");
        var lines = new List<string>
        {
            "Sehr geehrte Damen und Herren,", "",
            $"bei der Kontrolle Ihres Objekts {J.Text(obj, "name")} ({J.Text(obj, "id")}) gab es folgende Meldung:",
        };
        if (J.Text(obj, "adresse").Length > 0) lines.Add($"Objektadresse: {J.Text(obj, "adresse")}");
        lines.Add("");
        foreach (var g in Auswertung.KontrollGruppen(events.OrderBy(e => e.Ortszeit)))   // je Kontrolle ein Block
        {
            if (g.Count == 1) lines.Add($"{g[0].Ortszeit:dd.MM.yyyy HH:mm} Uhr: {Zeile(g[0])}");
            else
            {
                lines.Add($"Kontrolle am {g[0].Ortszeit:dd.MM.yyyy} um {g[0].Ortszeit:HH:mm} Uhr:");
                lines.AddRange(g.Select(e => $"  - {e.Ortszeit:HH:mm} Uhr: {Zeile(e)}".Replace("\n", " – ")));
            }
        }
        var nFotos = nr.Values.Sum(v => v.Count);
        if (mitFotos && nFotos > 0)
        {
            lines.Add("");
            lines.Add($"Die Fotos ({nFotos}) finden Sie im Anhang. Die Nummer in Klammern hinter einer Meldung steht auch im Namen des Fotos.");
        }
        lines.Add("");
        lines.Add(signatur ?? "");
        return string.Join("\n", lines);
    }

    /// <summary>Anhänge [(Pfad, Dateiname)] – der Name beginnt mit der Nummer aus dem Mailtext und nennt die Meldung, z. B. Foto_02_2210_Vandalismus_1001_20261125.jpg.</summary>
    public static List<(string Pfad, string Name)> Anhaenge(string cache, IEnumerable<Ereignis> events)
    {
        var aus = new List<(string, string)>();
        foreach (var (n, e, _, p) in Auswertung.FotoListe(cache, events))
        {
            var bezug = Regex.Replace(KundenWachbuch.SafeName(Auswertung.FotoBezug(e).Replace(":", "")), @"[\s_]+", "-");
            if (bezug.Length > 40) bezug = bezug[..40];
            bezug = bezug.Trim('-');
            aus.Add((p!, $"Foto_{n:00}_{bezug}_{KundenWachbuch.SafeName(e["objekt"])}_{e.Ortszeit:yyyyMMdd}.jpg"));
        }
        return aus;
    }

    /// <summary>Mail über den SMTP-Zugang der Leitstelle versenden.</summary>
    public static Task SendenAsync(JsonObject einstellungen, string an, string betreff, string text, IEnumerable<(string Pfad, string Name)>? anhaenge = null)
    {
        var z = SmtpZugang.AusLeitstelle(einstellungen);
        if (z.Host.Length == 0) throw new PlanerFehler("SMTP-Server ist nicht eingetragen (Reiter Einstellungen)");
        return Mailversand.SendenAsync(z, an, betreff, text, (anhaenge ?? []).Select(a => Anhang.Foto(a.Name, File.ReadAllBytes(a.Pfad))));
    }
}
