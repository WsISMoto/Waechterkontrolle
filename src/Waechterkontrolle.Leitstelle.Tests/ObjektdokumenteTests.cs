using System.Text;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;

namespace Waechterkontrolle.Leitstelle.Tests;

public sealed class ObjektdokumenteTests
{
    private readonly FakeNextcloud _server = new();

    public ObjektdokumenteTests()
    {
        _server.Ordner.Add("Freigabe");
        _server.Ordner.Add("Freigabe/Waechterkontrolle");
    }

    private Dav Neu() => new("https://cloud.test", "u", "p", "Freigabe/Waechterkontrolle", merker: "", handler: _server);
    private static byte[] Pdf(string inhalt = "x") => Encoding.ASCII.GetBytes("%PDF-1.4\n" + inhalt);

    [Fact]
    public void HochladenListenLadenLoeschen_ueberschreibt_nie()
    {
        var dav = Neu();
        Assert.Empty(Objektdokumente.Liste(dav, "101"));

        Assert.Equal("Bedienung Alarmanlage.pdf", Objektdokumente.Hinzufuegen(dav, "101", "C:\\x\\Bedienung Alarmanlage.pdf", Pdf("a")));
        Assert.Equal("Bedienung Alarmanlage (2).pdf", Objektdokumente.Hinzufuegen(dav, "101", "Bedienung Alarmanlage.pdf", Pdf("b")));
        Assert.Empty(Objektdokumente.Liste(dav, "512"));   // andere Objekte bleiben unberührt

        Assert.Equal(["Bedienung Alarmanlage (2).pdf", "Bedienung Alarmanlage.pdf"], Objektdokumente.Liste(dav, "101"));
        Assert.Equal(Pdf("a"), Objektdokumente.Laden(dav, "101", "Bedienung Alarmanlage.pdf"));

        Objektdokumente.Loeschen(dav, "101", "Bedienung Alarmanlage.pdf");
        Assert.Equal(["Bedienung Alarmanlage (2).pdf"], Objektdokumente.Liste(dav, "101"));
    }

    [Fact]
    public void Pruefen_lehnt_Nicht_PDF_leere_und_zu_grosse_Dateien_ab()
    {
        Assert.Null(Objektdokumente.Pruefen("a.PDF", Pdf()));
        Assert.NotNull(Objektdokumente.Pruefen("a.docx", Pdf()));
        Assert.NotNull(Objektdokumente.Pruefen("a.pdf", []));
        Assert.NotNull(Objektdokumente.Pruefen("a.pdf", Encoding.ASCII.GetBytes("kein pdf")));
        Assert.NotNull(Objektdokumente.Pruefen("a.pdf", new byte[Objektdokumente.MaxBytes + 1]));
        Assert.Throws<ArgumentException>(() => Objektdokumente.Hinzufuegen(Neu(), "1", "a.pdf", Encoding.ASCII.GetBytes("kein pdf")));
    }
}
