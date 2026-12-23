using System.IO.Compression;
using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core;

namespace Waechterkontrolle.Leitstelle.Tests;

public class SicherungTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lst-sich-" + Guid.NewGuid().ToString("N"));

    public SicherungTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { /* Temp */ } }

    [Fact]
    public void Faellig_einmalTaeglichAbUhrzeit()
    {
        var e = new JsonObject { ["backup_auto"] = true, ["backup_uhr"] = "12:00" };
        Assert.False(Sicherung.Faellig(e, new DateTime(2026, 12, 9, 11, 59, 0)));
        Assert.True(Sicherung.Faellig(e, new DateTime(2026, 12, 9, 12, 0, 0)));
        e["backup_last"] = "2026-12-09";
        Assert.False(Sicherung.Faellig(e, new DateTime(2026, 12, 9, 18, 0, 0)));
        e["backup_auto"] = false;
        e["backup_last"] = "";
        Assert.False(Sicherung.Faellig(e, new DateTime(2026, 12, 10, 18, 0, 0)));
    }

    [Fact]
    public void Sichern_zipMitOrdnern_ohneAusgeschlossenes_undAltesWirdGeloescht()
    {
        var quelle = Path.Combine(_dir, "daten");
        Directory.CreateDirectory(Path.Combine(quelle, "cache"));
        File.WriteAllText(Path.Combine(quelle, "objekte.json"), "[]");
        File.WriteAllText(Path.Combine(quelle, "cache", "gross.bin"), "x");
        var ziel = Path.Combine(_dir, "ziel");
        var q = new[] { new Sicherung.Quelle("Leitstelle", quelle, ["cache"]) };
        var (pfad, anzahl, _) = Sicherung.Sichern(ziel, q, 2, new DateTime(2026, 12, 1, 12, 0, 0));
        Assert.Equal(1, anzahl);
        using (var z = ZipFile.OpenRead(pfad))
        {
            Assert.Contains(z.Entries, e => e.FullName.EndsWith("objekte.json", StringComparison.Ordinal));
            Assert.DoesNotContain(z.Entries, e => e.FullName.Contains("gross.bin", StringComparison.Ordinal));
        }
        Sicherung.Sichern(ziel, q, 2, new DateTime(2026, 12, 2, 12, 0, 0));
        var (_, _, geloescht) = Sicherung.Sichern(ziel, q, 2, new DateTime(2026, 12, 3, 12, 0, 0));
        Assert.Single(geloescht);
        Assert.Equal(2, Directory.GetFiles(ziel, "Waechterkontrolle-Sicherung_*.zip").Length);
        Assert.NotNull(Sicherung.Letzte(ziel));
    }
}
