using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Ereignisse;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;
using Waechterkontrolle.Leitstelle.Core.Wachbuch;

namespace Waechterkontrolle.Leitstelle.Tests;

public sealed class KundenWachbuchTests : IDisposable
{
    private const string Foto = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAA0JCgsKCA0LCgsODg0PEyAVExISEyccHhcgLikxMC4pLSwzOko+MzZGNywtQFdBRkxOUlNSMj5aYVpQYEpRUk//2wBDAQ4ODhMREyYVFSZPNS01T09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT0//wAARCAEsAZADASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwCrRRRXunlBRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUUAFFFFAH/9k=";
    private readonly string _o = Directory.CreateTempSubdirectory("kw").FullName;
    public void Dispose() => Directory.Delete(_o, true);

    private static readonly JsonNode F = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures.json")))!["mails"]!["auswertung"]!;
    private static List<Ereignis> Ereignisse() => F["events"]!.AsArray().Select(e => Ereignis.Aus((JsonObject)e!.DeepClone(), "", "1")).ToList();
    private static List<JsonObject> Objekte() => F["objekte"]!.AsArray().Select(o => (JsonObject)o!.DeepClone()).ToList();

    [Fact]
    public void WachbuchPdfMitFotosUndFirmenname()
    {
        Directory.CreateDirectory(Path.Combine(_o, "Fotos", "1"));
        foreach (var name in new[] { "a.jpg", "b.jpg", "c.jpg" }) File.WriteAllBytes(Path.Combine(_o, "Fotos", "1", name), Convert.FromBase64String(Foto));
        var erg = new List<WachbuchErgebnis>();
        var lokal = Path.Combine(_o, "Wachbuecher");
        var n = KundenWachbuch.Erzeugen(null, Objekte(), Ereignisse(), (JsonObject)F["status"]!, _o, 2026, 11, lokal, ergebnis: erg, firma: "Muster Wachdienst");
        Assert.Equal(1, n);   // 100 (mit 200 gemeinsam); 300 hat nur „nicht durchgeführt“ (nicht für Kunden)
        Assert.True(File.Exists(Path.Combine(lokal, "100", "2026-11.pdf")));
        var text = System.Text.Encoding.Latin1.GetString(erg[0].Pdf);
        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("/DCTDecode", text);   // Fotos eingebettet
        Assert.Contains("Foto 1", text);
        Assert.Contains("Muster Wachdienst", text);
    }

    [Fact]
    public void AutomatikLaedtHochAberUnveraendertesNichtNochEinmal()
    {
        var server = new FakeNextcloud();
        server.Ordner.Add("Waechterkontrolle");
        foreach (var e in F["events"]!.AsArray())
            server.Dateien[$"Waechterkontrolle/Ereignisse/1/{(string)e!["id"]!}.json"] = (System.Text.Encoding.UTF8.GetBytes(e.ToJsonString()), "x");
        foreach (var o in new[] { "Ereignisse", "Ereignisse/1" }) server.Ordner.Add("Waechterkontrolle/" + o);
        using var dav = new Dav("https://cloud.test", "u", "p", merker: "", handler: server);
        var status = (JsonObject)F["status"]!.DeepClone();
        int Lauf(bool nurGeaenderte) => KundenWachbuch.Auto(dav, Objekte(), status, Path.Combine(_o, "cache"), new DateOnly(2026, 11, 26), nurGeaenderte: nurGeaenderte);

        Assert.Equal(2, Lauf(true));   // 100 und das vom Fahrer eingegebene Objekt 999
        Assert.Contains("Waechterkontrolle/Wachbuecher/100/2026-11.pdf", server.Dateien.Keys);
        Assert.Equal(0, Lauf(true));    // nichts Neues
        Assert.Equal(2, Lauf(false));   // täglicher Lauf erneuert alles
        server.Offline = true;
        Assert.ThrowsAny<Exception>(() => Lauf(false));
    }

    [Fact]
    public void KennwoerterStehenNichtImKlartextInDenEinstellungen()
    {
        var d = LeitstelleDaten.Laden(_o);
        d.EinstellungSetzen("password", "geheim-123");
        d.EinstellungSetzen("smtp_password", "geheim-456");
        d.EinstellungenSpeichern();
        Assert.DoesNotContain("geheim-", File.ReadAllText(d.Datei("settings.json")));
        var neu = LeitstelleDaten.Laden(_o);
        Assert.Equal("geheim-123", neu.Einstellung("password"));
        Assert.Equal("geheim-456", Core.Mail.SmtpZugang.AusLeitstelle(neu.Einstellungen).Passwort);
    }

    [Fact]
    public void ErsteEinrichtungLegtDenProgrammOrdnerAn()
    {
        var server = new FakeNextcloud();
        using var dav = new Dav("https://cloud.test", "u", "p", "Neuer Ordner", handler: server);
        dav.Schreiben("objekte.json", "[]", nurWennNeu: true);
        Assert.Contains("Neuer Ordner/objekte.json", server.Dateien.Keys);
    }
}
