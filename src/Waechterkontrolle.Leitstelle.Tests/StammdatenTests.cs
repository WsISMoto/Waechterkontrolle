using System.Text;
using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;

namespace Waechterkontrolle.Leitstelle.Tests;

public sealed class StammdatenTests : IDisposable
{
    private static readonly JsonNode F = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures.json")))!["mails"]!["stamm"]!;
    private readonly string _o = Directory.CreateTempSubdirectory("stamm").FullName;
    private readonly FakeNextcloud _server = new();
    public StammdatenTests() { _server.Ordner.Add("Freigabe"); _server.Ordner.Add("Freigabe/Waechterkontrolle"); }
    public void Dispose() => Directory.Delete(_o, true);

    private Dav Neu() => new("https://cloud.test", "u", "p", "Freigabe/Waechterkontrolle", merker: "", handler: _server);
    private static JsonObject O(string json) => (JsonObject)JsonNode.Parse(json)!;
    private static List<JsonObject> L(JsonNode n) => n.AsArray().Select(x => (JsonObject)x!).ToList();
    private void Ablegen(string pfad, string text) => _server.Dateien["Freigabe/Waechterkontrolle/" + pfad] = (Encoding.UTF8.GetBytes(text), "e" + _server.Dateien.Count);
    private string Lesen(string pfad) => Encoding.UTF8.GetString(_server.Dateien["Freigabe/Waechterkontrolle/" + pfad].Inhalt);

    [Fact]
    public void StatusUndStammdaten()
    {
        var a = O("{'e1': {'gesichtet': true, '_ts': {'gesichtet': 10.0}}, 'e2': {'gemailt': 'x', 'korr': 1, '_ts': {'gemailt': 5.0}}}".Replace('\'', '"'));
        var b = O("{'e1': {'gesichtet': false, '_ts': {'gesichtet': 20.0}}, 'e3': {'gesichtet': true}, 'e2': {'gemailt': 'y', '_ts': {'gemailt': 5.0}}}".Replace('\'', '"'));
        Assert.True(J.Gleich(F["status"], Abgleich.StatusMerge(a, b)));
        Assert.True(J.Gleich(F["status2"], Abgleich.StatusMerge(b, a)));

        var ob = L(JsonNode.Parse("[{'id':'1','name':'A','info':'alt'},{'id':'2','name':'B'}]".Replace('\'', '"'))!);
        var ol = L(JsonNode.Parse("[{'id':'1','name':'A','info':'neu lokal'},{'id':'3','name':'C'}]".Replace('\'', '"'))!);
        var orr = L(JsonNode.Parse("[{'id':'1','name':'A2','info':'alt'},{'id':'2','name':'B'},{'id':'4','name':'D'}]".Replace('\'', '"'))!);
        var cb = O("{'qrKey':'k0','kategorien':[{'name':'a'}],'x':1}".Replace('\'', '"'));
        var cl = O("{'qrKey':'k1','kategorien':[{'name':'a'},{'name':'b'}],'x':1}".Replace('\'', '"'));
        var cr = O("{'qrKey':'k2','kategorien':[{'name':'a'}],'x':2,'neu':null}".Replace('\'', '"'));
        var mit = Abgleich.MergeDaten((ob, [], cb), (ol, [], cl), (orr, [], cr));
        Assert.True(J.Gleich(F["mit"]!["objekte"], J.AlsArray(mit.Objekte)));
        Assert.True(J.Gleich(F["mit"]!["config"], mit.Config));
        var ohne = Abgleich.MergeDaten(null, (ol, [], cl), (orr, [], cr));
        Assert.True(J.Gleich(F["ohne"]!["objekte"], J.AlsArray(ohne.Objekte)));
        Assert.True(J.Gleich(F["ohne"]!["config"], ohne.Config));

        var cfg = O("{'kategorien':[{'name':'T\u00fcr offen'},{'name':'T\u00fcren kaputt'},{'name':'Tor zu'},{'name':'Sonstiges'}]}".Replace('\'', '"'));
        Konfiguration.TuerTorUmbenennen(cfg); Konfiguration.PlatzverweisErgaenzen(cfg); Konfiguration.ScharfErgaenzen(cfg);
        Assert.True(J.Gleich(F["cfg"], cfg));
        Assert.False(Konfiguration.ScharfErgaenzen(cfg));
        Assert.Equal(F["tuer"]!.AsArray().Select(x => (string)x!), new[] { "T\u00fcr offen", "T\u00fcren", "T\u00fcr/Tor", "Haust\u00fcr und T\u00fcren" }.Select(Konfiguration.TuerTor));
        var tag = new DateOnly(2026, 12, 10);
        Assert.Equal(F["hv"]!.AsArray().Select(x => (bool)x!), new[] { "09.12.2026", "10.12.2026", "2026-12-09", "", "quark" }.Select(s => Hausverbote.Abgelaufen(new JsonObject { ["bis"] = s }, tag)));
        Assert.Equal(F["fotoid"]!.AsArray().Select(x => (string)x!), new[] { "HV2026_2.jpg", "HV2026.jpg" }.Select(Hausverbote.FotoId));
    }

    [Fact]
    public void StatusSyncSchreibtNurBeiAenderungUndSchuetztBeschaedigtes()
    {
        var dav = Neu();
        var lokal = new JsonObject();
        Abgleich.StatusSetzen(lokal, "e1", ("gesichtet", true));
        var m = Abgleich.StatusSync(dav, lokal);
        Assert.True(J.Haken((JsonObject)m["e1"]!, "gesichtet"));
        Assert.Contains("leitstelle-status.json", string.Join(",", _server.Dateien.Keys));
        var n = _server.Anfragen.Count(x => x.StartsWith("PUT"));
        Abgleich.StatusSync(dav, lokal);
        Assert.Equal(n, _server.Anfragen.Count(x => x.StartsWith("PUT")));
        Ablegen("leitstelle-status.json", "{kaputt");
        Assert.Throws<PlanerFehler>(() => Abgleich.StatusSync(dav, lokal));
        Assert.Equal("{kaputt", Lesen("leitstelle-status.json"));
    }

    [Fact]
    public void DatenSyncFuehrtZusammenUndLaedtHoch()
    {
        var dav = Neu();
        Ablegen("objekte.json", "[{\"id\":\"1\",\"name\":\"A2\"}]");
        Ablegen("config.json", "{\"qrKey\":\"k2\"}");
        var lokalOb = new List<JsonObject> { O("{\"id\":\"3\",\"name\":\"C\"}") };
        var r = Abgleich.DatenSync(dav, (lokalOb, [], O("{\"qrKey\":\"k1\"}")), null);
        Assert.Equal(["1", "3"], r.Objekte.Select(o => J.Text(o, "id")).Order());
        Assert.Equal("k2", J.Text(r.Config, "qrKey"));
        Assert.Contains("objekte", r.Hochgeladen);
        Assert.DoesNotContain("config", r.Hochgeladen);
        Assert.DoesNotContain("touren", r.Hochgeladen);   // leer und nicht vorhanden: nicht anlegen
        Assert.Contains("\"3\"", Lesen("objekte.json"));
        Ablegen("touren.json", "[1,");
        Assert.Throws<PlanerFehler>(() => Abgleich.DatenSync(dav, (lokalOb, [], new JsonObject()), null));
    }

    [Fact]
    public void BesonderheitenUndHausverboteRaeumenAuf()
    {
        var dav = Neu();
        var heute = new DateOnly(2026, 12, 10);
        Ablegen("Besonderheiten/B1.json", "{\"objekt\":\"1\",\"ab\":\"2026-12-01\",\"bis\":\"2026-12-20\",\"quelle\":\"App\"}");
        Ablegen("Besonderheiten/B2.json", "{\"objekt\":\"1\",\"bis\":\"2026-11-01\",\"quelle\":\"Leitstelle\"}");   // > 14 Tage vorbei
        Ablegen("Besonderheiten/B3.json", "{\"objekt\":\"1\",\"bis\":\"2026-11-01\",\"quelle\":\"App\"}");           // ungeprueft -> bleibt
        Ablegen("Besonderheiten/B4.json", "kaputt");
        var bs = Besonderheiten.Sync(dav, Path.Combine(_o, "c"), heute);
        Assert.Equal(["B1", "B3"], bs.Select(b => J.Text(b, "id")).Order());
        Assert.DoesNotContain("Besonderheiten/B2.json", string.Join(",", _server.Dateien.Keys));
        Assert.Equal(2, Besonderheiten.CacheLaden(Path.Combine(_o, "c")).Count);
        Assert.True(Besonderheiten.Gilt(bs.First(b => J.Text(b, "id") == "B1"), heute));
        Assert.True(Besonderheiten.Offen(bs[0]));

        Ablegen("Hausverbote/H1.json", "{\"objekt\":\"1\",\"bis\":\"2026-12-31\",\"fotos\":[\"H1_1.jpg\"]}");
        Ablegen("Hausverbote/H1_1.jpg", "JPEG1");
        Ablegen("Hausverbote/H2.json", "{\"objekt\":\"1\",\"bis\":\"09.12.2026\",\"fotos\":[\"H2_1.jpg\"]}");
        Ablegen("Hausverbote/H2_1.jpg", "JPEG2");
        Ablegen("Hausverbote/H9_1.jpg", "verwaist");
        var hv = Hausverbote.Sync(dav, Path.Combine(_o, "hv"), heute);
        Assert.Equal(["H1"], hv.Select(h => J.Text(h, "id")));
        Assert.Equal(["Hausverbote/H1.json", "Hausverbote/H1_1.jpg"], _server.Dateien.Keys.Where(k => k.Contains("Hausverbote/")).Select(k => k[(k.IndexOf("Hausverbote/"))..]).Order(StringComparer.Ordinal));
        Assert.True(File.Exists(Path.Combine(_o, "hv", "H1_1.jpg")));

        var neu = Hausverbote.Speichern(dav, O("{\"objekt\":\"1\",\"bis\":\"2027-01-01\",\"id\":\"H5\"}"), [Encoding.ASCII.GetBytes("A"), Encoding.ASCII.GetBytes("B")], Path.Combine(_o, "hv"));
        Assert.Equal(["H5_1.jpg", "H5_2.jpg"], J.Liste(neu, "fotos"));
        Hausverbote.FotoLoeschen(dav, neu, "H5_1.jpg", Path.Combine(_o, "hv"));
        Hausverbote.Aufheben(dav, Hausverbote.Aufteilen(Hausverbote.CacheLaden(Path.Combine(_o, "hv"), heute)).Aktive[0], Path.Combine(_o, "hv"));
        Assert.DoesNotContain("Hausverbote/H1.json", string.Join(",", _server.Dateien.Keys));
    }

    [Fact]
    public void Fahrer_Info_bleibt_am_Stopp_und_kommt_in_die_Tagestour()
    {
        var tour = new JsonObject { ["id"] = "n1", ["name"] = "N1", ["art"] = "Nacht", ["objekte"] = new JsonArray("9", "1", "2", "1"), ["verschluss"] = new JsonArray(3) };
        var e = Marken.AusTour(tour);
        e[3] = Marken.MitInfo(e[3], " Haus bewohnt,\nbitte leise! ");
        Assert.Equal(("1", true, false), Marken.Split(e[3]));
        Assert.Equal("Haus bewohnt, bitte leise!", Marken.Info(Marken.Toggle(e[3], '+')));   // 🔓 setzen verliert die Info nicht
        Marken.InfosSetzen(tour, e);
        Assert.Equal(e, Marken.AusTour(tour));

        var neu = Marken.InfosUebernehmen(e, ["2", "1", "1!", "5"]);   // „IDs eingeben“: zweiter Stopp von 1 behält seine Info
        Assert.Equal(["", "", "Haus bewohnt, bitte leise!", ""], neu.Select(Marken.Info));

        var touren = new List<JsonObject> { tour };
        var frei = Assert.Single(Tagestouren.FreigebenAuswahl(touren, ["n1"], ["2026-12-21"]));
        Assert.Equal("Haus bewohnt, bitte leise!", Marken.Infos(frei)[3]);
        Assert.Equal("Haus bewohnt, bitte leise!", Marken.Infos(Assert.Single(Tagestouren.Freigeben(touren, ["2026-12-22"], "Nacht")))[3]);

        Marken.AusTourEntfernen(tour, new HashSet<string> { "9" });
        Assert.Equal("Haus bewohnt, bitte leise!", Marken.Infos(tour)[2]);
        tour["objekte"] = new JsonArray("1", "1", "2");                // ältere Version hat umsortiert → lieber keine als eine falsche Info
        Assert.Empty(Marken.Infos(tour));
        Marken.InfosSetzen(tour, ["1", "2"]);
        Assert.False(tour.ContainsKey("infos"));
    }

    [Fact]
    public void ObjektUmbenennen_aendert_Objekt_und_Touren()
    {
        var objekte = new List<JsonObject> { new() { ["id"] = "137", ["name"] = "A" }, new() { ["id"] = "601" } };
        var touren = new List<JsonObject> { new() { ["id"] = "t1", ["objekte"] = new JsonArray("601", "137", "137") } };
        Marken.InfosSetzen(touren[0], ["601", Marken.MitInfo("137", "bewohnt"), "137"]);
        Assert.Equal(2, Stammdaten.ObjektUmbenennen(objekte, touren, "137", "138"));
        Assert.Equal("138", J.Text(objekte[0], "id"));
        Assert.Equal(["601", "138", "138"], J.Liste(touren[0], "objekte"));
        Assert.Equal("bewohnt", Marken.Infos(touren[0])[1]);
        Assert.Throws<PlanerFehler>(() => Stammdaten.ObjektUmbenennen(objekte, touren, "138", "601"));
        Assert.Throws<PlanerFehler>(() => Stammdaten.ObjektUmbenennen(objekte, touren, "138", " "));
    }

    [Fact]
    public void FreigebenAuswahl_gibt_nur_gewaehlte_Touren_fuer_mehrere_Tage_frei()
    {
        var touren = new List<JsonObject>
        {
            new() { ["id"] = "n1", ["name"] = "N1", ["art"] = "Nacht", ["objekte"] = new JsonArray("1", "2"), ["verschluss"] = new JsonArray(1) },
            new() { ["id"] = "s1", ["name"] = "S1", ["art"] = "Nacht", ["objekte"] = new JsonArray("3") },
        };
        var neu = Tagestouren.FreigebenAuswahl(touren, ["n1"], ["2026-12-09", "2026-12-10", "2026-12-11"]);
        Assert.Single(neu);
        Assert.Equal("N1", J.Text(neu[0], "name"));
        Assert.Equal(["2026-12-09", "2026-12-10", "2026-12-11"], J.Liste(neu[0], "tage"));
        Assert.Equal(["1", "2"], J.Liste(neu[0], "objekte"));
        Assert.Equal(3, touren.Count);   // S1 bleibt Vorlage, keine Tagestour
        // erneut für einen Teil der Tage: die alten verlieren diese Tage, nichts doppelt
        Tagestouren.FreigebenAuswahl(touren, ["n1"], ["2026-12-10"]);
        var alle = touren.Where(Tagestouren.IstTagestour).SelectMany(x => J.Liste(x, "tage")).ToList();
        Assert.Equal(alle.Distinct().Count(), alle.Count);
        Assert.Equal(3, alle.Count);
    }

    [Fact]
    public void Zu_und_Aufschliessen_in_zwei_Touren_zaehlt_als_ein_Besuch()
    {
        var objekte = new List<JsonObject>
        {
            new() { ["id"] = "1", ["name"] = "A", ["soll_nacht"] = 1, ["plan"] = new JsonArray(new JsonObject { ["art"] = "zu" }, new JsonObject { ["art"] = "auf" }) },
            new() { ["id"] = "2", ["name"] = "B", ["soll_nacht"] = 2 },
        };
        var touren = new List<JsonObject>
        {
            new() { ["id"] = "a", ["name"] = "N1", ["art"] = "Nacht", ["gruppe"] = "G", ["objekte"] = new JsonArray("1", "2"), ["verschluss"] = new JsonArray(0) },
            new() { ["id"] = "b", ["name"] = "V1", ["art"] = "Nacht", ["gruppe"] = "G", ["objekte"] = new JsonArray("1", "2"), ["aufschluss"] = new JsonArray(0) },
        };
        var z = Planung.Berechnen(objekte, touren, "", "Nacht", gruppe: "G");
        Assert.Equal(1, z[0].Geplant);   // zu (N1) + auf (V1) = ein Besuch
        Assert.Equal(2, z[1].Geplant);   // Kontrolle zählt in jeder Tour
    }

    [Fact]
    public void Planung_zaehlt_nur_Touren_derselben_Gruppe()
    {
        var objekte = new List<JsonObject> { new() { ["id"] = "1", ["name"] = "A", ["soll_nacht"] = 1 } };
        var touren = new List<JsonObject>
        {
            new() { ["id"] = "a", ["name"] = "N1", ["art"] = "Nacht", ["gruppe"] = "2 Fahrer", ["objekte"] = new JsonArray("1") },
            new() { ["id"] = "b", ["name"] = "N1", ["art"] = "Nacht", ["gruppe"] = "3 Fahrer", ["objekte"] = new JsonArray("1") },
            new() { ["id"] = "c", ["name"] = "S1", ["art"] = "Nacht", ["gruppe"] = "2 Fahrer", ["objekte"] = new JsonArray("1") },
        };
        var z = Planung.Berechnen(objekte, touren, "", "Nacht", gruppe: "2 Fahrer");
        Assert.Equal(2, z[0].Geplant);
        Assert.Equal("N1, S1", z[0].Touren);
        Assert.Equal(1, Planung.Berechnen(objekte, touren, "", "Nacht", gruppe: "3 Fahrer")[0].Geplant);
    }

    [Fact]
    public void Objekt_ohne_Kontrolle_zaehlt_Touren_aller_Gruppen()
    {
        var objekte = new List<JsonObject>
        {
            new() { ["id"] = "v", ["name"] = "V", ["plan"] = new JsonArray(new JsonObject { ["art"] = "zu", ["tage"] = new JsonArray("Mo") }) },
            new() { ["id"] = "k", ["name"] = "K", ["plan"] = new JsonArray(new JsonObject { ["art"] = "K", ["anzahl"] = 1 }) },
        };
        var touren = new List<JsonObject>
        {
            new() { ["id"] = "a", ["name"] = "V-Tour", ["art"] = "Nacht", ["gruppe"] = "", ["objekte"] = new JsonArray("v", "k") },
        };
        var z = Planung.Berechnen(objekte, touren, "", "Nacht", gruppe: "2 Fahrer");
        Assert.Equal(0, z.Single(r => J.Text(r.Objekt, "id") == "v").Geplant);   // Gruppen sind abgeschottet, auch bei reinem Verschluss
        Assert.Equal(0, z.Single(r => J.Text(r.Objekt, "id") == "k").Geplant);
    }

    [Fact]
    public void Zu_und_Aufschliessen_in_zwei_Touren_zaehlt_einmal()
    {
        var objekte = new List<JsonObject> { O("{\"id\":\"z\",\"name\":\"Z\",\"plan\":[{\"art\":\"zu\",\"tage\":[\"Mo\"]},{\"art\":\"auf\",\"tage\":[\"Mo\"]}]}") };
        var touren = new List<JsonObject>
        {
            O("{\"id\":\"a\",\"art\":\"Nacht\",\"wochentage\":[\"Mo\"],\"objekte\":[\"z\"],\"verschluss\":[0]}"),
            O("{\"id\":\"b\",\"art\":\"Nacht\",\"wochentage\":[\"Mo\"],\"objekte\":[\"z\"],\"aufschluss\":[0]}"),
        };
        var r = Planung.Tagesplanung(objekte, touren, 0)[0];
        Assert.Equal((1, 1), (r.Geplant, r.Soll));
        Assert.Empty(r.Fehlt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void LeereOderFehlendeStammdatenLoeschenNichts(string? inhalt)
    {
        var dav = Neu();
        Ablegen("config.json", "{}");
        if (inhalt is not null) Ablegen("objekte.json", inhalt);
        List<JsonObject> Ob() => [O("{\"id\":\"1\",\"name\":\"A\"}")];
        var r = Abgleich.DatenSync(dav, (Ob(), [], new JsonObject()), (Ob(), [], new JsonObject()));
        Assert.Single(r.Objekte);
        Assert.Contains("\"1\"", Lesen("objekte.json"));
    }

    [Fact]
    public void Erste_Besonderheit_legt_den_Ordner_an()
    {
        var dav = Neu();
        Ablegen("config.json", "{}");
        Besonderheiten.Speichern(dav, O("{\"id\":\"B1\"}"));
        Assert.Contains("B1", Lesen("Besonderheiten/B1.json"));
    }

    [Fact]
    public void Nachttour_vom_Vortag_deckt_Aufschliessen_am_Morgen()
    {
        var objekte = new List<JsonObject>
        {
            new() { ["id"] = "a", ["name"] = "A", ["plan"] = new JsonArray(new JsonObject { ["art"] = "auf", ["tage"] = new JsonArray("Mo") }) },
        };
        var touren = new List<JsonObject>
        {
            new() { ["id"] = "n", ["name"] = "N", ["art"] = "Nacht", ["wochentage"] = new JsonArray("So"), ["objekte"] = new JsonArray("a"), ["aufschluss"] = new JsonArray(0) },
        };
        Assert.Empty(Planung.Tagesplanung(objekte, touren, 0)[0].Fehlt);      // Montag: von Sonntagnacht aufgeschlossen
        touren[0]["wochentage"] = new JsonArray("Di");
        Assert.NotEmpty(Planung.Tagesplanung(objekte, touren, 0)[0].Fehlt);   // Dienstag-Start deckt Montag nicht
    }

    [Fact]
    public void Zusatzobjekt_hat_Frist_und_faellt_danach_aus_der_Tour()
    {
        var heute = new DateTime(2026, 12, 13);
        var objekte = new List<JsonObject>();
        var o = Zusatzobjekt.Erzeugen(objekte, "Z1", "Baustelle", "", "101", 2, "Nacht", new DateTime(2026, 12, 20), "", "", heute);
        objekte.Add(o);
        Assert.Matches("^Z[1-9][0-9]{2}$", Zusatzobjekt.NaechsteId(objekte));
        Assert.Equal(2, Tagesplan.ObjSoll(o, "Nacht"));
        Assert.Equal(0, Tagesplan.ObjSoll(o, "Tag (Sa/So)"));
        Assert.Equal("101", J.Text(o, "wachbuch"));
        Assert.Throws<PlanerFehler>(() => Zusatzobjekt.Erzeugen(objekte, "z1", "x", "", "", 1, "Nacht", heute, "", "", heute));   // ID doppelt
        Assert.Throws<PlanerFehler>(() => Zusatzobjekt.Erzeugen(objekte, "Z9", "x", "", "", 1, "Nacht", heute.AddDays(-1), "", "", heute));   // Frist vorbei
        var tour = new JsonObject { ["id"] = "t", ["objekte"] = new JsonArray("Z1", "5") };
        Assert.Equal(0, Stammdaten.AbgelaufeneAusTouren(objekte, [tour], new DateTime(2026, 12, 20)));   // letzter Tag zählt noch
        Assert.Equal(1, Stammdaten.AbgelaufeneAusTouren(objekte, [tour], new DateTime(2026, 12, 21)));
        Assert.Equal(["5"], J.Liste(tour, "objekte"));
    }
}
