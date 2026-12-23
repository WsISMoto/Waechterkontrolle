using System.Text.Json.Nodes;
using MailKit.Security;
using Waechterkontrolle.Leitstelle.Core.Mail;

namespace Waechterkontrolle.Leitstelle.Tests;

public class MailversandTests
{
    [Fact]
    public void NachrichtMitAnhaengen()
    {
        var z = new SmtpZugang("smtp.test", 465, "SSL", "u", "p", "Leitstelle <leitstelle@test.de>");
        var m = Mailversand.Nachricht(z, "kunde@test.de, zweiter@test.de", "Betreff äö", "Text",
            [Anhang.Pdf("Wachbuch_511.pdf", [1, 2]), Anhang.Foto("Foto_01.jpg", [4])]);
        Assert.Equal(2, m.To.Count);
        Assert.Equal("Betreff äö", m.Subject);
        Assert.Equal(["application/pdf", "image/jpeg"], m.Attachments.Select(a => a.ContentType.MimeType).ToArray());
        Assert.Equal("Text", m.TextBody);
    }

    [Fact]
    public void UnvollstaendigeEinstellungenSindFehler()
    {
        Assert.Throws<InvalidOperationException>(() => Mailversand.Nachricht(new("", 465, "SSL", "", "", "a@b.de"), "x@y.de", "b", "t"));
        Assert.Throws<InvalidOperationException>(() => Mailversand.Nachricht(new("h", 465, "SSL", "", "", ""), "x@y.de", "b", "t"));
    }

    [Fact]
    public void EinstellungenAusSettingsJson()
    {
        var l = SmtpZugang.AusLeitstelle(new JsonObject { ["smtp_host"] = "h", ["smtp_port"] = "", ["smtp_user"] = "u" });
        Assert.Equal(("h", 465, "SSL", "u"), (l.Host, l.Port, l.Sicherheit, l.Absender));   // Absender fällt auf den Benutzer zurück
        Assert.Equal(SecureSocketOptions.StartTls, Mailversand.Sicherheit("STARTTLS"));
    }
}
