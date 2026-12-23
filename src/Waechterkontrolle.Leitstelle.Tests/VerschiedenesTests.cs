using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Ereignisse;

namespace Waechterkontrolle.Leitstelle.Tests;

public sealed class VerschiedenesTests : IDisposable
{
    private static readonly JsonNode F = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures.json")))!["mails"]!["verschiedenes"]!;
    private readonly string _o = Directory.CreateTempSubdirectory("versch").FullName;
    public void Dispose() => Directory.Delete(_o, true);
    private static List<JsonObject> L(JsonNode n) => n.AsArray().Select(x => (JsonObject)x!.DeepClone()).ToList();

    [Fact]
    public void KundenMailUndAnhaenge()
    {
        var aw = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures.json")))!["mails"]!["auswertung"]!;
        Directory.CreateDirectory(Path.Combine(_o, "Fotos", "1"));
        foreach (var n in new[] { "a.jpg", "b.jpg", "c.jpg" }) File.WriteAllBytes(Path.Combine(_o, "Fotos", "1", n), [1]);
        var evs = aw["events"]!.AsArray().Select(e => Ereignis.Aus((JsonObject)e!.DeepClone(), "", "1")).ToList();
        var wahl = evs.Where(e => e["id"] is "e2" or "e3" or "e4" or "e5" or "e6").ToList();
        var obj = (JsonObject)aw["objekte"]![0]!;
        Assert.Equal((string)F["body"]![0]!, KundenMeldung.Text(obj, wahl, "Mit freundlichen Grüßen", true, _o));
        Assert.Equal((string)F["body"]![1]!, KundenMeldung.Text(obj, wahl, "Gruß", false));
        Assert.Equal((string)F["body"]![2]!, KundenMeldung.Text(obj, [wahl[3]], null, true, _o));
        Assert.Equal(F["att"]!.AsArray().Select(x => ((string)x![0]!, (string)x[1]!)), KundenMeldung.Anhaenge(_o, wahl).Select(a => (Path.GetFileName(a.Pfad), a.Name)));
    }

    [Fact]
    public void CsvImportKartenlinkUndBefehle()
    {
        var datei = Path.Combine(_o, "t.csv");
        var n = "\n";
        File.WriteAllText(datei, "Tour;Revier;Objekte" + n + "Nacht 1;1;101, 102!, 101,  103 x+" + n + "Nacht 2;2;103" + n + "Leer;3;" + n + ";4;105" + n + "Nacht 1;9;7", new System.Text.UTF8Encoding(true));
        var objekte = new List<JsonObject> { new() { ["id"] = "103", ["name"] = "Drei" } };
        var touren = new List<JsonObject> { new() { ["id"] = "alt", ["name"] = "Nacht 2", ["revier"] = "x", ["objekte"] = new JsonArray("1") } };
        var (nt, no) = Stammdaten.ImportTourenCsv(datei, objekte, touren);
        foreach (var t in touren) t.Remove("id");
        Assert.Equal(((int)F["touren_csv"]![0]!, (int)F["touren_csv"]![1]!), (nt, no));
        Assert.True(J.Gleich(F["touren_csv"]![2], J.AlsArray(touren)));
        Assert.True(J.Gleich(F["touren_csv"]![3], J.AlsArray(objekte)));

        File.WriteAllText(datei, "Kd.-Nr.,Firma,Anschrift,E-Mail,Revier" + n + "0101,Müller,Weg 1,m@x.de,2" + n + "103,,,," + n + ",ohne,,," + n + "0102;a");
        var ob2 = new List<JsonObject> { new() { ["id"] = "103", ["name"] = "Drei", ["adresse"] = "alt" } };
        var (a, u) = Stammdaten.ImportObjekteCsv(datei, ob2);
        File.WriteAllText(datei, "Objekt;Name;Adresse" + n + "7;Sieben;Gasse");
        var (a2, u2) = Stammdaten.ImportObjekteCsv(datei, ob2);
        Assert.Equal(new[] { 2, 1, 1, 0 }, new[] { a, u, a2, u2 });
        Assert.True(J.Gleich(F["objekte_csv"]![4], J.AlsArray(ob2)));

        var ob = new List<JsonObject> { new() { ["id"] = "1", ["gueltig_bis"] = "2026-12-01" }, new() { ["id"] = "2" }, new() { ["id"] = "3", ["gueltig_von"] = "2027-01-01" } };
        var tr = L(F["abgelaufen"]![1]!);   // nur Struktur: Eingang neu aufbauen
        tr = [JsonNode.Parse("{\"id\":\"t1\",\"objekte\":[\"1\",\"2\",\"3\",\"1\"],\"verschluss\":[0,1,3],\"aufschluss\":[2],\"name\":\"A\"}")!.AsObject(), JsonNode.Parse("{\"id\":\"t2\",\"objekte\":[\"2\"],\"name\":\"B\"}")!.AsObject()];
        Assert.Equal((int)F["abgelaufen"]![0]!, Stammdaten.AbgelaufeneAusTouren(ob, tr, new DateTime(2026, 12, 9)));
        Assert.True(J.Gleich(F["abgelaufen"]![1], J.AlsArray(tr)));

        var zeit = (long)F["zeit"]!;
        var on = new List<JsonObject> { new() { ["id"] = "5", ["name"] = "Fünf" } };
        var tn = new List<JsonObject> { new() { ["id"] = "t1", ["name"] = "Nacht A" } };
        var befehle = new[]
        {
            "{\"typ\":\"entfernen\",\"oid\":\"5\",\"tourId\":\"t1\",\"von\":\"Ann\"}", "{\"typ\":\"hinzufuegen\",\"oid\":\"6\",\"tourId\":\"tx\"}",
            "{\"typ\":\"verschieben\",\"oid\":\"5\",\"tourId\":\"t1\",\"nach\":\"t9\"}", "{\"typ\":\"zuweisen\",\"tourId\":\"t1\",\"fahrer\":\"\"}",
            "{\"typ\":\"zuweisen\",\"tourId\":\"t1\",\"fahrer\":\"Bob\",\"von\":\"X\"}", "{\"typ\":\"was\"}",
        }.Select(j => { var b = JsonNode.Parse(j)!.AsObject(); b["zeit"] = zeit; return Stammdaten.BefehlText(b, on, tn); });
        Assert.Equal(F["befehle"]!.AsArray().Select(x => (string)x!), befehle);
        Assert.Contains("neue Tour", Stammdaten.BefehlText(new JsonObject { ["zeit"] = zeit, ["typ"] = "tour_neu", ["name"] = "X" }, on, tn));

        var maps = new[] { "{\"lat\":\"48.1\",\"lon\":11.5}", "{\"lat\":\"x\",\"lon\":1}", "{}", "{\"lat\":52.5200066,\"lon\":13.404954}" }.Select(j => Stammdaten.KartenLink(JsonNode.Parse(j)!.AsObject()));
        Assert.Equal(F["maps"]!.AsArray().Select(x => (string)x!), maps);
    }
}
