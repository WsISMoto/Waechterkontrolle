using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>
/// Datensicherung: alle Daten der Leitstelle als ZIP in einen Ordner (USB-Platte, Netzlaufwerk).
/// Datenbanken werden über die SQLite-Sicherung kopiert (stimmiger Stand auch während des Schreibens).
/// </summary>
public static class Sicherung
{
    public const string Praefix = "Waechterkontrolle-Sicherung_";

    public sealed record Quelle(string Name, string Ordner, string[] Ohne);

    public static string StandardOrdner() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents", "Waechterkontrolle-Sicherung");

    private static IEnumerable<(string Pfad, string Rel)> Dateien(string basis, string[] ohne)
    {
        if (!Directory.Exists(basis)) yield break;
        foreach (var p in Directory.EnumerateFiles(basis, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var rel = Path.GetRelativePath(basis, p);
            var teile = rel.Split(Path.DirectorySeparatorChar);
            if (teile.Any(ohne.Contains) || p.EndsWith(".tmp", StringComparison.Ordinal) || p.EndsWith("-journal", StringComparison.Ordinal)) continue;
            yield return (p, rel.Replace('\\', '/'));
        }
    }

    /// <summary>→ (ZIP-Datei, Anzahl Dateien, gelöschte alte Sicherungen)</summary>
    public static (string Pfad, int Anzahl, List<string> Geloescht) Sichern(string ziel, IReadOnlyList<Quelle> quellen, int behalten = 14, DateTime? jetzt = null)
    {
        Directory.CreateDirectory(ziel);
        var t = jetzt ?? DateTime.Now;
        var name = Path.Combine(ziel, $"{Praefix}{t:yyyy-MM-dd_HHmm}.zip");
        var tmp = name + ".tmp";
        var n = 0;
        var zielVoll = Path.GetFullPath(ziel);
        using (var fs = File.Create(tmp))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            foreach (var q in quellen)
                foreach (var (pfad, rel) in Dateien(q.Ordner, q.Ohne))
                {
                    if (Path.GetFullPath(pfad).StartsWith(zielVoll + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;   // Sicherungsordner im Datenordner: nicht sich selbst sichern
                    try
                    {
                        if (pfad.EndsWith(".db", StringComparison.OrdinalIgnoreCase)) DbSichern(zip, pfad, $"{q.Name}/{rel}");
                        else zip.CreateEntryFromFile(pfad, $"{q.Name}/{rel}", CompressionLevel.Optimal);
                        n++;
                    }
                    catch (Exception e) when (e is IOException or SqliteException or UnauthorizedAccessException) { /* Datei gerade gesperrt: beim nächsten Mal */ }
                }
            var info = zip.CreateEntry("LIESMICH.txt");
            using var w = new StreamWriter(info.Open(), new UTF8Encoding(false));
            w.Write($"Datensicherung Wächterkontrolle vom {t:dd.MM.yyyy HH:mm}\n\nInhalt:\n" + string.Concat(quellen.Select(q => $"  {q.Name}/  <-  {q.Ordner}\n"))
                    + "\nWiederherstellen: Programm beenden, die Ordner aus dieser ZIP-Datei an die genannten Orte zurückkopieren, Programm starten.\n");
        }
        File.Move(tmp, name, true);
        var alte = Directory.GetFiles(ziel, Praefix + "*.zip").Order(StringComparer.Ordinal).ToList();
        var weg = new List<string>();
        foreach (var p in alte.Take(Math.Max(0, alte.Count - Math.Max(1, behalten))))
        {
            try { File.Delete(p); weg.Add(Path.GetFileName(p)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* bleibt liegen, nächstes Mal */ }
        }
        return (name, n, weg);
    }

    private static void DbSichern(ZipArchive zip, string pfad, string arc)
    {
        var kopie = Path.GetTempFileName();
        try
        {
            using (var q = new SqliteConnection($"Data Source={pfad};Pooling=False"))
            using (var z = new SqliteConnection($"Data Source={kopie};Pooling=False"))
            {
                q.Open();
                z.Open();
                q.BackupDatabase(z);
            }
            zip.CreateEntryFromFile(kopie, arc, CompressionLevel.Optimal);
        }
        finally
        {
            File.Delete(kopie);
        }
    }

    /// <summary>Einmal täglich ab der eingestellten Uhrzeit (verpasste Sicherung wird beim nächsten Start nachgeholt).</summary>
    public static bool Faellig(System.Text.Json.Nodes.JsonObject einst, DateTime? jetzt = null)
    {
        if (!J.Haken(einst, "backup_auto")) return false;
        var t = jetzt ?? DateTime.Now;
        var teile = (J.Text(einst, "backup_uhr").Length > 0 ? J.Text(einst, "backup_uhr") : "12:00").Split(':');
        var (h, m) = teile.Length == 2 && int.TryParse(teile[0], out var a) && int.TryParse(teile[1], out var b) ? (a, b) : (12, 0);
        return (t.Hour, t.Minute).CompareTo((h, m)) >= 0 && J.Text(einst, "backup_last") != t.ToString("yyyy-MM-dd");
    }

    public static string? Letzte(string ziel)
    {
        try { return Directory.Exists(ziel) ? Directory.GetFiles(ziel, Praefix + "*.zip").Order(StringComparer.Ordinal).LastOrDefault() : null; }
        catch (IOException) { return null; }
    }
}
