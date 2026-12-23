using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;
using Waechterkontrolle.Leitstelle.Core.Wachbuch;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>Datum im Format TT.MM.JJJJ.</summary>
public static class Datum
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    public static bool Lesen(string text, out DateOnly d) => DateOnly.TryParseExact(text.Trim(), "dd.MM.yyyy", De, DateTimeStyles.None, out d);

    public static string Zeigen(DateOnly d) => d.ToString("dd.MM.yyyy", De);

    /// <summary>„2026-12-24…“ → „24.12.2026“, sonst leer.</summary>
    public static string AusIso(string? t) => t is { Length: >= 10 } && DateOnly.TryParseExact(t[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? Zeigen(d) : "";

    public static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>Besonderheiten an Objekten (Fremdfirma vor Ort …) mit „gilt bis“ – Streife und Leitstelle tragen sie ein.</summary>
public sealed class BesonderheitenFenster : DialogFenster
{
    private readonly IHaupt _h;
    private readonly DataGrid _tabelle;
    private List<JsonObject> _zeilen = [];

    public BesonderheitenFenster(IHaupt h) : base("Besonderheiten an Objekten", 1040)
    {
        _h = h;
        Owner = h.Fenster;
        MinWidth = 1000;
        Inhalt.Children.Add(Ui.Hinweis("Besonderheiten (z. B. „Fremdfirma vor Ort, Tor bleibt offen“) sehen die Fahrer in der App gelb beim Objekt und bekommen eine Benachrichtigung, wenn eine neu dazukommt. Nach „Gilt bis“ verschwinden sie von selbst. Einträge der Streife bitte prüfen: berechtigt → „Geprüft“, sonst ändern oder löschen.", 980));
        var (rahmen, tabelle) = Ui.Baum([("Status", 110), ("Objekt", 200), ("Besonderheit", 0), ("Ab", 85), ("Gilt bis", 85), ("Eingetragen von", 220)], "Besonderheit", mehrfachAuswahl: false);
        _tabelle = tabelle;
        rahmen.Height = 330;
        rahmen.Margin = new Thickness(0, 8, 0, 0);
        _tabelle.MouseDoubleClick += (_, _) => Aendern();
        Inhalt.Children.Add(rahmen);
        var leiste = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var k in new[] { Ui.Knopf("＋ Neue Besonderheit …", (_, _) => Neu(), primaer: true), Ui.Knopf("Ändern …", (_, _) => Aendern()), Ui.Knopf("✔ Geprüft (berechtigt)", (_, _) => Pruefen()), Ui.Knopf("Löschen", (_, _) => Loeschen()), Ui.Knopf("Schließen", (_, _) => Close()) })
        {
            k.Margin = new Thickness(0, 0, 6, 6);
            leiste.Children.Add(k);
        }
        Inhalt.Children.Add(leiste);
        Zeigen();
        Closed += (_, _) => _h.Melden(Aenderung.Besonderheiten);
    }

    private JsonObject? Gewaehlt() => _tabelle.SelectedIndex >= 0 && _tabelle.SelectedIndex < _zeilen.Count ? _zeilen[_tabelle.SelectedIndex] : null;

    private void Zeigen()
    {
        var namen = _h.S.Daten.Objekte.ToDictionary(o => J.Text(o, "id"), o => J.Text(o, "name"));
        var heute = DateOnly.FromDateTime(DateTime.Today);
        _zeilen = [.. _h.S.Besonderheiten];
        _tabelle.ItemsSource = _zeilen.Select(b =>
        {
            var status = Besonderheiten.Offen(b) ? "⚠ prüfen" : Besonderheiten.Gilt(b, heute) ? "✔ gilt" : string.CompareOrdinal(J.Text(b, "bis"), Datum.Iso(heute)) < 0 ? "abgelaufen" : "ab später";
            var objekt = $"{J.Text(b, "objekt")} {(namen.TryGetValue(J.Text(b, "objekt"), out var n) ? n : J.Text(b, "objektName"))}".Trim();
            var von = J.Text(b, "wer") + (J.Text(b, "quelle") == "App" ? " (App)" : " (Leitstelle)") + (J.Text(b, "geprueft").Length > 0 ? $" · geprüft {J.Text(b, "geprueft")}" : "");
            return new Ui.Zeile([status, objekt, J.Text(b, "text").Replace("\n", " "), Datum.AusIso(J.Text(b, "ab")), Datum.AusIso(J.Text(b, "bis")), von]);
        }).ToList();
    }

    private JsonObject? Formular(JsonObject? b)
    {
        var namen = _h.S.Daten.Objekte.ToDictionary(o => J.Text(o, "id"), o => J.Text(o, "name"));
        var r = EingabeDialog.Fragen(this, "Besonderheit",
        [
            new("objekt", "Objekt-ID (z. B. 1201)", b is null ? "" : J.Text(b, "objekt"), Breite: 140),
            new("text", "Was ist zu beachten?", b is null ? "" : J.Text(b, "text"), EingabeArt.Mehrzeilig, Breite: 420, Zeilen: 3, Hinweis: "z. B. Fa. Müller vor Ort, Tor bleibt offen"),
            new("ab", "Gilt ab (TT.MM.JJJJ, leer = sofort)", b is null ? "" : Datum.AusIso(J.Text(b, "ab")), Breite: 120),
            new("bis", "Gilt bis einschließlich (TT.MM.JJJJ)", b is null ? Datum.Zeigen(DateOnly.FromDateTime(DateTime.Today)) : Datum.AusIso(J.Text(b, "bis")), Breite: 120),
        ], pruefen: w =>
        {
            if (w["ab"].Trim().Length > 0 && !Datum.Lesen(w["ab"], out _) || !Datum.Lesen(w["bis"], out _)) return "Datum bitte als TT.MM.JJJJ eingeben.";
            if (!namen.ContainsKey(w["objekt"].Trim())) return $"Objekt „{w["objekt"]}“ gibt es nicht.";
            return w["text"].Trim().Length == 0 ? "Bitte eintragen, was zu beachten ist." : null;
        });
        if (r is null) return null;
        var neu = b is null
            ? new JsonObject { ["quelle"] = "Leitstelle", ["erstellt"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"), ["wer"] = Environment.UserName }
            : (JsonObject)b.DeepClone();
        neu["objekt"] = r["objekt"].Trim();
        neu["objektName"] = namen[r["objekt"].Trim()];
        neu["text"] = r["text"].Trim();
        neu["ab"] = r["ab"].Trim().Length > 0 && Datum.Lesen(r["ab"], out var ab) ? Datum.Iso(ab) : "";
        Datum.Lesen(r["bis"], out var bis);
        neu["bis"] = Datum.Iso(bis);
        if (b is not null && J.Text(b, "quelle") == "App" && J.Text(b, "geprueft").Length == 0) neu["geprueft"] = $"{DateTime.Now:dd.MM.yyyy HH:mm} (geändert)";
        return neu;
    }

    private void Neu()
    {
        if (Formular(null) is { } b) Schreiben(d => Besonderheiten.Speichern(d, b), "Besonderheit gespeichert");
    }

    private void Aendern()
    {
        if (Gewaehlt() is { } b && Formular(b) is { } b2) Schreiben(d => Besonderheiten.Speichern(d, b2), "Besonderheit geändert");
    }

    private void Pruefen()
    {
        if (Gewaehlt() is not { } b || !Besonderheiten.Offen(b)) return;
        var b2 = (JsonObject)b.DeepClone();
        b2["geprueft"] = $"{DateTime.Now:dd.MM.yyyy HH:mm} {Environment.UserName}".Trim();
        Schreiben(d => Besonderheiten.Speichern(d, b2), "Besonderheit als geprüft markiert");
    }

    private void Loeschen()
    {
        if (Gewaehlt() is { } b && Ui.Frage(this, "Löschen", $"Besonderheit „{J.Text(b, "text")}“ löschen?\nSie verschwindet dann auch auf den Handys."))
            Schreiben(d => { Besonderheiten.Loeschen(d, b); return b; }, "Besonderheit gelöscht");
    }

    private async void Schreiben(Func<Dav, object> aktion, string meldung)
    {
        if (_h.Dav() is not { } dav) return;
        try
        {
            var liste = await _h.Hintergrund(() =>
            {
                aktion(dav);
                return Besonderheiten.Sync(dav, _h.S.Daten.Ordner);
            });
            _h.S.Besonderheiten.Clear();
            _h.S.Besonderheiten.AddRange(liste);
            _h.Status(meldung);
            Zeigen();
        }
        catch (Exception e) when (e is PlanerFehler or IOException or HttpRequestException)
        {
            Ui.Fehler(this, "Besonderheiten", $"Speichern in der Nextcloud fehlgeschlagen:\n{e.Message}");
        }
    }
}

/// <summary>Zeitgesteuerte Durchsagen, die noch nicht angezeigt wurden: ansehen und zurücknehmen.</summary>
public sealed class GeplanteDurchsagenFenster : DialogFenster
{
    private readonly IHaupt _h;
    private readonly Dav _dav;
    private readonly DataGrid _tabelle;
    private List<(DateTime Am, JsonObject Durchsage)> _zeilen = [];

    public GeplanteDurchsagenFenster(IHaupt h, Dav dav) : base("Geplante Durchsagen", 820)
    {
        _h = h;
        _dav = dav;
        Owner = h.Fenster;
        Inhalt.Children.Add(Ui.Hinweis("Diese Durchsagen erscheinen bei den Fahrern erst zur angegebenen Zeit. Löschen wirkt auf den Handys beim nächsten Abruf (App offen und Internet).", 760));
        var (rahmen, tabelle) = Ui.Baum([("Anzeigen am", 130), ("Empfänger", 120), ("Text", 0), ("Von", 120)], "Durchsage", mehrfachAuswahl: false);
        _tabelle = tabelle;
        rahmen.Height = 260;
        rahmen.Margin = new Thickness(0, 8, 0, 0);
        Inhalt.Children.Add(rahmen);
        Inhalt.Children.Add(KnopfLeiste(Ui.Knopf("Löschen", (_, _) => Loeschen()), Ui.Knopf("Schließen", (_, _) => Close())));
        Loaded += (_, _) => Laden(null);
    }

    private void Loeschen()
    {
        if (_tabelle.SelectedIndex < 0 || _tabelle.SelectedIndex >= _zeilen.Count) return;
        var (am, d) = _zeilen[_tabelle.SelectedIndex];
        if (Ui.Frage(this, "Löschen", $"Durchsage für {am:dd.MM.yyyy HH:mm} Uhr löschen?\n\n{J.Text(d, "text")}")) Laden(J.Text(d, "id"));
    }

    /// <summary>Liste neu holen, vorher ggf. eine Durchsage löschen.</summary>
    private async void Laden(string? loeschen)
    {
        try
        {
            _zeilen = await _h.Hintergrund(() =>
            {
                if (loeschen is not null) Durchsagen.GeplanteLoeschen(_dav, loeschen);
                return Durchsagen.Geplante(_dav);
            });
            _tabelle.ItemsSource = _zeilen.Select(z => new Ui.Zeile([z.Am.ToString("dd.MM.yyyy HH:mm"),
                Durchsagen.Empfaenger(z.Durchsage), J.Text(z.Durchsage, "text").Replace("\n", " "), J.Text(z.Durchsage, "von")])).ToList();
            if (loeschen is not null) _h.Status("Geplante Durchsage gelöscht");
        }
        catch (Exception e) when (e is PlanerFehler or IOException or HttpRequestException)
        {
            Ui.Fehler(this, "Geplante Durchsagen", $"Zugriff auf die Nextcloud fehlgeschlagen:\n{e.Message}");
        }
    }
}

/// <summary>Hausverbote je Objekt: Eintrag, Fotos, Verlängern, Aufheben.</summary>
public sealed class HausverboteFenster : DialogFenster
{
    private readonly IHaupt _h;
    private readonly DataGrid _tabelle;
    private readonly ComboBox _objekt = new() { Width = 340 };
    private readonly WrapPanel _fotos = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly List<string> _werte = ["Alle Objekte"];
    private List<JsonObject> _zeilen = [];

    public HausverboteFenster(IHaupt h) : base("Hausverbote", 1040)
    {
        _h = h;
        Owner = h.Fenster;
        MinWidth = 1000;
        var objs = h.S.Daten.Objekte.Where(o => J.Haken(o, "hausverbote")).OrderBy(o => J.Text(o, "id"), StringComparer.Ordinal).ToList();
        _werte.AddRange(objs.Select(o => $"{J.Text(o, "id")} – {J.Text(o, "name")}"));
        _objekt.ItemsSource = _werte;
        _objekt.SelectedIndex = _werte.Count == 2 ? 1 : 0;
        var kopf = new StackPanel { Orientation = Orientation.Horizontal };
        kopf.Children.Add(Ui.Beschriftung("Objekt:"));
        _objekt.Margin = new Thickness(8, 0, 0, 0);
        kopf.Children.Add(_objekt);
        Inhalt.Children.Add(kopf);
        var (rahmen, tabelle) = Ui.Baum([("Objekt", 150), ("Name", 160), ("Aussehen / Merkmale", 0), ("Grund", 200), ("Gültig bis", 90), ("Fotos", 50), ("Eingetragen von", 150)], "Aussehen / Merkmale", mehrfachAuswahl: false);
        _tabelle = tabelle;
        rahmen.Height = 280;
        rahmen.Margin = new Thickness(0, 8, 0, 0);
        _tabelle.SelectionChanged += (_, _) => Bilder();
        _tabelle.MouseDoubleClick += (_, _) => Bearbeiten();
        _objekt.SelectionChanged += (_, _) => Zeigen();
        Inhalt.Children.Add(rahmen);
        Inhalt.Children.Add(_fotos);
        Inhalt.Children.Add(Ui.Hinweis("Nach Ablauf (Tag nach „Gültig bis“) werden Eintrag und Fotos automatisch gelöscht – in der Nextcloud, auf diesem PC und auf den Handys. Foto anklicken = groß anzeigen · rechte Maustaste = Foto löschen. Ins Wachbuch kommt nur „Hausverbot erteilt (gültig bis …)“ mit Grund – ohne Name und Fotos.", 980));
        var leiste = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var k in new[] { Ui.Knopf("＋ Neues Hausverbot", (_, _) => Neu(), primaer: true), Ui.Knopf("Bearbeiten / verlängern", (_, _) => Bearbeiten()), Ui.Knopf("📷 Fotos hinzufügen …", (_, _) => FotoDazu()),
                     Ui.Knopf("Aufheben (löschen)", (_, _) => Aufheben()), Ui.Knopf("⟳ Aktualisieren", (_, _) => Schreiben(_ => 0, "Hausverbote aktualisiert")), Ui.Knopf("Schließen", (_, _) => Close()) })
        {
            k.Margin = new Thickness(0, 0, 6, 6);
            leiste.Children.Add(k);
        }
        Inhalt.Children.Add(leiste);
        Zeigen();
        Closed += (_, _) => _h.Melden(Aenderung.Hausverbote);
        Loaded += (_, _) => Schreiben(_ => 0, "Hausverbote aktualisiert", still: true);
    }

    private string? Oid() => _objekt.SelectedIndex <= 0 ? null : _werte[_objekt.SelectedIndex].Split(" – ", 2)[0];

    private JsonObject? Gewaehlt() => _tabelle.SelectedIndex >= 0 && _tabelle.SelectedIndex < _zeilen.Count ? _zeilen[_tabelle.SelectedIndex] : null;

    private void Zeigen()
    {
        var namen = _h.S.Daten.Objekte.ToDictionary(o => J.Text(o, "id"), o => J.Text(o, "name"));
        _zeilen = [.. _h.S.Hausverbote.Where(x => Oid() is not { } o || J.Text(x, "objekt") == o)];
        _tabelle.ItemsSource = _zeilen.Select(x =>
        {
            var bis = Hausverbote.Bis(x);
            return new Ui.Zeile([$"{J.Text(x, "objekt")} {(namen.TryGetValue(J.Text(x, "objekt"), out var n) ? n : J.Text(x, "objektName"))}".Trim(),
                J.Text(x, "name").Length > 0 ? J.Text(x, "name") : "(unbekannt)", J.Text(x, "beschreibung").Replace("\n", " "), J.Text(x, "grund"),
                bis is { } d ? Datum.Zeigen(d) : J.Text(x, "bis") is { Length: > 0 } t ? t : "?", J.Liste(x, "fotos").Count.ToString(), J.Text(x, "von")]);
        }).ToList();
        Bilder();
    }

    private void Bilder()
    {
        _fotos.Children.Clear();
        if (Gewaehlt() is not { } x) return;
        foreach (var fn in J.Liste(x, "fotos"))
        {
            var pfad = Path.Combine(_h.S.HvOrdner, KundenWachbuch.SafeName(fn));
            if (!File.Exists(pfad) || Vorschau(pfad) is not { } bild)
            {
                _fotos.Children.Add(Ui.Hinweis("(Foto wird geladen …)"));
                continue;
            }
            var img = new Image { Source = bild, Height = 140, Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand };
            img.MouseLeftButtonUp += (_, _) => Oeffnen(pfad);
            img.MouseRightButtonUp += (_, _) => FotoWeg(x, fn);
            _fotos.Children.Add(img);
        }
    }

    private static System.Windows.Media.Imaging.BitmapImage? Vorschau(string pfad)
    {
        try
        {
            var b = new System.Windows.Media.Imaging.BitmapImage();
            b.BeginInit();
            b.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            b.DecodePixelWidth = 280;
            b.UriSource = new Uri(pfad);
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or UriFormatException)
        {
            return null;
        }
    }

    private static void Oeffnen(string pfad) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(pfad) { UseShellExecute = true });

    private Dictionary<string, string>? Formular(JsonObject h, string titel)
    {
        var b = Hausverbote.Bis(h);
        var r = EingabeDialog.Fragen(this, titel,
        [
            new("name", "Name (falls bekannt)", J.Text(h, "name"), Breite: 360),
            new("beschreibung", "Aussehen / Merkmale", J.Text(h, "beschreibung"), EingabeArt.Mehrzeilig, Breite: 420, Zeilen: 3, Hinweis: "Größe, Haare, Kleidung …"),
            new("grund", "Grund", J.Text(h, "grund"), Breite: 420, Hinweis: "erscheint auch im Wachbuch"),
            new("bis", "Gilt bis einschließlich (TT.MM.JJJJ)", b is { } d ? Datum.Zeigen(d) : "", Breite: 120),
        ], pruefen: w => !Datum.Lesen(w["bis"], out var bis) ? "Bitte das Datum als TT.MM.JJJJ eingeben."
            : bis < DateOnly.FromDateTime(DateTime.Today) ? "Bitte ein Datum ab heute eintragen (TT.MM.JJJJ)." : null);
        return r;
    }

    private List<byte[]> FotosWaehlen()
    {
        var dlg = new OpenFileDialog { Multiselect = true, Title = "Fotos (Ausweis / Gesicht) auswählen", Filter = "Bilder|*.jpg;*.jpeg;*.png;*.heic;*.bmp|Alle Dateien|*.*" };
        if (dlg.ShowDialog(this) != true) return [];
        var aus = new List<byte[]>();
        foreach (var f in dlg.FileNames)
        {
            try { aus.Add(File.ReadAllBytes(f)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Ui.Warnung(this, "Foto", $"{Path.GetFileName(f)} konnte nicht gelesen werden:\n{e.Message}"); }
        }
        return aus;
    }

    private void Neu()
    {
        if (Oid() is not { } o) { Ui.Info(this, "Hausverbot", "Bitte oben zuerst das Objekt auswählen."); return; }
        if (Formular([], $"Neues Hausverbot – Objekt {o}") is not { } x) return;
        var fotos = Ui.Frage(this, "Fotos", "Jetzt Fotos (Ausweis / Gesicht) hinzufügen?") ? FotosWaehlen() : [];
        Datum.Lesen(x["bis"], out var bis);
        var h = new JsonObject
        {
            ["id"] = Hausverbote.NeueId(), ["objekt"] = o, ["objektName"] = _h.S.Daten.Objekte.FirstOrDefault(p => J.Text(p, "id") == o) is { } ob ? J.Text(ob, "name") : "",
            ["name"] = x["name"], ["beschreibung"] = x["beschreibung"], ["grund"] = x["grund"], ["bis"] = Datum.Iso(bis),
            ["erstellt"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"), ["von"] = "Leitstelle", ["fotos"] = new JsonArray(),
        };
        Schreiben(d => Hausverbote.Speichern(d, h, fotos, _h.S.HvOrdner), $"Hausverbot für Objekt {o} eingetragen");
    }

    private void Bearbeiten()
    {
        if (Gewaehlt() is not { } h) { Ui.Info(this, "Hausverbot", "Bitte zuerst einen Eintrag in der Liste markieren."); return; }
        if (Formular(h, "Hausverbot bearbeiten / verlängern") is not { } x) return;
        Datum.Lesen(x["bis"], out var bis);
        var h2 = (JsonObject)h.DeepClone();
        h2["name"] = x["name"]; h2["beschreibung"] = x["beschreibung"]; h2["grund"] = x["grund"]; h2["bis"] = Datum.Iso(bis);
        h2["geaendert"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"); h2["geaendertVon"] = "Leitstelle";
        Schreiben(d => Hausverbote.Speichern(d, h2, [], _h.S.HvOrdner), "Hausverbot geändert");
    }

    private void FotoDazu()
    {
        if (Gewaehlt() is not { } h) { Ui.Info(this, "Foto", "Bitte zuerst einen Eintrag in der Liste markieren."); return; }
        var fotos = FotosWaehlen();
        if (fotos.Count > 0) Schreiben(d => Hausverbote.Speichern(d, h, fotos, _h.S.HvOrdner), $"{fotos.Count} Foto(s) hinzugefügt");
    }

    private void FotoWeg(JsonObject h, string fn)
    {
        if (Ui.Frage(this, "Foto löschen", "Dieses Foto endgültig löschen?")) Schreiben(d => Hausverbote.FotoLoeschen(d, h, fn, _h.S.HvOrdner), "Foto gelöscht");
    }

    private void Aufheben()
    {
        if (Gewaehlt() is not { } h) { Ui.Info(this, "Hausverbot", "Bitte zuerst einen Eintrag in der Liste markieren."); return; }
        if (Ui.Frage(this, "Hausverbot aufheben", $"Hausverbot für „{(J.Text(h, "name").Length > 0 ? J.Text(h, "name") : "unbekannte Person")}“ jetzt aufheben?\n\nEintrag und Fotos werden endgültig gelöscht (Nextcloud, PC und Handys)."))
            Schreiben(d => { Hausverbote.Aufheben(d, h, _h.S.HvOrdner); return 0; }, "Hausverbot aufgehoben");
    }

    private async void Schreiben(Func<Dav, object> aktion, string meldung, bool still = false)
    {
        if (_h.Dav(still) is not { } dav) return;
        try
        {
            var liste = await _h.Hintergrund(() =>
            {
                aktion(dav);
                return Hausverbote.Sync(dav, _h.S.HvOrdner);
            });
            _h.S.Hausverbote.Clear();
            _h.S.Hausverbote.AddRange(liste);
            if (!still) _h.Status(meldung);
            Zeigen();
        }
        catch (Exception e) when (e is PlanerFehler or IOException or HttpRequestException)
        {
            if (still) _h.Status($"Hausverbote nicht geladen: {e.Message}");
            else Ui.Fehler(this, "Hausverbote", $"Speichern in der Nextcloud fehlgeschlagen:\n{e.Message}");
        }
    }
}
