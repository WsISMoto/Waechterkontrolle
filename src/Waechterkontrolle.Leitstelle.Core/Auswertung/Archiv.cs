using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Waechterkontrolle.Leitstelle.Core.Ereignisse;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>Ergebnis von <see cref="Archiv.MonatArchivieren"/>.</summary>
public sealed record ArchivErgebnis(List<string> Ids, int Fotos, long Bytes, int Fehler);

/// <summary>
/// Ältere Monate ins Archiv verschieben (Ordner JJJJ/JJJJ-MM mit events.json und Fotos, Suchindex archiv.db).
/// Es wird erst gelöscht, wenn die Kopie geprüft ist.
/// </summary>
public static class Archiv
{
    private static readonly JsonSerializerOptions Eingerueckt = new() { WriteIndented = true, IndentSize = 1, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonSerializerOptions Kompakt = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Erster Monat, der noch in der Cloud bleibt (der älteste von <paramref name="behalten"/> Monaten).</summary>
    public static (int Jahr, int Monat) Stichtag(DateOnly heute, int behalten)
    {
        var m = heute.Year * 12 + (heute.Month - 1) - behalten;
        return (m / 12, m % 12 + 1);
    }

    /// <summary>{ "JJJJ-MM": Ereignisse } für alle Monate, die älter als <paramref name="behalten"/> volle Monate sind.</summary>
    public static SortedDictionary<string, List<Ereignis>> MonateZumArchivieren(IEnumerable<Ereignis> events, DateOnly heute, int behalten = 3)
    {
        var cut = Stichtag(heute, behalten);
        var aus = new SortedDictionary<string, List<Ereignis>>(StringComparer.Ordinal);
        foreach (var e in events)
            if ((e.Zeit.Year, e.Zeit.Month).CompareTo(cut) < 0)
            {
                var ym = $"{e.Zeit.Year}-{e.Zeit.Month:00}";
                if (!aus.TryGetValue(ym, out var l)) aus[ym] = l = [];
                l.Add(e);
            }
        return aus;
    }

    private static string Sha(string pfad)
    {
        using var f = File.OpenRead(pfad);
        return Convert.ToHexStringLower(SHA256.HashData(f));
    }

    private static SqliteConnection Db(string archivOrdner)
    {
        Directory.CreateDirectory(archivOrdner);
        var con = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(archivOrdner, "archiv.db"), Pooling = false }.ToString());
        con.Open();
        foreach (var sql in new[]
        {
            "CREATE TABLE IF NOT EXISTS events (id TEXT PRIMARY KEY, ym TEXT, zeit TEXT, objekt TEXT, wichtig INTEGER, body TEXT, rec TEXT)",
            "CREATE INDEX IF NOT EXISTS ix_objekt ON events(objekt)",
            "CREATE INDEX IF NOT EXISTS ix_zeit ON events(zeit)",
        })
        {
            using var c = con.CreateCommand();
            c.CommandText = sql;
            c.ExecuteNonQuery();
        }
        return con;
    }

    /// <summary>Zum Vergleichen: klein, ß = ss.</summary>
    public static string Fold(string s) => s.ToLowerInvariant().Replace("ß", "ss");

    /// <summary>Suchtext eines Eintrags (klein geschrieben).</summary>
    public static string Body(JsonObject r)
    {
        var typ = J.Text(r, "typ");
        var teile = new[] { "objekt", "objektName", "kategorie", "text", "mitarbeiter", "fahrzeug", "tour", "kp", "kpStandort" }.Select(f => J.Text(r, f))
            .Append(Auswertung.ArtText(typ)).Append(J.Text(r, "terminStatus"));
        return Fold(string.Join(" ", teile.Where(p => p.Length > 0)));
    }

    public static void Indexieren(string archivOrdner, string ym, IEnumerable<JsonObject> records)
    {
        using var con = Db(archivOrdner);
        using var tx = con.BeginTransaction();
        foreach (var r in records)
        {
            using var c = con.CreateCommand();
            c.Transaction = tx;
            c.CommandText = "INSERT OR REPLACE INTO events VALUES ($id,$ym,$zeit,$objekt,$wichtig,$body,$rec)";
            c.Parameters.AddWithValue("$id", J.Text(r, "id"));
            c.Parameters.AddWithValue("$ym", ym);
            c.Parameters.AddWithValue("$zeit", J.Text(r, "zeit"));
            c.Parameters.AddWithValue("$objekt", J.Text(r, "objekt"));
            c.Parameters.AddWithValue("$wichtig", J.Haken(r, "wichtig") ? 1 : 0);
            c.Parameters.AddWithValue("$body", Body(r));
            c.Parameters.AddWithValue("$rec", r.ToJsonString(Kompakt));
            c.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>Index aus den events.json-Dateien neu aufbauen (z. B. nach Umzug auf einen anderen PC). → Anzahl Einträge.</summary>
    public static int IndexNeuAufbauen(string archivOrdner)
    {
        var db = Path.Combine(archivOrdner, "archiv.db");
        if (File.Exists(db)) File.Delete(db);
        var n = 0;
        if (!Directory.Exists(archivOrdner)) return 0;
        foreach (var jahr in Directory.GetDirectories(archivOrdner).Order())
            foreach (var monat in Directory.GetDirectories(jahr).Order())
            {
                var f = Path.Combine(monat, "events.json");
                if (!File.Exists(f) || JsonNode.Parse(File.ReadAllText(f)) is not JsonArray a) continue;
                var recs = a.OfType<JsonObject>().ToList();
                Indexieren(archivOrdner, Path.GetFileName(monat), recs);
                n += recs.Count;
            }
        return n;
    }

    /// <summary>
    /// Ein Monat ins Archiv: Fotos kopieren und prüfen, events.json schreiben, indexieren, danach aus Nextcloud und Cache löschen.
    /// Nichts wird gelöscht, bevor die Kopie geprüft ist; Ereignisse mit fehlenden Fotos bleiben, wo sie sind.
    /// </summary>
    public static ArchivErgebnis MonatArchivieren(string ym, IReadOnlyList<Ereignis> evs, string cache, string archivOrdner, IReadOnlyDictionary<string, string> crew,
        JsonObject status, Dav? dav = null, Action<string>? fortschritt = null)
    {
        var ordner = Path.Combine(archivOrdner, ym[..4], ym);
        Directory.CreateDirectory(Path.Combine(ordner, "Fotos"));
        var ok = new List<Ereignis>();
        int nFotos = 0;
        long nBytes = 0;
        foreach (var e in evs)
        {
            var rev = e.Revier.Length > 0 ? e.Revier : e["revier"];
            var fotos = J.Liste(e.Daten, "fotos").Select(f => (Quelle: Path.Combine(cache, "Fotos", rev, f), Ziel: Path.Combine(ordner, "Fotos", rev, f))).ToList();
            if (fotos.Any(f => !File.Exists(f.Quelle))) continue;   // Fotos fehlen im Cache → bleibt, wo es ist
            foreach (var (q, z) in fotos)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(z)!);
                if (!File.Exists(z) || Sha(z) != Sha(q)) File.Copy(q, z, true);
                if (Sha(z) != Sha(q)) throw new IOException($"Prüfsumme stimmt nicht: {z}");
                nFotos++;
                nBytes += new FileInfo(z).Length;
            }
            ok.Add(e);
            fortschritt?.Invoke($"{ym}: {ok.Count}/{evs.Count}");
        }
        var records = new Dictionary<string, JsonObject>();
        var jf = Path.Combine(ordner, "events.json");
        if (File.Exists(jf) && JsonNode.Parse(File.ReadAllText(jf)) is JsonArray alt)
            foreach (var r in alt.OfType<JsonObject>()) records[J.Text(r, "id")] = r;
        foreach (var e in ok)
        {
            var r = (JsonObject)e.Daten.DeepClone();
            r["fotoRevier"] = e.Revier.Length > 0 ? e.Revier : e["revier"];
            r["mitarbeiter"] = crew.GetValueOrDefault(e.Einsatz) ?? "";
            var st = status[e["id"]] as JsonObject;
            r["gesichtet"] = st is not null && J.Haken(st, "gesichtet");
            r["gemailt"] = J.Text(st, "gemailt");
            records[e["id"]] = r;
        }
        var tmp = jf + ".tmp";
        File.WriteAllText(tmp, new JsonArray(records.Values.Select(v => (JsonNode)v.DeepClone()).ToArray()).ToJsonString(Eingerueckt), new UTF8Encoding(false));
        File.Move(tmp, jf, true);
        var zurueck = (JsonNode.Parse(File.ReadAllText(jf)) as JsonArray ?? []).OfType<JsonObject>().Select(r => J.Text(r, "id")).ToHashSet();
        if (!ok.Select(e => e["id"]).All(zurueck.Contains)) throw new IOException("events.json unvollständig – es wird nichts gelöscht");
        Indexieren(archivOrdner, ym, ok.Select(e => records[e["id"]]));
        var fertig = new List<string>();
        var fehler = 0;
        foreach (var e in ok)
        {
            var rev = e.Revier.Length > 0 ? e.Revier : e["revier"];
            try
            {
                if (dav is not null)
                {
                    foreach (var f in J.Liste(e.Daten, "fotos")) dav.Loeschen($"Fotos/{rev}/{f}");
                    dav.Loeschen($"Ereignisse/{rev}/{e.Datei}");
                }
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException or InvalidOperationException)
            {
                fehler++;
                continue;   // in der Cloud nicht gelöscht → lokal behalten, sonst würde es neu geladen
            }
            foreach (var f in J.Liste(e.Daten, "fotos")) File.Delete(Path.Combine(cache, "Fotos", rev, f));
            File.Delete(Path.Combine(cache, "Ereignisse", rev, e.Datei));
            fertig.Add(e["id"]);
        }
        return new ArchivErgebnis(fertig, nFotos, nBytes, fehler);
    }

    /// <summary>Volltextsuche im Archiv (alle Suchwörter müssen vorkommen). von/bis: JJJJ-MM-TT.</summary>
    public static List<Ereignis> Suchen(string archivOrdner, string text = "", string objekt = "", string von = "", string bis = "", bool nurWichtig = false, int limit = 1000)
    {
        if (!File.Exists(Path.Combine(archivOrdner, "archiv.db"))) return [];
        using var con = Db(archivOrdner);
        using var c = con.CreateCommand();
        var sql = new StringBuilder("SELECT rec, ym FROM events WHERE 1=1");
        var i = 0;
        foreach (var term in Fold(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            sql.Append($" AND body LIKE $p{i}");
            c.Parameters.AddWithValue($"$p{i++}", $"%{term}%");
        }
        if (objekt.Trim().Length > 0) { sql.Append(" AND objekt = $objekt"); c.Parameters.AddWithValue("$objekt", objekt.Trim()); }
        if (von.Trim().Length > 0) { sql.Append(" AND substr(zeit,1,10) >= $von"); c.Parameters.AddWithValue("$von", von.Trim()); }
        if (bis.Trim().Length > 0) { sql.Append(" AND substr(zeit,1,10) <= $bis"); c.Parameters.AddWithValue("$bis", bis.Trim()); }
        if (nurWichtig) sql.Append(" AND wichtig = 1");
        sql.Append(" ORDER BY zeit DESC LIMIT $limit");
        c.Parameters.AddWithValue("$limit", limit);
        c.CommandText = sql.ToString();
        var aus = new List<Ereignis>();
        using var r = c.ExecuteReader();
        while (r.Read())
        {
            if (JsonNode.Parse(r.GetString(0)) is not JsonObject rec) continue;
            var ym = r.GetString(1);
            var rev = J.Text(rec, "fotoRevier") is { Length: > 0 } fr ? fr : J.Text(rec, "revier");
            var basis = Ereignis.Aus(rec, "", rev);
            aus.Add(basis.MitBasis(Path.Combine(archivOrdner, ym[..4], ym)));
        }
        return EreignisSpeicher.OhneErsetzte(aus);
    }
}
