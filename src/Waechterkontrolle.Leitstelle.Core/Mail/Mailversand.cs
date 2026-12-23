using System.Text.Json.Nodes;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using Waechterkontrolle.Common.Sicherheit;

namespace Waechterkontrolle.Leitstelle.Core.Mail;

/// <summary>Zugang zum Mailserver. Sicherheit: „SSL“ (meist Port 465), „STARTTLS“ (587) oder „keine“.</summary>
public sealed record SmtpZugang(string Host, int Port, string Sicherheit, string Benutzer, string Passwort, string Absender)
{
    /// <summary>Einstellungen der Leitstelle (settings.json: smtp_host, smtp_port, smtp_security, smtp_user, smtp_password, smtp_from).</summary>
    public static SmtpZugang AusLeitstelle(JsonObject s) =>
        new(J.Text(s, "smtp_host"), PortAus(J.Text(s, "smtp_port"), 465),
            J.Text(s, "smtp_security") is { Length: > 0 } art ? art : "SSL", J.Text(s, "smtp_user"), Geheimnis.Lesen(J.Text(s, "smtp_password")),
            J.Text(s, "smtp_from") is { Length: > 0 } von ? von : J.Text(s, "smtp_user"));

    private static int PortAus(string s, int standard) => int.TryParse(s, out var p) && p > 0 ? p : standard;
}

/// <summary>Eine Datei im Mailanhang: Name, Inhalt, Medientyp (z. B. „application/pdf“).</summary>
public sealed record Anhang(string Name, byte[] Inhalt, string Typ)
{
    public static Anhang Foto(string name, byte[] inhalt) => new(name, inhalt, "image/jpeg");

    public static Anhang Pdf(string name, byte[] inhalt) => new(name, inhalt, "application/pdf");
}

/// <summary>SMTP-Versand. Eine Verbindung je Mail, Zeitlimit 30 Sekunden.</summary>
public static class Mailversand
{
    public static readonly TimeSpan Zeitlimit = TimeSpan.FromSeconds(30);

    public static MimeMessage Nachricht(SmtpZugang z, string an, string betreff, string text, IEnumerable<Anhang>? anhaenge = null)
    {
        if (z.Host.Length == 0) throw new InvalidOperationException("SMTP-Server ist nicht eingetragen (Einstellungen).");
        if (z.Absender.Length == 0) throw new InvalidOperationException("Mail-Einstellungen unvollständig: Absender fehlt (Einstellungen).");
        var msg = new MimeMessage();
        msg.From.Add(MailboxAddress.Parse(z.Absender));
        msg.To.AddRange(InternetAddressList.Parse(an));
        msg.Subject = betreff;
        var teile = new BodyBuilder { TextBody = text };
        foreach (var a in anhaenge ?? [])
            teile.Attachments.Add(a.Name, a.Inhalt, ContentType.Parse(a.Typ));
        msg.Body = teile.ToMessageBody();
        return msg;
    }

    public static SecureSocketOptions Sicherheit(string art) => art.Trim().ToUpperInvariant() switch
    {
        "SSL" => SecureSocketOptions.SslOnConnect,
        "STARTTLS" => SecureSocketOptions.StartTls,
        _ => SecureSocketOptions.None,
    };

    public static async Task SendenAsync(SmtpZugang z, MimeMessage msg, CancellationToken ct = default)
    {
        using var smtp = new SmtpClient { Timeout = (int)Zeitlimit.TotalMilliseconds };
        await smtp.ConnectAsync(z.Host, z.Port, Sicherheit(z.Sicherheit), ct).ConfigureAwait(false);
        if (z.Benutzer.Length > 0)
            await smtp.AuthenticateAsync(z.Benutzer, z.Passwort, ct).ConfigureAwait(false);
        await smtp.SendAsync(msg, ct).ConfigureAwait(false);
        await smtp.DisconnectAsync(true, ct).ConfigureAwait(false);
    }

    public static Task SendenAsync(SmtpZugang z, string an, string betreff, string text, IEnumerable<Anhang>? anhaenge = null,
        CancellationToken ct = default) => SendenAsync(z, Nachricht(z, an, betreff, text, anhaenge), ct);
}
