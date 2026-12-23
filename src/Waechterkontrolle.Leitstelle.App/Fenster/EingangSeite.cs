using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Controls.Primitives;
using Waechterkontrolle.Leitstelle.Core.Wachbuch;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Waechterkontrolle.Common.Wpf.Steuerelemente;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Ereignisse;
using Waechterkontrolle.Leitstelle.Core.Excel;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>Reiter „Wachbuch“: Meldungen der Streifen prüfen, sichten, korrigieren, dem Kunden mailen.</summary>
public sealed class EingangSeite : Seite
{
    private const int MaxZeilen = 1500;

    private readonly KpiKarte _offen = new() { Titel = "Offen (wichtig)" }, _geprueft = new() { Titel = "Geprüft" },
        _heute = new() { Titel = "Ereignisse heute" }, _fotos = new() { Titel = "Fotos verfügbar" };
    private readonly TextBox _suche = Feld(160), _objekt = Feld(80);
    private readonly ComboBox _fahrer = new() { Width = 110, IsEditable = false }, _art = new() { Width = 200, IsEditable = false };
    private readonly CheckBox _nurWichtig = Haken("nur wichtig"), _kundeOffen = Haken("Kunde noch nicht informiert");
    private readonly DataGrid _tabelle;
    private readonly TextBox _detail = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 110, MaxHeight = 190, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 4, 0, 4) };
    private readonly WrapPanel _fotoLeiste = new();
    private readonly DispatcherTimer _verzoegerung = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private List<List<Ereignis>> _gezeigt = [];
    private List<object?[]> _exportZeilen = [];
    private bool _fuelle;
    private Dictionary<string, string> _crew = [];

    public EingangSeite(IHaupt haupt) : base(haupt)
    {
        var wurzel = new DockPanel();

        var karten = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, 0, 4) };
        _offen.Akzent = Pinsel("Wk.Alarm");
        _geprueft.Akzent = Pinsel("Wk.Ok");
        _heute.Akzent = Pinsel("Wk.Info");
        _fotos.Akzent = Pinsel("Wk.Warnung");
        foreach (var k in new[] { _offen, _geprueft, _heute, _fotos }) { k.Kompakt = true; karten.Children.Add(k); }
        DockPanel.SetDock(karten, Dock.Top);
        wurzel.Children.Add(karten);

        var filter = Umbruch(Gruppe("Suche", _suche), Gruppe("Fahrer", _fahrer), Gruppe("Art", _art), Gruppe("Objekt-ID", _objekt), _nurWichtig, _kundeOffen);
        DockPanel.SetDock(filter, Dock.Top);
        wurzel.Children.Add(filter);

        var knoepfe = Umbruch(
            Ui.Knopf("Mail an Kunden …", (_, _) => MailDialog(), primaer: true),
            Ui.Knopf("Anzeige als Excel exportieren …", (_, _) => ExcelExport()),
            Ui.Knopf("Als gesichtet markieren / zurücknehmen", (_, _) => Gesichtet()),
            Ui.Knopf("Eintrag korrigieren …", (_, _) => Korrigieren()),
            Ui.Knopf("Kontrolle nachtragen …", (_, _) => NachtragDialog()),
            Ui.Knopf("Wachbuch erstellen & hochladen …", (_, _) => WachbuchDialog()),
            Ui.Knopf("Durchsage an Streifen …", (_, _) => DurchsageDialog()),
            Ui.Knopf("Geplante Durchsagen …", (_, _) => { if (H.Dav() is { } dav) new GeplanteDurchsagenFenster(H, dav).ShowDialog(); }));
        DockPanel.SetDock(knoepfe, Dock.Bottom);
        wurzel.Children.Add(knoepfe);

        var unten = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        unten.Children.Add(Ui.Beschriftung("Details zum Ereignis"));
        unten.Children.Add(_detail);
        unten.Children.Add(_fotoLeiste);
        DockPanel.SetDock(unten, Dock.Bottom);
        wurzel.Children.Add(unten);

        var (rahmen, tabelle) = Ui.Baum([("Zeit", 125), ("Fahrer", 90), ("Objekt", 70), ("Art", 200), ("Text", 0), ("Fester Termin", 135), ("Wichtig", 62), ("Gesichtet", 75), ("Kunde gemailt", 115)], "Text");
        _tabelle = tabelle;
        _tabelle.SelectionChanged += (_, _) => DetailZeigen();
        wurzel.Children.Add(rahmen);
        Content = wurzel;

        _fahrer.ItemsSource = new List<string> { "Alle" };
        _fahrer.SelectedIndex = 0;
        _art.ItemsSource = new[] { "Alle" }.Concat(Auswertung.Art.Values).ToList();
        _art.SelectedIndex = 0;
        _verzoegerung.Tick += (_, _) => { _verzoegerung.Stop(); Neu(); };
        void Spaeter() { if (!_fuelle) { _verzoegerung.Stop(); _verzoegerung.Start(); } }
        _suche.TextChanged += (_, _) => Spaeter();
        _objekt.TextChanged += (_, _) => Spaeter();
        _fahrer.SelectionChanged += (_, _) => Spaeter();
        _art.SelectionChanged += (_, _) => Spaeter();
        _nurWichtig.Click += (_, _) => Spaeter();
        _kundeOffen.Click += (_, _) => Spaeter();
    }

    public override void Aktualisieren(Aenderung was)
    {
        if ((was & (Aenderung.Config | Aenderung.Stammdaten)) != 0) FahrerFuellen();
        if ((was & (Aenderung.Ereignisse | Aenderung.Status | Aenderung.Stammdaten | Aenderung.Config)) != 0) Neu();
    }

    public override void Gezeigt() => Neu();

    private void FahrerFuellen()
    {
        _fuelle = true;
        var alt = _fahrer.SelectedItem as string ?? "Alle";
        var liste = new List<string> { "Alle" };
        liste.AddRange(J.Liste(S.Daten.Config, "mitarbeiter"));
        _fahrer.ItemsSource = liste;
        _fahrer.SelectedItem = liste.Contains(alt) ? alt : "Alle";
        _fuelle = false;
    }

    /// <summary>Fahrer und Beifahrer des Einsatzes, bei Nachträgen der eingetragene Mitarbeiter.</summary>
    private string Wer(Ereignis e) => _crew.GetValueOrDefault(e.Einsatz, "") is { Length: > 0 } c ? c : e["mitarbeiter"];

    private bool Passt(Ereignis e)
    {
        var fahrer = _fahrer.SelectedItem as string ?? "Alle";
        var art = _art.SelectedItem as string ?? "Alle";
        if (fahrer != "Alle" && !Wer(e).Split(", ").Contains(fahrer)) return false;
        if (art != "Alle" && Auswertung.ArtText(e.Typ) != art) return false;
        if (_nurWichtig.IsChecked == true && !J.Haken(e.Daten, "wichtig")) return false;
        if (_kundeOffen.IsChecked == true && (!J.Haken(e.Daten, "wichtig") || S.Daten.Status[e["id"]] is JsonObject s && J.Text(s, "gemailt").Length > 0)) return false;
        if (_objekt.Text.Trim() is { Length: > 0 } o && o != e.Objekt) return false;
        var q = _suche.Text.Trim();
        if (q.Length > 0)
        {
            var heu = string.Join(" ", new[] { "objekt", "objektName", "kategorie" }.Select(k => e[k])) + " " + Wer(e) + " " + Auswertung.Text(e);
            if (!heu.Contains(q, StringComparison.CurrentCultureIgnoreCase)) return false;
        }
        return true;
    }

    private JsonObject StatusVon(Ereignis e) => S.Daten.Status[e["id"]] as JsonObject ?? new JsonObject();

    private void Neu()
    {
        var gewaehlt = _gezeigt.Where((_, i) => _tabelle.SelectedItems.Contains(_tabelle.Items.Count > i ? _tabelle.Items[i] : null)).Select(g => g[0]["id"]).ToHashSet();
        var st = S.Daten.Status;
        var gruppen = Auswertung.KontrollGruppen(S.Ereignisse.Where(x => x.Typ != "besuch_ende").Select(x => Auswertung.Korr(x, st)));
        var zeilen = new List<Ui.Zeile>();
        _gezeigt = [];
        _exportZeilen = [];
        _crew = Auswertung.CrewMap(S.Ereignisse);
        var gekuerzt = false;
        foreach (var g in gruppen)
        {
            if (_gezeigt.Count >= MaxZeilen) { gekuerzt = true; break; }
            if (!g.Any(Passt)) continue;
            var e = g[0];
            var wichtig = g.Any(x => J.Haken(x.Daten, "wichtig"));
            var gesichtet = g.All(x => J.Haken(StatusVon(x), "gesichtet"));
            var termin = "";
            if (g.FirstOrDefault(x => x["termin"].Length > 0) is { } t)
            {
                termin = $"{t["termin"]} {t["terminStatus"]}".Trim();
                if (t["terminStatus"] is { Length: > 0 } ts && ts != "pünktlich") termin += $" ({J.Zahl(t.Daten, "abweichungMin", 0):+#;-#;0} Min)";
            }
            var gemailt = string.Join(", ", g.Select(x => J.Text(StatusVon(x), "gemailt")).Where(x => x.Length > 0).Distinct());
            var farbe = gesichtet ? Pinsel("Wk.Ok") : wichtig ? Pinsel("Wk.Alarm") : e.Typ is "termin_verpasst" or "nicht_durchgefuehrt" || termin.Contains("Min)") ? Pinsel("Wk.Warnung") : null;
            zeilen.Add(new Ui.Zeile([e.Ortszeit.ToString("dd.MM.yyyy HH:mm"), Wer(e), e.Objekt, Auswertung.GruppenArt(g),
                Auswertung.GruppenText(g, "  |  ").Replace("\n", " "), termin, wichtig ? "ja" : "", gesichtet ? "ja" : "", gemailt], farbe));
            _exportZeilen.Add([e.Ortszeit.ToString("dd.MM.yyyy"), e.Ortszeit.ToString("HH:mm"), e.Objekt, e["objektName"], Auswertung.GruppenArt(g),
                Auswertung.GruppenText(g, "\n"), Wer(e), e["fahrzeug"], termin, wichtig ? "ja" : "", gesichtet ? "ja" : "", gemailt]);
            _gezeigt.Add(g);
        }
        _tabelle.ItemsSource = zeilen;
        for (var i = 0; i < _gezeigt.Count; i++)
            if (gewaehlt.Contains(_gezeigt[i][0]["id"])) _tabelle.SelectedItems.Add(zeilen[i]);
        Karten();
        if (gekuerzt) H.Status("Anzeige auf die neuesten 1500 Einträge begrenzt – bitte Filter nutzen (ältere Daten: Reiter Archiv)");
    }

    /// <summary>Exportiert genau die Zeilen, die mit den aktuellen Filtern angezeigt werden (z. B. Objekt-ID + Suche für Sonderobjekte).</summary>
    private void ExcelExport()
    {
        if (_exportZeilen.Count == 0) { Ui.Info(H.Fenster, "Export", "Keine Einträge in der Anzeige – bitte Filter prüfen."); return; }
        var o = _objekt.Text.Trim();
        var dlg = new SaveFileDialog { DefaultExt = ".xlsx", Filter = "Excel|*.xlsx", FileName = $"Kontrollen{(o.Length > 0 ? "_" + o : "")}_{DateTime.Today:yyyy-MM-dd}.xlsx" };
        if (dlg.ShowDialog(H.Fenster) != true) return;
        string[] kopf = ["Datum", "Zeit", "Objekt", "Objektname", "Art", "Text", "Mitarbeiter", "Fahrzeug", "Fester Termin", "Wichtig", "Gesichtet", "Kunde gemailt"];
        double[] breiten = [11, 7, 8, 10, 24, 22, 60, 24, 12, 18, 8, 9, 16];
        try
        {
            Xlsx.Schreiben(dlg.FileName, [new Blatt("Kontrollen", [kopf.Cast<object?>().ToArray(), .. _exportZeilen], breiten, [6])]);
            Oeffnen(dlg.FileName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Ui.Fehler(H.Fenster, "Export", $"Excel-Datei konnte nicht gespeichert werden:\n{e.Message}");
        }
    }

    private void Karten()
    {
        var st = S.Daten.Status;
        var evs = S.Ereignisse.Select(x => Auswertung.Korr(x, st)).ToList();
        var offen = Auswertung.UngesichtetWichtig(S.Ereignisse, st).Count;
        var geprueft = evs.Count(e => J.Haken(e.Daten, "wichtig") && e.Typ is "vorkommnis" or "alarmfahrt" && J.Haken(StatusVon(e), "gesichtet"));
        var heute = evs.Count(e => e.Ortszeit.Date == DateTime.Today && e.Typ is not ("start" or "ende" or "besuch_ende" or "durchsage_gelesen"));
        var fotos = evs.Sum(e => J.Liste(e.Daten, "fotos").Count);
        _offen.Wert = offen.ToString();
        _geprueft.Wert = geprueft.ToString();
        _heute.Wert = heute.ToString();
        _fotos.Wert = fotos.ToString();
    }

    private List<List<Ereignis>> Auswahl() =>
        [.. _tabelle.SelectedItems.OfType<Ui.Zeile>().Select(z => _gezeigt[((List<Ui.Zeile>)_tabelle.ItemsSource).IndexOf(z)])];

    private List<Ereignis> AuswahlEreignisse() => [.. Auswahl().SelectMany(g => g)];

    private JsonObject ObjektVon(string oid) =>
        S.Daten.Objekte.Concat(Auswertung.UnbekannteObjekte(S.Daten.Objekte, S.Ereignisse)).FirstOrDefault(o => J.Text(o, "id") == oid)
        ?? new JsonObject { ["id"] = oid, ["name"] = "" };

    // ------------------------------------------------------------------ Detail

    private void DetailZeigen()
    {
        _detail.Clear();
        _fotoLeiste.Children.Clear();
        var gs = Auswahl();
        if (gs.Count != 1) return;
        var g = gs[0];
        var e = g[0];
        var crew = Auswertung.CrewMap(S.Ereignisse).GetValueOrDefault(e.Einsatz, "");
        var o = S.Daten.Objekte.FirstOrDefault(x => J.Text(x, "id") == e.Objekt);
        var pos = e["lat"].Length > 0 ? $"\nPosition: {e["lat"]}, {e["lon"]}" : "";
        var inhalt = g.Count == 1 ? Auswertung.Text(e)
            : string.Join("\n", g.Select(x => $"{x.Ortszeit:HH:mm}  " + (J.Haken(x.Daten, "wichtig") ? "❗ " : "") + Auswertung.Text(x).Replace("\n", "\n          ")));
        var text = $"{Auswertung.GruppenArt(g)} – {e.Ortszeit:dd.MM.yyyy HH:mm}\nObjekt {e.Objekt}{(e["objektGemeldet"].Length > 0 ? $" (gemeldet als {e["objektGemeldet"]})" : "")} {J.Text(o ?? [], "name")} {J.Text(o ?? [], "adresse")}\nMitarbeiter: {crew}{pos}\n\n{inhalt}";
        if (g.Any(x => J.Liste(x.Daten, "fotos").Count > 0)) text += "\n\n(Foto anklicken = öffnen, Rechtsklick = Foto löschen)";
        var link = Stammdaten.KartenLink(e.Daten);
        _detail.Text = text;
        if (link.Length > 0)
        {
            // Klickbarer Link (die TextBox zeigt Adressen nur als Text)
            var h = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("📍 Ort der Meldung auf der Karte öffnen")) { NavigateUri = new Uri(link), ToolTip = link };
            h.RequestNavigate += (_, a) => { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(a.Uri.AbsoluteUri) { UseShellExecute = true }); a.Handled = true; };
            _fotoLeiste.Children.Add(new TextBlock(h) { Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        foreach (var x in g)
            foreach (var fn in J.Liste(x.Daten, "fotos"))
            {
                var pfad = Auswertung.FotoPfad(S.Daten.Cache, x, fn);
                if (!File.Exists(pfad) || Vorschau(pfad) is not { } bild) continue;
                var img = new Image { Source = bild, Height = 110, Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand };
                img.MouseLeftButtonUp += (_, _) => Oeffnen(pfad);
                img.MouseRightButtonUp += (_, _) => FotoLoeschen(x, fn);
                _fotoLeiste.Children.Add(img);
            }
    }

    private async void FotoLoeschen(Ereignis e, string datei)
    {
        if (!Ui.Frage(H.Fenster, "Foto löschen", "Dieses Foto endgültig löschen?\n\nEs verschwindet aus dem Wachbuch, aus Mails und wird in Nextcloud und auf diesem PC gelöscht.\nDas Ereignis selbst bleibt bestehen.")) return;
        if (H.Dav() is not { } dav) return;
        try
        {
            await H.Hintergrund(() => { S.FotoLoeschen(dav, e, datei); return 0; });
            S.EreignisseNeuLaden();
            H.Status("Foto gelöscht – Wachbuch bei Bedarf neu erstellen");
            H.Melden(Aenderung.Ereignisse);
        }
        catch (Exception ex) when (ex is PlanerFehler or IOException or HttpRequestException or JsonException)
        {
            Ui.Fehler(H.Fenster, "Foto löschen", ex.Message);
        }
    }

    // ------------------------------------------------------------------ Aktionen

    private void Gesichtet()
    {
        var sel = AuswahlEreignisse();
        if (sel.Count == 0) return;
        var neu = !sel.All(e => J.Haken(StatusVon(e), "gesichtet"));
        foreach (var e in sel) Abgleich.StatusSetzen(S.Daten.Status, e["id"], ("gesichtet", JsonValue.Create(neu)));
        S.Daten.StatusSpeichern();
        Neu();
    }

    private void Korrigieren(Ereignis? e = null)
    {
        if (e is null)
        {
            var gs = Auswahl();
            if (gs.Count != 1) { Ui.Info(H.Fenster, "Korrigieren", "Bitte genau eine Zeile auswählen."); return; }
            if (gs[0].Count > 1)
            {
                var wahl = EingabeDialog.Fragen(H.Fenster, "Welchen Eintrag korrigieren?",
                    [new("eintrag", "Eintrag", "", EingabeArt.Auswahl, gs[0].Select(x => $"{x.Ortszeit:HH:mm}  {Auswertung.Text(x).Replace("\n", " ")[..Math.Min(70, Auswertung.Text(x).Length)]}").ToList(), Breite: 480)],
                    "Diese Kontrolle hat mehrere Einträge. Welcher soll korrigiert werden?", "Weiter");
                if (wahl is null) return;
                e = gs[0].FirstOrDefault(x => wahl["eintrag"].StartsWith($"{x.Ortszeit:HH:mm}  ", StringComparison.Ordinal));
                if (e is null) return;
            }
            else e = gs[0][0];
        }
        var orig = S.Ereignisse.FirstOrDefault(x => x["id"] == e["id"]) ?? e;
        var arten = S.Daten.Config["kategorien"] is JsonArray ka ? ka.OfType<JsonObject>().Select(k => J.Text(k, "name")).ToList() : [];
        var w = EingabeDialog.Fragen(H.Fenster, "Eintrag korrigieren",
        [
            new("objekt", "Objekt-ID", e.Objekt, Breite: 140),
            new("kategorie", "Art", e["kategorie"], EingabeArt.AuswahlFrei, arten, Breite: 300),
            new("text", "Text", e["text"], EingabeArt.Mehrzeilig, Breite: 460, Zeilen: 6),
        ], "Das Original bleibt erhalten; Wachbuch und Mail verwenden die korrigierte Fassung.");
        if (w is null) return;
        var k = new List<(string, JsonNode?)>();
        var korr = new JsonObject();
        if (w["objekt"].Trim() != orig.Objekt)
        {
            var oid = w["objekt"].Trim();
            korr["objekt"] = oid;
            if (S.Daten.Objekte.FirstOrDefault(o => J.Text(o, "id") == oid) is { } ob) korr["objektName"] = J.Text(ob, "name");
        }
        if (w["kategorie"].Trim() != orig["kategorie"]) korr["kategorie"] = w["kategorie"].Trim();
        if (w["text"].Trim() != orig["text"].Trim()) korr["text"] = w["text"].Trim();
        Abgleich.StatusSetzen(S.Daten.Status, e["id"], ("korrektur", korr));
        S.Daten.StatusSpeichern();
        Neu();
    }

    /// <summary>Sammelanzeige: alle noch nicht gesichteten wichtigen Ereignisse (einmal täglich ab 8 Uhr).</summary>
    public void Sammelinfo()
    {
        var todo = Auswertung.UngesichtetWichtig(S.Ereignisse, S.Daten.Status);
        if (todo.Count == 0) return;
        System.Media.SystemSounds.Exclamation.Play();
        var zeilen = string.Join("\n", todo.Take(15).Select(e => $"{e.Ortszeit:dd.MM. HH:mm}  Objekt {e.Objekt}: {Kurz(Auswertung.Text(e).Replace("\n", " "), 70)}"));
        var mehr = todo.Count > 15 ? $"\n… und {todo.Count - 15} weitere" : "";
        if (!Ui.Frage(H.Fenster, "Wichtige Ereignisse – Sammelmeldung", $"{todo.Count} wichtige(s) Ereignis(se) warten auf Prüfung:\n\n{zeilen}{mehr}\n\nJetzt im Eingang ansehen?")) return;
        _nurWichtig.IsChecked = true;
        _kundeOffen.IsChecked = false;
        H.SeiteZeigen("Eingang");
        Neu();
    }

    private static string Kurz(string t, int n) => t.Length > n ? t[..n] : t;

    /// <summary>Mail-Dialog für ein bestimmtes Ereignis (aus der Meldung „Wichtiges Ereignis“).</summary>
    public void MailFuer(Ereignis e)
    {
        _objekt.Text = e.Objekt;
        Neu();
        var i = _gezeigt.FindIndex(g => g.Any(x => x["id"] == e["id"]));
        if (i >= 0) { _tabelle.SelectedItems.Clear(); _tabelle.SelectedItems.Add(_tabelle.Items[i]); }
        MailDialog();
    }

    /// <summary>Info an alle Streifen, einen Fahrer oder eine Tour, sofort oder zu einem Zeitpunkt: erscheint dort als Popup mit „Gelesen“.</summary>
    private async void DurchsageDialog()
    {
        if (H.Dav() is not { } dav) return;
        const string sofort = "Sofort", geplant = "Geplant am";
        const string alle = "Alle Streifen", anFahrer = "Fahrer ", anTour = "Tour ";
        var heute = DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var empfaenger = new List<string> { alle };
        empfaenger.AddRange(J.Liste(S.Daten.Config, "mitarbeiter").Select(m => anFahrer + m));
        // Touren, die ab heute gefahren werden können: freigegebene und fester Wochenplan
        empfaenger.AddRange(S.Daten.Touren.Where(t => J.Liste(t, "wochentage").Count > 0 || J.Liste(t, "tage").Any(x => string.CompareOrdinal(x, heute) >= 0))
            .Select(t => anTour + J.Text(t, "name")).Distinct().Order(StringComparer.CurrentCultureIgnoreCase));
        var r = EingabeDialog.Fragen(H.Fenster, "Durchsage an die Streifen",
            [new EingabeFeld("an", "Empfänger", alle, EingabeArt.Auswahl, empfaenger, Hinweis: "Fahrer/Tour: erscheint, sobald das Handy mit diesem Fahrer bzw. dieser Tour unterwegs ist"),
             new EingabeFeld("text", "Text", "", EingabeArt.Mehrzeilig, Breite: 440, Zeilen: 4),
             new EingabeFeld("wann", "Wann anzeigen", sofort, EingabeArt.Auswahl, [sofort, geplant], Breite: 160),
             new EingabeFeld("datum", "Datum", DateTime.Today.ToString("dd.MM.yyyy"), Breite: 110),
             new EingabeFeld("von", "Uhrzeit", "", Hinweis: "z. B. 22:10 – Datum und Uhrzeit gelten nur bei „Geplant am“", Breite: 80)],
            "Sofort: Die Fahrer sehen die Durchsage binnen etwa 30 Sekunden als Popup (auch während der Tour). Geplant: Das Handy lädt sie vorab und meldet sich zur eingestellten Zeit, auch bei geschlossener App. Wer „Gelesen“ gedrückt hat, steht danach hier im Eingang.",
            "Senden", w =>
            {
                if (w["text"].Trim().Length == 0) return "Bitte einen Text eingeben.";
                if (w["wann"] == sofort) return w["von"].Trim().Length == 0 ? null : "Uhrzeit eingetragen: Bitte „Geplant am“ wählen oder die Uhrzeit leeren.";
                if (NachtragDatum(w) is not { } z) return "Bitte Datum und Uhrzeit prüfen (z. B. 24.12.2026 und 22:10).";
                return z <= DateTime.Now ? "Der Zeitpunkt muss in der Zukunft liegen." : null;
            });
        if (r is null) return;
        var an = r["an"];
        var fahrer = an.StartsWith(anFahrer) ? an[anFahrer.Length..] : "";
        var tour = an.StartsWith(anTour) ? an[anTour.Length..] : "";
        var am = r["wann"] == geplant ? NachtragDatum(r) : null;
        if (!Ui.Frage(H.Fenster, "Durchsage senden", $"An {(an == alle ? "ALLE Streifen" : an)} {(am is { } a ? $"am {a:dd.MM.yyyy} um {a:HH:mm} Uhr anzeigen" : "sofort senden")}?\n\n{r["text"].Trim()}")) return;
        try
        {
            await H.Hintergrund(() => Durchsagen.Senden(dav, r["text"], fahrer, Environment.UserName, am: am, tour: tour));
            H.Status(am is { } z ? $"Durchsage geplant für {z:dd.MM.yyyy HH:mm} Uhr" : "Durchsage gesendet");
        }
        catch (Exception e) when (e is PlanerFehler or IOException or HttpRequestException)
        {
            Ui.Fehler(H.Fenster, "Durchsage", $"Senden fehlgeschlagen:\n{e.Message}");
        }
    }

    private void MailDialog()
    {
        var sel = AuswahlEreignisse();
        if (sel.Count == 0) { Ui.Info(H.Fenster, "Mail", "Bitte ein oder mehrere Ereignisse auswählen (gleiches Objekt)."); return; }
        var oids = sel.Select(e => e.Objekt).Distinct().ToList();
        if (oids.Count != 1 || oids[0].Length == 0) { Ui.Info(H.Fenster, "Mail", "Alle ausgewählten Ereignisse müssen zum selben Objekt gehören."); return; }
        var oid = oids[0];
        var obj = ObjektVon(oid);
        var anzFotos = KundenMeldung.Anhaenge(S.Daten.Cache, sel).Count;
        string Koerper(bool fotos) => KundenMeldung.Text(obj, sel, S.Daten.Einstellung("signatur"), fotos, S.Daten.Cache);
        var betreff = $"Meldung zu Ihrem Objekt {(J.Text(obj, "name").Length > 0 ? J.Text(obj, "name") : oid)} ({oid})" + (J.Text(obj, "adresse").Length > 0 ? $", {J.Text(obj, "adresse")}" : "");

        var dlg = new MailFenster(H.Fenster, J.Text(obj, "email"), betreff, anzFotos, Koerper);
        if (dlg.ShowDialog() != true) return;
        var an = dlg.An.Trim();
        if (an.Length == 0) return;
        if (!Ui.Frage(H.Fenster, "Mail senden", $"Mail jetzt an {an} senden?")) return;
        var anhaenge = dlg.MitFotos ? KundenMeldung.Anhaenge(S.Daten.Cache, sel) : [];
        if (an != J.Text(obj, "email") && J.Text(obj, "id").Length > 0
            && Ui.Frage(H.Fenster, "Adresse speichern", "Diese Adresse beim Objekt als Kunden-E-Mail speichern?")
            && S.Daten.Objekte.FirstOrDefault(o => J.Text(o, "id") == oid) is { } ziel)
        {
            ziel["email"] = an;   // aktuelles Objekt per ID suchen (der Abgleich kann die Liste inzwischen erneuert haben)
            H.Veroeffentlichen();
        }
        _ = Senden(sel, an, dlg.Betreff, dlg.Text, anhaenge);
    }

    private async Task Senden(List<Ereignis> sel, string an, string betreff, string text, List<(string Pfad, string Name)> anhaenge)
    {
        H.Status("Sende Mail …");
        try
        {
            await KundenMeldung.SendenAsync(S.Daten.Einstellungen, an, betreff, text, anhaenge);
        }
        catch (Exception ex)
        {
            H.Status($"Mail-Fehler: {ex.Message}");
            Ui.Fehler(H.Fenster, "Mail", $"Mail konnte nicht gesendet werden:\n{ex.Message}");
            return;
        }
        var stempel = $"{DateTime.Now:dd.MM.yyyy HH:mm}";
        foreach (var e in sel) Abgleich.StatusSetzen(S.Daten.Status, e["id"], ("gemailt", JsonValue.Create(stempel)), ("gesichtet", JsonValue.Create(true)));
        S.Daten.StatusSpeichern();
        Neu();
        H.Status($"Mail an {an} gesendet ({stempel})");
    }

    private void WachbuchDialog()
    {
        var alle = S.Daten.Objekte.Concat(Auswertung.UnbekannteObjekte(S.Daten.Objekte, S.Ereignisse)).ToList();
        var ids = new List<string> { "(alle Objekte)" };
        ids.AddRange(alle.Select(o => J.Text(o, "id")));
        var sel = AuswahlEreignisse();
        var w = EingabeDialog.Fragen(H.Fenster, "Wachbuch erstellen",
        [
            new("objekt", "Objekt", sel.Count > 0 && sel[0].Objekt.Length > 0 ? sel[0].Objekt : ids[0], EingabeArt.AuswahlFrei, ids, Breite: 240),
            new("monat", "Monat (JJJJ-MM)", $"{DateTime.Now:yyyy-MM}", Breite: 110),
        ], "Wichtige Ereignisse erscheinen erst im Wachbuch, wenn sie geprüft und als „gesichtet“ markiert sind (ggf. vorher „Eintrag korrigieren“).",
        "Erstellen & hochladen", w =>
        {
            var t = w["monat"].Split('-');
            return t.Length == 2 && int.TryParse(t[0], out _) && int.TryParse(t[1], out var m) && m is >= 1 and <= 12 ? null : "Bitte Monat als JJJJ-MM eingeben.";
        });
        if (w is null) return;
        var p = w["monat"].Split('-');
        var (jahr, monat) = (int.Parse(p[0]), int.Parse(p[1]));
        var oid = w["objekt"];
        var ziele = oid == "(alle Objekte)" ? alle : [.. alle.Where(o => J.Text(o, "id") == oid)];
        _ = WachbuecherBauen(ziele, jahr, monat);
    }

    /// <summary>Kontrolle von Hand nachtragen: nur Kontrolle (eine Uhrzeit) oder Wachkraft vor Ort (von – bis), optional mit Vorkommnis.</summary>
    private async void NachtragDialog()
    {
        if (H.Dav() is not { } dav) return;
        // nur noch der Ablageordner in der Nextcloud (Ereignisse/<Revier>/), für die Anzeige ohne Bedeutung
        if (J.Liste(S.Daten.Config, "reviere").FirstOrDefault() is not { } rev) { Ui.Info(H.Fenster, "Nachtragen", "In den Einstellungen ist kein Revier eingetragen."); return; }
        const string nurKontrolle = "Nur Kontrolle (eine Uhrzeit)", vorOrt = "Wachkraft vor Ort (von – bis)";
        var arten = S.Daten.Config["kategorien"] is JsonArray ka ? ka.OfType<JsonObject>().Select(k => J.Text(k, "name")).ToList() : [];
        var ids = S.Daten.Objekte.Select(o => J.Text(o, "id")).ToList();
        var sel = AuswahlEreignisse();
        var w = EingabeDialog.Fragen(H.Fenster, "Kontrolle nachtragen",
        [
            new("objekt", "Objekt-ID", sel.Count > 0 ? sel[0].Objekt : _objekt.Text.Trim(), EingabeArt.AuswahlFrei, ids, Breite: 160),
            new("datum", "Datum", DateTime.Today.ToString("dd.MM.yyyy"), Breite: 110),
            new("art", "Art der Kontrolle", nurKontrolle, EingabeArt.Auswahl, [nurKontrolle, vorOrt], Breite: 260),
            new("von", "Uhrzeit / von", "", Hinweis: "z. B. 22:10", Breite: 80),
            new("bis", "bis", "", Hinweis: "nur bei „Wachkraft vor Ort“", Breite: 80),
            new("mitarbeiter", "Mitarbeiter", "", Breite: 260),
            new("kategorie", "Vorkommnis-Arten", "", EingabeArt.Mehrfach, arten, Hinweis: "mehrere möglich; nichts angekreuzt = keine Vorkommnisse", Breite: 460),
            new("text", "Vorkommnis / Text", "", EingabeArt.Mehrzeilig, Breite: 460, Zeilen: 4),
            new("wichtig", "Wichtig", "nein", EingabeArt.Auswahl, ["nein", "ja"], Breite: 80),
        ], "Der Eintrag erscheint hier und im Kunden-Wachbuch wie eine Meldung aus der App.", "Nachtragen",
        a =>
        {
            if (a["objekt"].Trim().Length == 0) return "Bitte eine Objekt-ID eingeben.";
            if (NachtragDatum(a) is null) return "Bitte Datum und Uhrzeit prüfen (z. B. 24.11.2026 und 22:10).";
            if (a["art"] == vorOrt)
            {
                if (Uhrzeit(a["bis"]) is not { } bis) return "Bitte bei „Wachkraft vor Ort“ auch die Zeit „bis“ angeben.";
                if (bis <= Uhrzeit(a["von"])) return "„bis“ muss nach „von“ liegen (über Mitternacht bitte in zwei Einträge teilen).";
            }
            return null;
        });
        if (w is null) return;

        var beginn = NachtragDatum(w)!.Value;
        var ort = w["art"] == vorOrt;
        var objekt = w["objekt"].Trim();
        var artenWahl = w["kategorie"].Split('|', StringSplitOptions.RemoveEmptyEntries);
        var kat = string.Join(", ", artenWahl);   // wie in der App: Namen mit „, “, zusätzlich „arten“ mit „|“
        var txt = w["text"].Trim();
        var zeitText = ort ? $"Wachkraft vor Ort {w["von"].Trim()}–{w["bis"].Trim()} Uhr" : $"Kontrolle {w["von"].Trim()} Uhr (ohne Wachkraft vor Ort)";
        var typ = kat.Length > 0 || txt.Length > 0 ? "vorkommnis" : "kontrolle";
        var id = $"NT{DateTime.Now:yyyyMMdd-HHmmss}_{Guid.NewGuid().ToString()[..4]}";
        var ev = new JsonObject
        {
            ["id"] = id, ["einsatz"] = "", ["typ"] = typ, ["revier"] = rev,
            ["zeit"] = new DateTimeOffset(beginn).ToString("yyyy-MM-dd'T'HH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture),
            ["objekt"] = objekt,
            ["objektName"] = S.Daten.Objekte.FirstOrDefault(o => J.Text(o, "id") == objekt) is { } ob ? J.Text(ob, "name") : "",
            ["text"] = typ == "kontrolle" ? zeitText : txt.Length > 0 ? $"({zeitText}) {txt}" : $"({zeitText})",
            ["wichtig"] = typ == "vorkommnis" && w["wichtig"] == "ja", ["kp"] = "", ["kpStandort"] = "", ["fotos"] = new JsonArray(), ["kategorie"] = kat,
            ["mitarbeiter"] = w["mitarbeiter"].Trim(), ["nachtrag"] = true, ["wachkraftVorOrt"] = ort,
            ["arten"] = string.Join("|", artenWahl), ["eingabe"] = txt,
            ["von"] = w["von"].Trim(), ["bis"] = ort ? w["bis"].Trim() : "",
        };
        try
        {
            await H.Hintergrund(() =>
            {
                var raw = Jsonhife.Serialisieren(ev);
                var pfad = Path.Combine(S.Daten.Cache, "Ereignisse", rev, id + ".json");
                Directory.CreateDirectory(Path.GetDirectoryName(pfad)!);
                dav.Schreiben($"Ereignisse/{rev}/{id}.json", System.Text.Encoding.UTF8.GetBytes(raw), "application/json", nurWennNeu: true);   // Bytes-Fassung legt fehlende Ordner an
                File.WriteAllText(pfad, raw);   // erst nach dem Hochladen, sonst bliebe ein nie gesendeter Eintrag zurück
                return 0;
            });
            if (typ == "vorkommnis" && w["wichtig"] == "ja") Abgleich.StatusSetzen(S.Daten.Status, id, ("gesichtet", JsonValue.Create(true)));
            S.Daten.StatusSpeichern();
            S.EreignisseNeuLaden();
            H.Status("Kontrolle nachgetragen");
            H.Melden(Aenderung.Ereignisse);
        }
        catch (Exception ex) when (ex is PlanerFehler or IOException or HttpRequestException or UnauthorizedAccessException)
        {
            Ui.Fehler(H.Fenster, "Nachtragen", ex.Message);
        }
    }

    private static TimeOnly? Uhrzeit(string t) =>
        TimeOnly.TryParseExact(t.Trim().Replace('.', ':'), ["H:mm", "HH:mm"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var z) ? z : null;

    private static DateTime? NachtragDatum(IReadOnlyDictionary<string, string> a)
    {
        return Uhrzeit(a["von"]) is { } z && DateOnly.TryParseExact(a["datum"].Trim(), ["d.M.yyyy", "d.M.yy", "yyyy-MM-dd"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)
            ? d.ToDateTime(z) : null;
    }

    private async Task WachbuecherBauen(List<JsonObject> ziele, int jahr, int monat)
    {
        if (H.Dav() is not { } dav || ziele.Count == 0) return;
        var label = $"{jahr}-{monat:00}";
        var lokal = Path.Combine(S.Daten.Cache, "Wachbuecher");
        var events = S.Ereignisse.ToList();
        var alle = S.Daten.Objekte.Concat(Auswertung.UnbekannteObjekte(S.Daten.Objekte, events)).ToList();   // auch Objekte, deren Einträge in dieses Wachbuch gehören
        var status = (JsonObject)S.Daten.Status.DeepClone();
        var (firma, logo) = (J.Text(S.Daten.Config, "firma"), S.Daten.LogoJpeg());
        H.Status("Erstelle Wachbücher …");
        try
        {
            var n = await H.Hintergrund(() => KundenWachbuch.Erzeugen(dav, ziele, events, status, S.Daten.Cache, jahr, monat, lokal, leereUeberspringen: ziele.Count > 1, basis: alle, firma: firma, logoJpeg: logo));
            H.Status($"{n} Wachbuch/Wachbücher für {label} erstellt und hochgeladen");
            if (n == 1 && Ui.Frage(H.Fenster, "Wachbuch", "Fertig. Jetzt öffnen?"))
                Oeffnen(Path.Combine(lokal, KundenWachbuch.SafeName(J.Text(ziele[0], "id")), $"{label}.pdf"));
        }
        catch (Exception ex) when (ex is PlanerFehler or IOException or HttpRequestException or UnauthorizedAccessException)
        {
            H.Status($"Wachbuch-Fehler: {ex.Message}");
            Ui.Fehler(H.Fenster, "Wachbuch", ex.Message);
        }
    }
}

/// <summary>Mail an den Kunden: Empfänger, Betreff, Text; „Fotos anhängen“ erzeugt den Text neu.</summary>
public sealed class MailFenster : DialogFenster
{
    private readonly TextBox _an = new() { Width = 520 }, _betreff = new() { Width = 520 };
    private readonly TextBox _text = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Width = 620, Height = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly CheckBox _fotos;

    public MailFenster(Window besitzer, string an, string betreff, int anzahlFotos, Func<bool, string> koerper) : base("Mail an Kunden")
    {
        Owner = besitzer;
        _an.Text = an;
        _betreff.Text = betreff;
        _fotos = new CheckBox { Content = $"Fotos anhängen ({anzahlFotos})", IsChecked = true, Margin = new Thickness(0, 4, 0, 0) };
        _fotos.SetResourceReference(Control.ForegroundProperty, "Wk.Text");
        void Fuellen() => _text.Text = koerper(_fotos.IsChecked == true);
        Fuellen();
        _fotos.Click += (_, _) => Fuellen();
        foreach (var (k, f) in new[] { ("An", _an), ("Betreff", _betreff) })
        {
            var z = Zeile();
            var b = Ui.Beschriftung(k);
            b.Width = 60;
            z.Children.Add(b);
            f.Margin = new Thickness(0, 0, 0, 4);
            z.Children.Add(f);
            Inhalt.Children.Add(z);
        }
        _text.Margin = new Thickness(0, 6, 0, 0);
        Inhalt.Children.Add(_text);
        Inhalt.Children.Add(_fotos);
        Inhalt.Children.Add(KnopfLeiste(Ui.Knopf("Senden", (_, _) => DialogResult = true, primaer: true), Abbrechen(this)));
    }

    public string An => _an.Text;
    public string Betreff => _betreff.Text;
    public string Text => _text.Text.Trim();
    public bool MitFotos => _fotos.IsChecked == true;
}
