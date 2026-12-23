using System.Text;
using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;

namespace Waechterkontrolle.Leitstelle.Tests;

public sealed class SitzungTests : IDisposable
{
    private const string Wurzel = "Freigabe/Waechterkontrolle/";
    private readonly string _o = Directory.CreateTempSubdirectory("sitzung").FullName;
    private readonly FakeNextcloud _server = new();

    public SitzungTests()
    {
        _server.Ordner.Add("Freigabe");
        _server.Ordner.Add("Freigabe/Waechterkontrolle");
    }

    public void Dispose() => Directory.Delete(_o, true);

    private Dav NeuesDav() => new("https://cloud.test", "u", "p", "Freigabe/Waechterkontrolle", merker: "", handler: _server);
    private Sitzung Pc(string name) => Sitzung.Laden(Path.Combine(_o, name));
    private static JsonObject Obj(string id, string name) => new() { ["id"] = id, ["name"] = name };

    private SyncMeldung Abgleichen(Sitzung s, Action? zwischendurch = null)
    {
        var dav = NeuesDav();
        var auftrag = s.Vorbereiten(dav)!;
        zwischendurch?.Invoke();
        var roh = s.Ausfuehren(auftrag);
        return s.Uebernehmen(auftrag, roh, null);
    }

    [Fact]
    public void StartErgaenztKonfigurationEinmalig()
    {
        var s = Pc("a");
        var kat = s.Daten.Config["kategorien"]!.AsArray().Select(k => J.Text((JsonObject)k!, "name")).ToList();
        Assert.Contains("Scharfschaltung nicht möglich", kat);
        Assert.Contains("Fenster/Türen/Tore verschlossen", kat);
        Assert.NotEqual("", J.Text(s.Daten.Config, "qrKey"));
        var key = J.Text(s.Daten.Config, "qrKey");
        Assert.Equal(key, J.Text(Pc("a").Daten.Config, "qrKey"));   // bleibt beim nächsten Start
    }

    [Fact]
    public void ObjektAenderungenBleibenNachAbgleichErhalten()
    {
        var a = Pc("a");
        a.Daten.Objekte.Add(Obj("100", "Alpha"));
        a.Veroeffentlichen();
        Abgleichen(a);
        var o = a.Daten.Objekte.First(x => J.Text(x, "id") == "100");
        o["name"] = "Alpha neu"; o["soll_nacht"] = 5; o["revier"] = "Nord"; o["wachbuch"] = "100x";
        a.Veroeffentlichen();
        Abgleichen(a);
        Abgleichen(a);
        var n = a.Daten.Objekte.First(x => J.Text(x, "id") == "100");
        Assert.Equal("Alpha neu", J.Text(n, "name"));
        Assert.Equal(5, J.Zahl(n, "soll_nacht", 0));
        Assert.Equal("Nord", J.Text(n, "revier"));
        var b = Pc("b");
        Abgleichen(b);
        var nb = b.Daten.Objekte.First(x => J.Text(x, "id") == "100");
        Assert.Equal(5, J.Zahl(nb, "soll_nacht", 0));
        Assert.Equal("100x", J.Text(nb, "wachbuch"));
    }

    [Fact]
    public void ZweiPcsGleichenDatenAbUndEreignisseKommenAn()
    {
        var a = Pc("a");
        a.Daten.Objekte.Add(Obj("100", "Alpha"));
        a.Veroeffentlichen();
        var m = Abgleichen(a);
        Assert.False(m.Fehler);
        Assert.Contains(Wurzel + "objekte.json", _server.Dateien.Keys);
        Assert.Contains("eigene Änderungen hochgeladen", m.Info);

        _server.Ordner.Add(Wurzel.TrimEnd('/') + "/Ereignisse");
        _server.Ordner.Add(Wurzel + "Ereignisse/1");
        _server.Dateien[Wurzel + "Ereignisse/1/e1.json"] = (Encoding.UTF8.GetBytes("{\"id\":\"e1\",\"typ\":\"kontrolle\",\"zeit\":\"2026-12-08T22:10:00+01:00\",\"objekt\":\"100\",\"revier\":\"1\",\"wichtig\":true}"), "x1");

        var b = Pc("b");
        var mb = Abgleichen(b);
        Assert.Equal(["100"], b.Daten.Objekte.Select(o => J.Text(o, "id")));
        Assert.True(mb.StammdatenGeaendert);
        Assert.Equal(1, mb.NeueEreignisse);
        Assert.Single(b.Ereignisse);
        Assert.Empty(mb.NeueWichtige);   // erster Abgleich: kein Alarm

        var ma = Abgleichen(a);
        Assert.Equal(1, ma.NeueEreignisse);
        Assert.Contains("Zuletzt synchronisiert", ma.Zeile);
    }

    [Fact]
    public void AenderungWaehrendDesAbgleichsBleibtErhaltenUndWirdNachgeschoben()
    {
        var a = Pc("a");
        a.Daten.Objekte.Add(Obj("100", "Alpha"));
        a.Veroeffentlichen();
        Abgleichen(a);

        var m = Abgleichen(a, () => { a.Daten.Objekte.Add(Obj("200", "Beta")); a.DatenOffen = true; });
        Assert.Equal(["100", "200"], a.Daten.Objekte.Select(o => J.Text(o, "id")).Order());
        Assert.True(m.NochmalSyncen);
        Abgleichen(a);
        Assert.Contains("\"200\"", Encoding.UTF8.GetString(_server.Dateien[Wurzel + "objekte.json"].Inhalt));
    }

    [Fact]
    public void BeschaedigteStatusdateiStopptDieEreignisseNicht()
    {
        _server.Dateien[Wurzel + "leitstelle-status.json"] = (Encoding.UTF8.GetBytes("{kaputt"), "s1");
        var a = Pc("a");
        var m = Abgleichen(a);
        Assert.True(m.StatusWarnungZeigen);
        Assert.Equal("{kaputt", Encoding.UTF8.GetString(_server.Dateien[Wurzel + "leitstelle-status.json"].Inhalt));
        Assert.Null(a.Vorbereiten(NeuesDav()) is { } x ? null : "laeuft");   // danach wieder frei
    }

    [Fact]
    public void ZweiterAbgleichWaehrendDerErsteLaeuftWirdAbgelehnt()
    {
        var a = Pc("a");
        var auftrag = a.Vorbereiten(NeuesDav());
        Assert.NotNull(auftrag);
        Assert.Null(a.Vorbereiten(NeuesDav()));
        a.Uebernehmen(auftrag, null, new IOException("x"));
        Assert.NotNull(a.Vorbereiten(NeuesDav()));
    }
}
