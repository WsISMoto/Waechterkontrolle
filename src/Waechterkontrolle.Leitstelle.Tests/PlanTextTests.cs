using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core;

namespace Waechterkontrolle.Leitstelle.Tests;

public sealed class PlanTextTests
{
    private static readonly JsonNode F = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures.json")))!["mails"]!["plantext"]!;
    private static readonly DateTime Heute = new(2026, 12, 9);
    private static IEnumerable<string> Texte(JsonNode n) => n.AsArray().Select(x => (string)x!);

    [Fact]
    public void ParsePlan()
    {
        var gute = new List<JsonObject>();
        foreach (var (zeile, erwartet) in F["plan"]!.AsObject())
        {
            if (erwartet is JsonValue v)
            {
                var ex = Assert.Throws<FormatException>(() => Tagesplan.ParsePlan(zeile, Heute));
                Assert.Equal(((string)v!)["FEHLER: ".Length..], ex.Message);
                continue;
            }
            var e = Tagesplan.ParsePlan(zeile, Heute);
            Assert.True(J.Gleich(erwartet, J.AlsArray(e)), zeile + " => " + J.AlsArray(e).ToJsonString());
            gute.AddRange(e);
        }
        Assert.Equal((string)F["zeilen"]!, Tagesplan.PlanZeilen(gute));
        var objekt = new JsonObject { ["id"] = "1", ["plan"] = J.AlsArray(gute) };
        foreach (var (tag, erw) in F["tage"]!.AsObject())
        {
            var t = DateTime.Parse(tag, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal((string)erw![0]!, Tagesplan.TagText(objekt, t));
            Assert.Equal((string)erw[1]!, Tagesplan.TagText(objekt, t, false));
            Assert.Equal(Texte(erw[2]!), Tagesplan.FuerTag(objekt, t).Select(e => J.Text(e, "art")));
        }
        foreach (var (tag, erw) in F["sommer"]!.AsObject())
            Assert.Equal((bool)erw!, Tagesplan.IstSommerzeit(DateTime.Parse(tag, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void TermineZeitfensterImportUndKategorien()
    {
        var n = "\n";
        Assert.Equal(F["termine"]!.AsArray().Select(x => ((string)x!["zeit"]!, string.Join(",", Texte(x["tage"]!)))),
            Tagesplan.ParseTermine("22:00" + n + "5:30; Mo-Fr" + n + "23:15; Sa,So,Mo").Select(x => (x.Zeit, string.Join(",", x.Tage))));
        Assert.Equal((string)F["termine_txt"]!, Tagesplan.TermineZeilen(Tagesplan.ParseTermine("22:00" + n + "5:30; Mo-Fr")));
        Assert.Equal(F["zf"]!.AsArray().Select(x => ((string)x!["von"]!, (string)x["bis"]!, string.Join(",", Texte(x["tage"]!)))),
            Tagesplan.ParseZeitfenster("18:00-22:00" + n + "8:00–9:30; Sa-So").Select(x => (x.Von, x.Bis, string.Join(",", x.Tage))));
        Assert.Equal((string)F["zf_txt"]!, Tagesplan.ZeitfensterZeilen(Tagesplan.ParseZeitfenster("18:00-22:00; Mo,Di")));
        Assert.Equal(Texte(F["termine_fehler"]!), new[] { "25:00", "10:00; Xx", "10:00; Mo-Xx", "abc" }.Select(x => Assert.Throws<FormatException>(() => Tagesplan.ParseTermine(x)).Message));
        Assert.Equal(Texte(F["zf_fehler"]!), new[] { "18:00", "18:00-25:00" }.Select(x => Assert.Throws<FormatException>(() => Tagesplan.ParseZeitfenster(x)).Message));

        var t = "\t";
        var tab = string.Join(n, new[]
        {
            new[] { "Objekt", "Vorgabe", "ImObj", "Anzahl", "je", "Tage", "Was", "Bem" }, new[] { "101", "", "", "2", "Tag", "Mo-Fr", "K", "nur Sommerzeit" },
            ["101", "", "", "1", "Tag", "Mo-Fr", "zu", "Mär-Okt Tor"], ["102", "", "", "3", "Woche", "Mo-So", "K", ""], ["x", "y"], ["103", "", "", "", "", "Mo", "", ""],
            ["104", "", "", "1", "", "Mo", "auf", "", "", "", "", "", "", "Frage"],
        }.Select(r => string.Join(t, r)));
        var (plaene, fehler) = Tagesplan.ListeImportieren(tab, Heute);
        Assert.Equal(Texte(F["import_fehler"]!), fehler);
        foreach (var (oid, erw) in F["import"]!.AsObject()) Assert.True(J.Gleich(erw, J.AlsArray(plaene[oid])), oid);
        Assert.Equal(3, plaene.Count);

        var kat = Tagesplan.ParseKategorien(string.Join(n, "Einbruch; wichtig", "Brand; wichtig; kein Foto", "Sonst; normal; Foto", "Nur Name", "  ", "X; j; ohne"));
        Assert.True(J.Gleich(F["kat"], J.AlsArray(kat)));
        Assert.Equal((string)F["kat_txt"]!, Tagesplan.KategorienZeilen(Tagesplan.ParseKategorien("Einbruch; wichtig" + n + "Sonst; normal; Foto")));
        var objekt = new JsonObject { ["id"] = "1", ["plan"] = new JsonArray(new JsonObject { ["art"] = "zu", ["tage"] = new JsonArray() }, new JsonObject { ["art"] = "auf", ["tage"] = new JsonArray("Mo") }) };
        var tour = new JsonObject { ["objekte"] = new JsonArray("1", "2"), ["verschluss"] = new JsonArray(0) };
        Assert.Equal(Texte(F["ohne_tour"]!), Tagesplan.OhneTour(objekt, [tour], new DateTime(2026, 12, 14)));
    }
}
