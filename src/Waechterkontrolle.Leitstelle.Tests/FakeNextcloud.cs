using System.Net;
using System.Text;

namespace Waechterkontrolle.Leitstelle.Tests;

/// <summary>Kleine Nextcloud im Speicher (WebDAV: GET, PUT mit If-Match/If-None-Match, PROPFIND, MKCOL, DELETE).</summary>
public sealed class FakeNextcloud : HttpMessageHandler
{
    private int _zaehler;
    public Dictionary<string, (byte[] Inhalt, string ETag)> Dateien { get; } = new();
    public HashSet<string> Ordner { get; } = [];
    public bool Offline { get; set; }
    /// <summary>Läuft einmal vor dem nächsten PUT (z. B. ein anderer PC schreibt genau dazwischen).</summary>
    public Action? VorDemSchreiben { get; set; }
    public List<string> Anfragen { get; } = [];

    private static string Pfad(HttpRequestMessage r)
    {
        var p = Uri.UnescapeDataString(r.RequestUri!.AbsolutePath);
        var i = p.IndexOf("/files/", StringComparison.Ordinal);
        p = p[(i + 7)..];
        return p[(p.IndexOf('/') + 1)..].Trim('/');
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
    {
        if (Offline) throw new HttpRequestException("kein Netz");
        if (r.Method.Method == "PUT" && VorDemSchreiben is { } vorher) { VorDemSchreiben = null; vorher(); }
        var pfad = Pfad(r);
        Anfragen.Add($"{r.Method} {pfad}");
        HttpResponseMessage Antwort(HttpStatusCode s, string? etag = null, string? text = null)
        {
            var a = new HttpResponseMessage(s);
            if (etag is not null) a.Headers.TryAddWithoutValidation("ETag", $"\"{etag}\"");
            if (text is not null) a.Content = new StringContent(text, Encoding.UTF8, "application/xml");
            return a;
        }
        string Neu() => (++_zaehler).ToString("x8");
        bool OrdnerDa(string p) => p.Length == 0 || Ordner.Contains(p) || Dateien.Keys.Any(k => k.StartsWith(p + "/", StringComparison.Ordinal));
        string Eltern(string p) => p.Contains('/') ? p[..p.LastIndexOf('/')] : "";

        switch (r.Method.Method)
        {
            case "MKCOL":
                if (Ordner.Contains(pfad)) return Task.FromResult(Antwort(HttpStatusCode.MethodNotAllowed));
                Ordner.Add(pfad);
                return Task.FromResult(Antwort(HttpStatusCode.Created));
            case "GET":
                return Task.FromResult(Dateien.TryGetValue(pfad, out var d)
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(d.Inhalt) }.Mit(h => h.Headers.TryAddWithoutValidation("ETag", $"\"{d.ETag}\""))
                    : Antwort(HttpStatusCode.NotFound));
            case "PUT":
            {
                var inhalt = r.Content!.ReadAsByteArrayAsync(ct).GetAwaiter().GetResult();
                var da = Dateien.TryGetValue(pfad, out var alt);
                if (!OrdnerDa(Eltern(pfad))) return Task.FromResult(Antwort(HttpStatusCode.Conflict));
                if (r.Headers.TryGetValues("If-None-Match", out var inm) && inm.Contains("*") && da)
                    return Task.FromResult(Antwort(HttpStatusCode.PreconditionFailed));
                if (r.Headers.TryGetValues("If-Match", out var im) && (!da || im.First().Trim('"') != alt.ETag))
                    return Task.FromResult(Antwort(HttpStatusCode.PreconditionFailed));
                var e = Neu();
                Dateien[pfad] = (inhalt, e);
                return Task.FromResult(Antwort(da ? HttpStatusCode.NoContent : HttpStatusCode.Created, e));
            }
            case "DELETE":
                return Task.FromResult(Antwort(Dateien.Remove(pfad) ? HttpStatusCode.NoContent : HttpStatusCode.NotFound));
            case "PROPFIND":
            {
                var tief = r.Headers.TryGetValues("Depth", out var dv) && dv.First() == "1";
                var zeilen = new StringBuilder("<?xml version=\"1.0\"?><d:multistatus xmlns:d=\"DAV:\">");
                string Eintrag(string href, string? etag, bool ordner) =>
                    $"<d:response><d:href>/remote.php/dav/files/u/{Uri.EscapeDataString(href).Replace("%2F", "/")}</d:href><d:propstat><d:prop>"
                    + $"<d:resourcetype>{(ordner ? "<d:collection/>" : "")}</d:resourcetype>" + (etag is null ? "" : $"<d:getetag>\"{etag}\"</d:getetag>")
                    + "</d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>";
                if (Dateien.TryGetValue(pfad, out var f))
                    zeilen.Append(Eintrag(pfad, f.ETag, false));
                else if (OrdnerDa(pfad))
                {
                    zeilen.Append(Eintrag(pfad + "/", null, true));
                    if (tief)
                    {
                        var kinder = Dateien.Where(k => Eltern(k.Key) == pfad).Select(k => Eintrag(k.Key, k.Value.ETag, false))
                            .Concat(Ordner.Where(o => Eltern(o) == pfad).Select(o => Eintrag(o + "/", null, true)));
                        foreach (var k in kinder) zeilen.Append(k);
                    }
                }
                else return Task.FromResult(Antwort(HttpStatusCode.NotFound));
                return Task.FromResult(Antwort((HttpStatusCode)207, text: zeilen.Append("</d:multistatus>").ToString()));
            }
        }
        return Task.FromResult(Antwort(HttpStatusCode.MethodNotAllowed));
    }
}

internal static class HttpHilfe
{
    public static HttpResponseMessage Mit(this HttpResponseMessage m, Action<HttpResponseMessage> a) { a(m); return m; }
}
