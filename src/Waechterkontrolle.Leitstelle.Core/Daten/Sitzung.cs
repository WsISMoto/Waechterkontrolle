using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core.Ereignisse;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;
using Waechterkontrolle.Leitstelle.Core.Qr;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>Objekte, Touren und Konfiguration zusammen (die drei Dateien, die mit der Nextcloud abgeglichen werden).</summary>
public sealed record Stammstand(List<JsonObject> Objekte, List<JsonObject> Touren, JsonObject Config)
{
    public Stammstand Kopie() => new([.. Objekte.Select(o => (JsonObject)o.DeepClone())], [.. Touren.Select(o => (JsonObject)o.DeepClone())], (JsonObject)Config.DeepClone());

    public bool GleichWie(Stammstand a) =>
        J.GleichFolge(Objekte, a.Objekte) && J.GleichFolge(Touren, a.Touren) && J.Gleich(Config, a.Config);

    public JsonObject AlsJson() => new()
    {
        ["objekte"] = J.AlsArray(Objekte.Select(o => (JsonObject)o.DeepClone())),
        ["touren"] = J.AlsArray(Touren.Select(o => (JsonObject)o.DeepClone())),
        ["config"] = Config.DeepClone(),
    };

    public static Stammstand? Aus(JsonObject? j) => j is null ? null
        : new Stammstand(J.ObjektListe(j["objekte"]), J.ObjektListe(j["touren"]), j["config"] as JsonObject ?? new JsonObject());

    public (List<JsonObject>, List<JsonObject>, JsonObject) AlsTupel() => (Objekte, Touren, Config);
}

/// <summary>Was der Hintergrund-Abgleich gebracht hat (noch nicht übernommen).</summary>
public sealed class SyncRohErgebnis
{
    public List<Ereignis> Neue { get; init; } = [];
    public JsonObject? RemoteStatus { get; init; }
    public string StatusWarnung { get; init; } = "";
    public Stammstand? Daten { get; init; }
    public List<string> Konflikte { get; init; } = [];
    public List<string> Hochgeladen { get; init; } = [];
    public string DatenFehler { get; init; } = "";
    public List<JsonObject>? Hausverbote { get; init; }
    public List<JsonObject>? Besonderheiten { get; init; }
}

/// <summary>Übernommenes Ergebnis: was die Oberfläche anzeigen soll.</summary>
public sealed class SyncMeldung
{
    public List<string> Info { get; } = [];
    public int NeueEreignisse { get; set; }
    public List<Ereignis> NeueWichtige { get; } = [];
    public List<JsonObject> NeueBesonderheiten { get; } = [];
    public bool StammdatenGeaendert { get; set; }
    public bool ConfigGeaendert { get; set; }
    public bool StatusGeaendert { get; set; }
    public bool HausverboteNeu { get; set; }
    public bool BesonderheitenNeu { get; set; }
    public bool NochmalSyncen { get; set; }
    public bool ArchivFragen { get; set; }
    public bool StatusWarnungZeigen { get; set; }
    public string Warnung { get; set; } = "";
    public string Zeile { get; set; } = "";
    public int NeueFahrerIds { get; set; }
    public bool Fehler { get; set; }
}

/// <summary>
/// Der Datenstand der Leitstelle und sein Abgleich mit der Nextcloud, ohne Oberfläche.
/// Ablauf: <see cref="Vorbereiten"/> (Oberflächen-Thread) → <see cref="Ausfuehren"/> (Hintergrund) → <see cref="Uebernehmen"/> (Oberflächen-Thread).
/// </summary>
public sealed class Sitzung
{
    private DateTime _hvZeit = DateTime.MinValue, _bsZeit = DateTime.MinValue;
    private bool _archivGefragt, _statusGewarnt;
    private readonly HashSet<string> _bsGemeldet = [];

    public Sitzung(LeitstelleDaten daten)
    {
        Daten = daten;
        Hausverbote = Core.Hausverbote.CacheLaden(HvOrdner);
        Besonderheiten = Core.Besonderheiten.CacheLaden(daten.Ordner);
        foreach (var b in Besonderheiten.Where(Core.Besonderheiten.Offen)) _bsGemeldet.Add(J.Text(b, "id"));   // beim Start nur Hinweis in der Statuszeile
    }

    public LeitstelleDaten Daten { get; }
    public List<Ereignis> Ereignisse { get; private set; } = [];
    public List<JsonObject> Hausverbote { get; private set; }
    public List<JsonObject> Besonderheiten { get; private set; }
    public bool DatenOffen { get; set; } = true;   // beim Start immer einmal abgleichen
    public bool Laeuft { get; private set; }
    public bool ErsterAbgleichFertig { get; private set; }

    public string HvOrdner => Daten.Datei("hausverbote");
    public bool HvNoetig => Daten.Objekte.Any(o => J.Haken(o, "hausverbote")) || Hausverbote.Count > 0;

    /// <summary>Daten laden und die einmaligen Ergänzungen der Konfiguration vornehmen (wie Main.__init__).</summary>
    public static Sitzung Laden(string ordner)
    {
        var d = LeitstelleDaten.Laden(ordner);
        var cfg = d.Config;
        if (cfg["kategorien"] is not JsonArray) cfg["kategorien"] = new JsonArray(Konfiguration.Standardkategorien().Select(k => (JsonNode)k).ToArray());
        Konfiguration.PlatzverweisErgaenzen(cfg);
        Konfiguration.ScharfErgaenzen(cfg);
        Konfiguration.TuerTorUmbenennen(cfg);
        if (cfg["benachrichtigen"] is not JsonArray) cfg["benachrichtigen"] = new JsonArray();
        if (cfg["reviere"] is not JsonArray) cfg["reviere"] = new JsonArray(PlanerKonstanten.DefaultReviere.Select(r => (JsonNode)JsonValue.Create(r)!).ToArray());
        if (J.Text(cfg, "qrKey").Length == 0)
        {
            cfg["qrKey"] = QrInhalt.NeuerSchluessel();   // Schlüssel für die QR-Codes (geht über config.json an die Apps)
            d.ConfigSpeichern();
        }
        return new Sitzung(d);
    }

    public Stammstand Stamm => new(Daten.Objekte, Daten.Touren, Daten.Config);

    public void LokalSpeichern()
    {
        Daten.ObjekteSpeichern();
        Daten.TourenSpeichern();
        Daten.ConfigSpeichern();
    }

    /// <summary>Nextcloud-Zugang aus den Einstellungen; null, wenn unvollständig.</summary>
    public Dav? NeuesDav()
    {
        var s = Daten;
        if (s.Einstellung("url").Length == 0 || s.Einstellung("user").Length == 0 || s.Einstellung("password").Length == 0) return null;
        return new Dav(s.Einstellung("url"), s.Einstellung("user"), s.Einstellung("password"), s.Einstellung("folder") is { Length: > 0 } f ? f : Programm.DatenName);
    }

    /// <summary>Solange z. B. archiviert wird, läuft kein Abgleich. false = es läuft schon etwas.</summary>
    public bool Sperren() { if (Laeuft) return false; Laeuft = true; return true; }

    public void Freigeben() => Laeuft = false;

    public void EreignisseNeuLaden() => Ereignisse = EreignisSpeicher.Laden(Daten.Cache);

    /// <summary>Wie viele Monate in der Cloud bleiben (Einstellung „archiv_monate“).</summary>
    public int ArchivMonate => Math.Max(1, J.Zahl(Daten.Einstellungen, "archiv_monate", 3));

    // ------------------------------------------------------------------ Abgleich

    public sealed record Auftrag(Dav Dav, Stammstand Schnappschuss, Stammstand? Basis, JsonObject StatusKopie, bool HvJetzt, bool BsJetzt, bool Erster);

    /// <summary>Stand zu Beginn festhalten (Änderungen während des Abgleichs bleiben erhalten). null = läuft schon.</summary>
    public Auftrag? Vorbereiten(Dav dav, DateTime? jetzt = null)
    {
        if (Laeuft) return null;
        Laeuft = true;
        var t = jetzt ?? DateTime.Now;
        var hv = HvNoetig && (t - _hvZeit).TotalSeconds > 120;   // alle 2 Minuten reicht
        if (hv) _hvZeit = t;
        var bs = (t - _bsZeit).TotalSeconds > 120;
        if (bs) _bsZeit = t;
        DatenOffen = false;
        return new Auftrag(dav, Stamm.Kopie(), Stammstand.Aus(Daten.Basis), (JsonObject)Daten.Status.DeepClone(), hv, bs, Ereignisse.Count == 0);
    }

    /// <summary>Der Teil im Hintergrund. Ein Fehler bei den Stammdaten stoppt die Ereignisse nicht.</summary>
    public SyncRohErgebnis Ausfuehren(Auftrag a)
    {
        List<JsonObject>? bs = null, hv = null;
        if (a.BsJetzt)
        {
            try { bs = Core.Besonderheiten.Sync(a.Dav, Daten.Ordner); }
            catch (Exception e) when (e is PlanerFehler or IOException or HttpRequestException) { _bsZeit = DateTime.MinValue; }
        }
        if (a.HvJetzt)
        {
            try { hv = Core.Hausverbote.Sync(a.Dav, HvOrdner); }
            catch (Exception e) when (e is PlanerFehler or IOException or HttpRequestException) { _hvZeit = DateTime.MinValue; }
        }
        Stammstand? stamm = null; List<string> konflikte = [], hoch = []; var fehler = "";
        try
        {
            var r = Abgleich.DatenSync(a.Dav, a.Schnappschuss.AlsTupel(), a.Basis?.AlsTupel());
            stamm = new Stammstand(r.Objekte, r.Touren, r.Config);
            konflikte = r.Konflikte;
            hoch = r.Hochgeladen;
        }
        catch (Exception e) when (e is PlanerFehler or IOException or HttpRequestException) { fehler = e.Message; }
        var neu = EreignisSpeicher.Abholen(a.Dav, Daten.Cache);
        JsonObject? remote = null; var warn = "";
        try { remote = Abgleich.StatusSync(a.Dav, a.StatusKopie); }
        catch (PlanerFehler e) { warn = e.Message; }   // beschädigte Statusdatei: Ereignisse trotzdem übernehmen
        return new SyncRohErgebnis { Neue = neu, RemoteStatus = remote, StatusWarnung = warn, Daten = stamm, Konflikte = konflikte, Hochgeladen = hoch, DatenFehler = fehler, Hausverbote = hv, Besonderheiten = bs };
    }

    /// <summary>Ergebnis übernehmen (Oberflächen-Thread). <paramref name="fehler"/>: Ausnahme aus dem Hintergrund.</summary>
    public SyncMeldung Uebernehmen(Auftrag a, SyncRohErgebnis? r, Exception? fehler, DateOnly? heute = null)
    {
        Laeuft = false;
        var m = new SyncMeldung();
        if (fehler is not null || r is null) { m.Zeile = $"Sync-Fehler: {fehler?.Message}"; m.Fehler = true; return m; }
        if (r.Hausverbote is not null) { Hausverbote = r.Hausverbote; m.HausverboteNeu = true; }
        if (r.Besonderheiten is not null)
        {
            Besonderheiten = r.Besonderheiten;
            var neue = r.Besonderheiten.Where(b => Core.Besonderheiten.Offen(b) && !_bsGemeldet.Contains(J.Text(b, "id"))).ToList();
            foreach (var b in neue) _bsGemeldet.Add(J.Text(b, "id"));
            m.NeueBesonderheiten.AddRange(neue);
            m.BesonderheitenNeu = true;
        }
        var offen = Besonderheiten.Count(Core.Besonderheiten.Offen);
        string Hinweis() => $"⚠ {offen} Besonderheit(en) der Streife prüfen (Objekte → Besonderheiten)";
        if (offen > 0) m.Info.Add(Hinweis());
        if (r.DatenFehler.Length > 0) m.Info.Add($"Stammdaten nicht abgeglichen: {r.DatenFehler}");   // nächster Versuch beim regulären Abgleich
        else if (r.Daten is not null)
        {
            m.Info.Clear();   // nur noch die Meldungen des Stammdaten-Abgleichs
            DatenUebernehmenInfo(a, r, m);
            if (DatenOffen) m.NochmalSyncen = true;
        }
        if (r.RemoteStatus is null && !_statusGewarnt) { m.StatusWarnungZeigen = true; m.Warnung = r.StatusWarnung; _statusGewarnt = true; }
        var merged = Abgleich.StatusMerge(Daten.Status, r.RemoteStatus ?? new JsonObject());   // lokale Änderungen seit Beginn bleiben erhalten
        if (!J.Gleich(merged, Daten.Status))
        {
            Daten.Status.Clear();
            foreach (var p in merged.ToList()) { merged.Remove(p.Key); Daten.Status[p.Key] = p.Value; }
            Daten.StatusSpeichern();
            m.StatusGeaendert = true;
        }
        if (r.Neue.Count > 0) EreignisseNeuLaden();
        m.NeueEreignisse = r.Neue.Count;
        if (!_archivGefragt && NeuesDav() is not null)
        {
            _archivGefragt = true;
            if (Archiv.MonateZumArchivieren(Ereignisse, heute ?? DateOnly.FromDateTime(DateTime.Today), ArchivMonate).Count > 0) m.ArchivFragen = true;
        }
        ErsterAbgleichFertig = true;
        if (a.Dav.Aufgeloest && a.Dav.Ordner != (Daten.Einstellung("folder") is { Length: > 0 } f ? f : Programm.DatenName).Trim('/'))
        {
            m.Info.Add($"Nextcloud-Ordner gefunden: {a.Dav.Ordner}");   // Ordner wurde verschoben und automatisch gefunden: neuen Ort merken
            Daten.EinstellungSetzen("folder", a.Dav.Ordner);
            Daten.EinstellungenSpeichern();
        }
        m.NeueFahrerIds = Auswertung.UnbekannteObjekte(Daten.Objekte, Ereignisse).Count;
        m.Zeile = $"Zuletzt synchronisiert {DateTime.Now:HH:mm:ss} – {r.Neue.Count} neue Ereignisse"
                  + (m.NeueFahrerIds > 0 ? $" – {m.NeueFahrerIds} neue Fahrer-ID(s) (Reiter Objekte)" : "")
                  + string.Concat(m.Info.Select(t => " – " + t));
        if (!a.Erster && J.Haken(Daten.Config, "wichtigSofort")) m.NeueWichtige.AddRange(r.Neue.Where(e => J.Haken(e.Daten, "wichtig")));
        return m;
    }

    private void DatenUebernehmenInfo(Auftrag a, SyncRohErgebnis r, SyncMeldung m)
    {
        var merged = r.Daten!;
        var jetzt = Stamm;
        Stammstand neu;
        if (!jetzt.GleichWie(a.Schnappschuss))   // währenddessen hier etwas geändert: dazumischen und gleich nachschieben
        {
            var x = Abgleich.MergeDaten(a.Schnappschuss.AlsTupel(), jetzt.Kopie().AlsTupel(), merged.Kopie().AlsTupel());
            neu = new Stammstand(x.Objekte, x.Touren, x.Config);
            DatenOffen = true;
        }
        else neu = merged.Kopie();
        m.StammdatenGeaendert = StammdatenUebernehmen(neu, merged, out var cfgNeu);
        m.ConfigGeaendert = cfgNeu;
        if (m.StammdatenGeaendert) m.Info.Add("Objekte/Touren/Einstellungen von einem anderen PC übernommen");
        if (r.Hochgeladen.Count > 0) m.Info.Add("eigene Änderungen hochgeladen");
        if (r.Konflikte.Count > 0) m.Info.Add($"{r.Konflikte.Count} Feld(er) gleichzeitig an zwei PCs geändert – Stand dieses PCs behalten");
    }

    /// <summary>Ergebnis eines Stammdaten-Abgleichs übernehmen; <paramref name="basis"/> wird die neue Basis. → hat sich etwas geändert?</summary>
    public bool StammdatenUebernehmen(Stammstand neu, Stammstand basis, out bool configGeaendert)
    {
        Daten.Basis = basis.AlsJson();
        Daten.BasisSpeichern();
        configGeaendert = false;
        if (neu.GleichWie(Stamm)) return false;
        configGeaendert = !J.Gleich(neu.Config, Daten.Config);
        Daten.Objekte = neu.Objekte;
        Daten.Touren = neu.Touren;
        Daten.Config = neu.Config;
        LokalSpeichern();
        return true;
    }

    /// <summary>Änderungen an Objekten/Touren/Konfiguration speichern und zum Abgleich vormerken (Main.publish, ohne den Abgleich selbst zu starten).</summary>
    public (int AbgelaufeneStopps, int TourenAufgeraeumt) Veroeffentlichen()
    {
        var abg = Stammdaten.AbgelaufeneAusTouren(Daten.Objekte, Daten.Touren);
        var aufger = Tagestouren.Aufraeumen(Daten.Touren);
        LokalSpeichern();
        DatenOffen = true;
        return (abg, aufger);
    }

    /// <summary>Foto endgültig löschen: aus der Ereignisdatei (Cache + Nextcloud), aus Nextcloud und vom PC (delete_photo).</summary>
    public void FotoLoeschen(Dav dav, Ereignis e, string datei)
    {
        if (e.Basis.Length > 0) throw new PlanerFehler("Fotos aus dem Archiv können hier nicht gelöscht werden.");
        var rev = e.Revier.Length > 0 ? e.Revier : e["revier"];
        var pfad = Path.Combine(Daten.Cache, "Ereignisse", rev, e.Datei);
        var json = JsonNode.Parse(File.ReadAllText(pfad)) as JsonObject ?? throw new PlanerFehler("Ereignisdatei nicht lesbar.");
        json["fotos"] = new JsonArray(J.Liste(json, "fotos").Where(f => f != datei).Select(f => (JsonNode)JsonValue.Create(f)!).ToArray());
        var raw = Jsonhife.Serialisieren(json);
        File.WriteAllText(pfad, raw);
        dav.Schreiben($"Ereignisse/{rev}/{e.Datei}", raw);
        dav.Loeschen($"Fotos/{rev}/{datei}");
        var foto = Path.Combine(Daten.Cache, "Fotos", rev, datei);
        if (File.Exists(foto)) File.Delete(foto);
    }
}
