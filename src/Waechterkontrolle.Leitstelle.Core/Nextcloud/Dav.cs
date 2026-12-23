using System.Text;
using System.Text.RegularExpressions;
using Waechterkontrolle.Common.Nextcloud;

namespace Waechterkontrolle.Leitstelle.Core.Nextcloud;

/// <summary>
/// Zugriff auf den gemeinsamen Nextcloud-Ordner (Standard „Waechterkontrolle“). Sucht beim ersten Zugriff, wo der
/// Ordner liegt (an config.json erkannt) – direkt im Konto oder unter „Shared/“.
/// Unterordner legt die Leitstelle beim Schreiben selbst an; fehlt der Programm-Ordner, wird erst neu gesucht.
/// </summary>
public sealed partial class Dav : IDisposable
{
    private static readonly Dictionary<string, (string Ordner, DateTime Zeit)> Cache = new();
    private static readonly TimeSpan CacheDauer = TimeSpan.FromSeconds(120);

    private readonly WebDav _dav;
    private readonly string _basisUrl;
    private readonly string _gewuenscht;
    private readonly string _merker;
    private string _ordner;

    public Dav(string url, string benutzer, string passwort, string? folder = Programm.DatenName,
        string merker = "config.json", TimeSpan? zeitlimit = null, HttpMessageHandler? handler = null)
    {
        _basisUrl = Normalisieren(url);
        _dav = new WebDav(new NextcloudZugang(_basisUrl, benutzer, passwort), handler,
            zeitlimit: zeitlimit ?? TimeSpan.FromSeconds(30));
        _gewuenscht = NormalisiereOrdner(folder);
        _ordner = _gewuenscht;
        _merker = merker;
        Aufgeloest = merker.Length == 0;
    }

    /// <summary>Wurde der Ordner schon gesucht?</summary>
    public bool Aufgeloest { get; private set; }

    /// <summary>Tatsächlich benutzter Ordner (nach dem Suchen).</summary>
    public string Ordner => Aufgeloest ? _ordner : OrdnerSuchen();

    public static string NormalisiereOrdner(string? folder) =>
        string.IsNullOrWhiteSpace(folder) ? Programm.DatenName : folder.Trim().Trim('/');

    /// <summary>
    /// Nur die Server-Adresse behalten: auch eine eingefügte WebDAV-Adresse (…/remote.php/dav/files/…) wird akzeptiert.
    /// </summary>
    public static string Normalisieren(string? url)
    {
        var u = (url ?? "").Trim();
        if (u.Length > 0 && !u.Contains("://", StringComparison.Ordinal)) u = "https://" + u;
        var m = Adresse().Match(u);
        if (m.Success) u = m.Groups["basis"].Value;
        return u.TrimEnd('/');
    }

    [GeneratedRegex(@"^(?<basis>.*?)(?:/(?:remote\.php|index\.php|apps/|login))", RegexOptions.IgnoreCase)]
    private static partial Regex Adresse();

    /// <summary>Mögliche Orte des Ordners: eingestellt, direkt im Konto oder unter „Shared/“.</summary>
    public static List<string> OrdnerKandidaten(string? folder)
    {
        var f = (folder ?? "").Trim().Trim('/');
        var name = f.Contains('/') ? f[(f.LastIndexOf('/') + 1)..] : f;
        var kandidaten = new List<string>();
        void Add(string? k)
        {
            if (!string.IsNullOrEmpty(k) && !kandidaten.Contains(k)) kandidaten.Add(k);
        }

        Add(f);
        Add(name);
        Add($"Shared/{name}");
        return kandidaten;
    }

    /// <summary>Pfad in Teile zerlegen; „..“ geht eine Ebene hoch (z. B. „../Updates“).</summary>
    public static List<string> PfadTeile(string pfad)
    {
        var teile = new List<string>();
        foreach (var p in pfad.Split('/'))
        {
            if (p == "..")
            {
                if (teile.Count > 0) teile.RemoveAt(teile.Count - 1);
            }
            else if (p.Length > 0 && p != ".")
            {
                teile.Add(p);
            }
        }
        return teile;
    }

    private string OrdnerSuchen()
    {
        Aufgeloest = true;
        var schluessel = _gewuenscht;
        if (Cache.TryGetValue(schluessel, out var treffer) && DateTime.UtcNow - treffer.Zeit < CacheDauer)
        {
            _ordner = treffer.Ordner;
            return _ordner;
        }

        string? gefunden = null;
        try
        {
            foreach (var k in OrdnerKandidaten(_gewuenscht))
            {
                var gibt = _dav.GibtEsAsync($"{k}/{_merker}").GetAwaiter().GetResult();
                if (gibt == true)
                {
                    gefunden = k;
                    break;
                }
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            // offline/Anmeldung: eingestellten Ordner nehmen, der Fehler kommt beim eigentlichen Zugriff
            return _ordner;
        }

        _ordner = gefunden ?? _gewuenscht;
        Cache[schluessel] = (_ordner, DateTime.UtcNow);
        return _ordner;
    }

    // „..“ löst PfadTeile relativ zum Datenordner auf („../Updates“ = Ordner neben dem Datenordner)
    private string UrlTeil(string relativ) => string.Join("/", PfadTeile($"{Ordner}/{relativ}"));

    /// <summary>(Inhalt, ETag) – (null, null), wenn es die Datei nicht gibt.</summary>
    public (byte[]? Inhalt, string? ETag) Lesen(string relativ)
    {
        DavDatei d;
        try
        {
            d = _dav.LesenAsync(UrlTeil(relativ)).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new PlanerFehler($"Nextcloud nicht erreichbar ({e.Message})");
        }

        return d.Status switch
        {
            404 => (null, null),
            401 => throw new PlanerFehler("Anmeldung fehlgeschlagen (Benutzer/App-Passwort prüfen)"),
            200 when d.Inhalt is not null => (d.Inhalt, d.ETag),
            _ => throw new PlanerFehler($"Lesen von {relativ} fehlgeschlagen (HTTP {d.Status})"),
        };
    }

    public byte[]? Get(string relativ) => Lesen(relativ).Inhalt;

    /// <summary>Dateinamen in einem Unterordner (leer, wenn es ihn nicht gibt).</summary>
    public List<string> Dateien(string relativ)
    {
        try
        {
            return _dav.ListeAsync(UrlTeil(relativ)).GetAwaiter().GetResult()
                .Where(e => !e.IstOrdner).Select(e => e.Name).ToList();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new PlanerFehler($"Nextcloud nicht erreichbar ({e.Message})");
        }
    }

    /// <summary>Schreiben – nur mit passendem ETag (If-Match) bzw. nur, wenn die Datei noch fehlt.</summary>
    public void Schreiben(string relativ, string inhalt, string? nurWennETag = null, bool nurWennNeu = false) =>
        Schreiben(relativ, Encoding.UTF8.GetBytes(inhalt), "application/json; charset=utf-8", nurWennETag, nurWennNeu);

    /// <summary>Datei (Bytes) schreiben; fehlende Unterordner werden angelegt. 412 → <see cref="KonfliktFehler"/>.</summary>
    public void Schreiben(string relativ, byte[] inhalt, string typ = "application/octet-stream",
        string? nurWennETag = null, bool nurWennNeu = false)
    {
        int code = Netz(() => _dav.SchreibenAsync(UrlTeil(relativ), inhalt, typ, nurWennNeu, nurWennETag));
        if (code is 404 or 409)   // Ordner fehlt
        {
            OrdnerAnlegen(relativ.Contains('/') ? relativ[..relativ.LastIndexOf('/')] : "");
            code = Netz(() => _dav.SchreibenAsync(UrlTeil(relativ), inhalt, typ, nurWennNeu, nurWennETag));
        }
        if (code == 412) throw new KonfliktFehler(relativ);
        if (code == 401) throw new PlanerFehler("Anmeldung fehlgeschlagen (Benutzer/App-Passwort prüfen)");
        if (code is < 200 or >= 300) throw new PlanerFehler($"Schreiben von {relativ} fehlgeschlagen (HTTP {code})");
    }

    /// <summary>
    /// Unterordner anlegen. Fehlt der Programm-Ordner selbst, wird er erst neu gesucht (verschoben?) – so entsteht
    /// kein leerer Geisterordner am alten Ort.
    /// </summary>
    public void OrdnerAnlegen(string relativ)
    {
        if (Netz(() => _dav.GibtEsAsync(Ordner)) != true)
        {
            Cache.Remove(_gewuenscht);
            Aufgeloest = false;
        }
        Netz(async () => { await _dav.OrdnerAnlegenAsync(UrlTeil(relativ)).ConfigureAwait(false); return 0; });
    }

    /// <summary>Datei löschen (fehlt sie schon, ist das kein Fehler).</summary>
    public void Loeschen(string relativ)
    {
        var code = Netz(() => _dav.LoeschenAsync(UrlTeil(relativ)));
        if (code is not (200 or 202 or 204 or 404)) throw new PlanerFehler($"Löschen von {relativ} fehlgeschlagen (HTTP {code})");
    }

    /// <summary>Dateien und Unterordner eines Ordners (leer, wenn es ihn nicht gibt).</summary>
    public List<DavEintrag> Liste(string relativ) => Netz(() => _dav.ListeAsync(UrlTeil(relativ)));

    /// <summary>Öffentlichen Nur-Lese-Link für einen Ordner holen oder anlegen.</summary>
    public string FreigabeLink(string relativ)
    {
        OrdnerAnlegen(relativ);
        var pfad = "/" + UrlTeil(relativ);
        return Netz(() => _dav.FreigabeLinkAsync(_basisUrl, pfad));
    }

    private static T Netz<T>(Func<Task<T>> aufruf)
    {
        try
        {
            return aufruf().GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new PlanerFehler($"Nextcloud nicht erreichbar ({e.Message})");
        }
    }

    /// <summary>Anmeldung prüfen (PROPFIND auf den Dateien-Ordner).</summary>
    public void Testen()
    {
        bool? gibt;
        try
        {
            gibt = _dav.GibtEsAsync("").GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new PlanerFehler($"Nextcloud nicht erreichbar ({e.Message})");
        }
        if (gibt is null) throw new PlanerFehler("Anmeldung fehlgeschlagen (Benutzer/App-Passwort prüfen)");
    }

    public void Dispose() => _dav.Dispose();
}
