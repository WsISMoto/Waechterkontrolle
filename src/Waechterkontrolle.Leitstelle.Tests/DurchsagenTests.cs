using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;

namespace Waechterkontrolle.Leitstelle.Tests;

public sealed class DurchsagenTests
{
    private readonly FakeNextcloud _server = new();

    public DurchsagenTests()
    {
        _server.Ordner.Add("Freigabe");
        _server.Ordner.Add("Freigabe/Waechterkontrolle");
    }

    private Dav Neu() => new("https://cloud.test", "u", "p", "Freigabe/Waechterkontrolle", merker: "", handler: _server);

    [Fact]
    public void Senden_schreibt_Datei_und_raeumt_alte_weg()
    {
        var dav = Neu();
        var alt = Durchsagen.Senden(dav, "alt", "", "test", new DateTime(2026, 12, 8, 10, 0, 0));
        var neu = Durchsagen.Senden(dav, "  In Musterstadt brennt es  ", "AB", "test", new DateTime(2026, 12, 12, 9, 30, 0), tour: "N1 Tour 1");

        var namen = dav.Dateien(Durchsagen.Ordner);
        Assert.DoesNotContain($"{J.Text(alt, "id")}.json", namen);   // älter als 2 Tage → gelöscht
        Assert.Contains($"{J.Text(neu, "id")}.json", namen);
        var gelesen = JsonNode.Parse(System.Text.Encoding.UTF8.GetString(dav.Get($"{Durchsagen.Ordner}/{J.Text(neu, "id")}.json")!))!.AsObject();
        Assert.Equal("In Musterstadt brennt es", J.Text(gelesen, "text"));
        Assert.Equal("AB", J.Text(gelesen, "fahrer"));
        Assert.Equal("N1 Tour 1", J.Text(gelesen, "tour"));
    }

    [Fact]
    public void Geplante_liegt_getrennt_und_bleibt_bis_zwei_Tage_nach_der_Anzeige()
    {
        var dav = Neu();
        var heute = new DateTime(2026, 12, 12, 9, 30, 0);
        var am = new DateTime(2026, 12, 24, 22, 0, 0);
        var spaet = Durchsagen.Senden(dav, "Schlüssel holen", "", "test", heute, am);
        var frueh = Durchsagen.Senden(dav, "Tor zu", "", "test", heute, am.AddDays(-4));

        Assert.StartsWith("DS20261224220000", J.Text(spaet, "id"));
        Assert.StartsWith("2026-12-24T22:00:00", J.Text(spaet, "zeit"));
        Assert.Empty(dav.Dateien(Durchsagen.Ordner));   // alte App-Versionen dürfen sie nicht sofort sehen
        Assert.Equal(["Tor zu", "Schlüssel holen"], Durchsagen.Geplante(dav, heute).Select(x => J.Text(x.Durchsage, "text")));

        Durchsagen.Senden(dav, "sofort", "", "test", am.AddHours(1));
        var namen = dav.Dateien(Durchsagen.OrdnerGeplant);
        Assert.Equal([$"{J.Text(spaet, "id")}.json"], namen);   // die vom 20.12. ist aufgeräumt
        Assert.DoesNotContain($"{J.Text(frueh, "id")}.json", namen);
        Assert.Empty(Durchsagen.Geplante(dav, am));   // Zeitpunkt erreicht → nicht mehr „geplant“
    }

    [Fact]
    public void Geplante_laesst_sich_loeschen()
    {
        var dav = Neu();
        var jetzt = new DateTime(2026, 12, 12, 9, 30, 0);
        var d = Durchsagen.Senden(dav, "x", "", "test", jetzt, jetzt.AddMinutes(5));
        Durchsagen.GeplanteLoeschen(dav, J.Text(d, "id"));
        Assert.Empty(Durchsagen.Geplante(dav, jetzt));
    }

    [Fact]
    public void Zeitpunkt_in_der_Vergangenheit_wird_abgelehnt()
    {
        var jetzt = new DateTime(2026, 12, 12, 9, 30, 0);
        Assert.Throws<PlanerFehler>(() => Durchsagen.Senden(Neu(), "x", "", "test", jetzt, jetzt));
    }

    [Fact]
    public void Leerer_Text_wird_abgelehnt() =>
        Assert.Throws<PlanerFehler>(() => Durchsagen.Senden(Neu(), "   ", "", "test"));
}
