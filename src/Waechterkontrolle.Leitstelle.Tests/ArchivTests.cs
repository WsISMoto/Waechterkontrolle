using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Ereignisse;

namespace Waechterkontrolle.Leitstelle.Tests;

public sealed class ArchivTests : IDisposable
{
    private static readonly JsonNode F = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures.json")))!["mails"]!["archiv"]!;
    private readonly string _o = Directory.CreateTempSubdirectory("arch").FullName;
    public void Dispose() => Directory.Delete(_o, true);

    private (string Cache, string Archiv, List<Ereignis> Events) Vorbereiten()
    {
        var cache = Path.Combine(_o, "cache"); var archiv = Path.Combine(_o, "archiv");
        Directory.CreateDirectory(Path.Combine(cache, "Ereignisse", "1")); Directory.CreateDirectory(Path.Combine(cache, "Fotos", "1"));
        var aw = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures.json")))!["mails"]!["auswertung"]!["events"]!.AsArray();
        foreach (var e in aw) File.WriteAllText(Path.Combine(cache, "Ereignisse", "1", (string)e!["id"]! + ".json"), e.ToJsonString());
        foreach (var n in new[] { "a.jpg", "c.jpg" }) File.WriteAllBytes(Path.Combine(cache, "Fotos", "1", n), System.Text.Encoding.ASCII.GetBytes("JPEG" + n));
        return (cache, archiv, EreignisSpeicher.Laden(cache));
    }

    [Fact]
    public void StichtagUndMonate()
    {
        var (_, _, ev) = Vorbereiten();
        foreach (var (s, i) in new[] { (new DateOnly(2027, 3, 10), 3), (new DateOnly(2027, 1, 1), 3), (new DateOnly(2026, 12, 31), 12), (new DateOnly(2027, 2, 5), 0) }.Select((x, i) => (x, i)))
            Assert.Equal(((int)F["stichtage"]![i]![0]!, (int)F["stichtage"]![i]![1]!), Archiv.Stichtag(s.Item1, s.Item2));
        var monate = Archiv.MonateZumArchivieren(ev, new DateOnly(2027, 3, 10), 3);
        Assert.Equal(["2026-11"], monate.Keys);
        Assert.Equal(F["monate"]!["2026-11"]!.AsArray().Select(x => (string)x!).Order(), monate["2026-11"].Select(e => e["id"]).Order());
        Assert.Empty(Archiv.MonateZumArchivieren(ev, new DateOnly(2026, 12, 1), 3));
        Assert.Equal((string)F["body"]!, Archiv.Body(new JsonObject { ["objekt"] = "100", ["objektName"] = "Ö Ä", ["typ"] = "vorkommnis", ["text"] = "Straße", ["kategorie"] = "Einbruch" }));
    }

    [Fact]
    public void ArchivierenSchreibtEventsJsonUndSucheFindetDasselbe()
    {
        var (cache, archiv, ev) = Vorbereiten();
        var status = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures.json")))!["mails"]!["auswertung"]!["status"]!.DeepClone();
        var res = Archiv.MonatArchivieren("2026-11", Archiv.MonateZumArchivieren(ev.OrderBy(e => int.Parse(e["id"][1..])), new DateOnly(2027, 3, 10), 3)["2026-11"], cache, archiv, Auswertung.CrewMap(ev), status);
        Assert.Equal(F["res"]!["ids"]!.AsArray().Select(x => (string)x!).Order(), res.Ids.Order());
        Assert.Equal(((int)F["res"]!["fotos"]!, (long)F["res"]!["bytes"]!, (int)F["res"]!["fehler"]!), (res.Fotos, res.Bytes, res.Fehler));
        Assert.Equal((string)F["events_json"]!, File.ReadAllText(Path.Combine(archiv, "2026", "2026-11", "events.json")).Replace("\r\n", "\n"));
        Assert.Equal(F["uebrig"]!.AsArray().Select(x => (string)x!), Directory.GetFiles(Path.Combine(cache, "Ereignisse", "1")).Select(Path.GetFileName));
        Assert.Equal(F["fotos_uebrig"]!.AsArray().Select(x => (string)x!), Directory.GetFiles(Path.Combine(cache, "Fotos", "1")).Select(Path.GetFileName));

        Assert.Equal(F["suche"]!["alle"]!.AsArray().Select(x => (string)x!), Archiv.Suchen(archiv).Select(e => e["id"]));
        Assert.Equal(F["suche"]!["text"]!.AsArray().Select(x => (string)x!), Archiv.Suchen(archiv, "VANDALISMUS").Select(e => e["id"]));
        Assert.Equal(F["suche"]!["obj"]!.AsArray().Select(x => (string)x!), Archiv.Suchen(archiv, objekt: "200").Select(e => e["id"]));
        Assert.Equal(F["suche"]!["wichtig"]!.AsArray().Select(x => (string)x!), Archiv.Suchen(archiv, nurWichtig: true).Select(e => e["id"]));
        Assert.Equal(F["suche"]!["datum"]!.AsArray().Select(x => (string)x!), Archiv.Suchen(archiv, von: "2026-11-26", bis: "2026-11-26").Select(e => e["id"]));
        Assert.Equal(11, Archiv.IndexNeuAufbauen(archiv));
        Assert.Equal(11, Archiv.Suchen(archiv).Count);
        Assert.StartsWith(Path.Combine(archiv, "2026", "2026-11"), Archiv.Suchen(archiv)[0].Basis);
    }
}
