using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Ereignisse;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;
using Waechterkontrolle.Leitstelle.Core.Wachbuch;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>Reiter „Archiv“: alte Monate aus der Nextcloud in einen Ordner auslagern, dort suchen, exportieren.</summary>
public sealed partial class ArchivSeite : Seite
{
    private readonly TextBox _ordner = Feld(300), _monate = Feld(50), _suche = Feld(200), _objekt = Feld(80), _von = Feld(100), _bis = Feld(100);
    private readonly CheckBox _wichtig = Haken("nur wichtig");
    private readonly DataGrid _tabelle;
    private readonly TextBox _detail = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90, MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 4, 0, 4) };
    private readonly WrapPanel _fotos = new();
    private List<Ereignis> _treffer = [];

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")] private static partial Regex Datum();

    public ArchivSeite(IHaupt haupt) : base(haupt)
    {
        var wurzel = new DockPanel();
        _ordner.IsReadOnly = true;
        _ordner.Text = S.Daten.Einstellung("archiv_dir");
        _monate.Text = S.ArchivMonate.ToString();
        _monate.LostFocus += (_, _) => MonateSpeichern();

        var oben = Umbruch(Gruppe("Archiv-Ordner", _ordner), Ui.Knopf("Wählen …", (_, _) => OrdnerWaehlen()), Gruppe("Monate in der Cloud behalten", _monate),
            Ui.Knopf("Jetzt archivieren …", (_, _) => Archivieren(false), primaer: true), Ui.Knopf("Index neu aufbauen", (_, _) => IndexNeu()));
        DockPanel.SetDock(oben, Dock.Top);
        wurzel.Children.Add(oben);

        var suche = Umbruch(Gruppe("🔍 Suche", _suche), Gruppe("Objekt-ID", _objekt), Gruppe("von (JJJJ-MM-TT)", _von), Gruppe("bis", _bis), _wichtig,
            Ui.Knopf("Suchen", (_, _) => Suchen(), primaer: true));
        DockPanel.SetDock(suche, Dock.Top);
        wurzel.Children.Add(suche);
        _suche.KeyDown += (_, e) => { if (e.Key == Key.Enter) Suchen(); };

        var knoepfe = Umbruch(Ui.Knopf("Ergebnisse als CSV exportieren …", (_, _) => Csv()), Ui.Knopf("Wachbuch (PDF) für ein Objekt …", (_, _) => WachbuchPdf()),
            Ui.Knopf("Archiv-Ordner öffnen", (_, _) => { if (_ordner.Text.Length > 0) Oeffnen(_ordner.Text); }));
        DockPanel.SetDock(knoepfe, Dock.Bottom);
        wurzel.Children.Add(knoepfe);

        var unten = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        unten.Children.Add(Ui.Beschriftung("Details"));
        unten.Children.Add(_detail);
        unten.Children.Add(_fotos);
        DockPanel.SetDock(unten, Dock.Bottom);
        wurzel.Children.Add(unten);

        var (rahmen, tabelle) = Ui.Baum([("Zeit", 125), ("Objekt", 70), ("Objektname", 170), ("Art", 170), ("Eintrag", 0), ("Mitarbeiter", 160)], "Eintrag");
        _tabelle = tabelle;
        _tabelle.SelectionChanged += (_, _) => Detail();
        wurzel.Children.Add(rahmen);
        Content = wurzel;
    }

    private void MonateSpeichern()
    {
        S.Daten.EinstellungSetzen("archiv_monate", (int.TryParse(_monate.Text.Trim(), out var n) ? Math.Max(1, n) : 3).ToString());
        _monate.Text = S.ArchivMonate.ToString();
        S.Daten.EinstellungenSpeichern();
    }

    private bool OrdnerWaehlen()
    {
        var dlg = new OpenFolderDialog { Title = "Archiv-Ordner (am besten mit Datensicherung)" };
        if (dlg.ShowDialog(H.Fenster) != true) return false;
        S.Daten.EinstellungSetzen("archiv_dir", dlg.FolderName);
        S.Daten.EinstellungenSpeichern();
        _ordner.Text = dlg.FolderName;
        return true;
    }

    private string? OrdnerOderHinweis()
    {
        var a = S.Daten.Einstellung("archiv_dir");
        if (a.Length == 0) Ui.Info(H.Fenster, "Archiv", "Bitte zuerst den Archiv-Ordner wählen.");
        return a.Length == 0 ? null : a;
    }

    private async void Suchen()
    {
        if (OrdnerOderHinweis() is not { } adir) return;
        foreach (var v in new[] { _von.Text.Trim(), _bis.Text.Trim() })
            if (v.Length > 0 && !Datum().IsMatch(v)) { Ui.Fehler(H.Fenster, "Datum", "Datum bitte als JJJJ-MM-TT eingeben, z. B. 2026-03-15."); return; }
        var (q, o, von, bis, w) = (_suche.Text, _objekt.Text, _von.Text, _bis.Text, _wichtig.IsChecked == true);
        try
        {
            _treffer = await H.Hintergrund(() => Archiv.Suchen(adir, q, o, von, bis, w));
        }
        catch (Exception e) when (e is IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            Ui.Fehler(H.Fenster, "Archiv", $"Die Suche ist fehlgeschlagen:\n{e.Message}");
            return;
        }
        _tabelle.ItemsSource = _treffer.Select(e => new Ui.Zeile([e.Ortszeit.ToString("dd.MM.yyyy HH:mm"), e.Objekt, e["objektName"], Auswertung.ArtText(e.Typ),
            Auswertung.Text(e).Replace("\n", " "), e["mitarbeiter"]], J.Haken(e.Daten, "wichtig") ? Pinsel("Wk.Alarm") : null)).ToList();
        H.Status($"Archiv: {_treffer.Count} Treffer" + (_treffer.Count >= 1000 ? " (Limit 1000 – Suche eingrenzen)" : ""));
    }

    private List<Ereignis> Auswahl() => [.. _tabelle.SelectedItems.Cast<Ui.Zeile>().Select(z => _tabelle.Items.IndexOf(z)).Where(i => i >= 0).Select(i => _treffer[i])];

    private void Detail()
    {
        _detail.Clear();
        _fotos.Children.Clear();
        if (Auswahl() is not [var e]) return;
        var gem = e["gemailt"].Length > 0 ? $"\nKunde gemailt: {e["gemailt"]}" : "";
        var pos = e["lat"].Length > 0 ? $"\nPosition: {e["lat"]}, {e["lon"]}" : "";
        var ter = e["termin"].Length > 0 ? $"\nFester Termin: {e["termin"]} {e["terminStatus"]}" : "";
        _detail.Text = $"{Auswertung.ArtText(e.Typ)} – {e.Ortszeit:dd.MM.yyyy HH:mm}\nObjekt {e.Objekt} {e["objektName"]}\nMitarbeiter: {e["mitarbeiter"]}  Fahrzeug: {e["fahrzeug"]}{ter}{pos}{gem}\n\n{Auswertung.Text(e)}";
        foreach (var fn in J.Liste(e.Daten, "fotos"))
        {
            var pfad = Auswertung.FotoPfad(S.Daten.Cache, e, fn);
            if (!File.Exists(pfad) || Vorschau(pfad) is not { } bild) continue;
            var img = new Image { Source = bild, Height = 110, Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand };
            img.MouseLeftButtonUp += (_, _) => Oeffnen(pfad);
            _fotos.Children.Add(img);
        }
    }

    private void Csv()
    {
        if (_treffer.Count == 0) { Ui.Info(H.Fenster, "Export", "Keine Suchergebnisse zum Exportieren."); return; }
        var dlg = new SaveFileDialog { DefaultExt = ".csv", Filter = "CSV|*.csv", FileName = "Archiv_Suche.csv" };
        if (dlg.ShowDialog(H.Fenster) != true) return;
        File.WriteAllText(dlg.FileName, Berichte.EreignisCsv(_treffer), new UTF8Encoding(false));
        Oeffnen(dlg.FileName);
    }

    private void WachbuchPdf()
    {
        var evs = _treffer.Where(e => e.Typ is "vorkommnis" or "kontrolle" or "kontrollpunkt").ToList();
        var oids = evs.Select(e => e.Objekt).Distinct().ToList();
        if (oids.Count != 1) { Ui.Info(H.Fenster, "Wachbuch", "Bitte Objekt-ID (und Zeitraum) eingeben und suchen – das Wachbuch gilt für ein Objekt."); return; }
        var oid = oids[0];
        var obj = S.Daten.Objekte.FirstOrDefault(o => J.Text(o, "id") == oid) ?? new JsonObject { ["id"] = oid, ["name"] = evs[0]["objektName"] };
        var von = _von.Text.Trim().Length > 0 ? _von.Text.Trim() : "Anfang";
        var bis = _bis.Text.Trim().Length > 0 ? _bis.Text.Trim() : "heute";
        var dlg = new SaveFileDialog { DefaultExt = ".pdf", Filter = "PDF|*.pdf", FileName = $"Wachbuch_{KundenWachbuch.SafeName(oid)}_Archiv.pdf" };
        if (dlg.ShowDialog(H.Fenster) != true) return;
        try
        {
            var pdf = KundenWachbuch.Pdf(obj, [.. evs.OrderBy(e => e.Zeit)], $"Archiv {von} – {bis} (intern, alle Einträge)", Auswertung.CrewMap(evs),
                (e, fn) => Auswertung.FotoPfad(S.Daten.Cache, e, fn) is var p && File.Exists(p) ? File.ReadAllBytes(p) : null, logoJpeg: S.Daten.LogoJpeg(), firma: J.Text(S.Daten.Config, "firma"));
            File.WriteAllBytes(dlg.FileName, pdf);
            Oeffnen(dlg.FileName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Ui.Fehler(H.Fenster, "Wachbuch", e.Message);
        }
    }

    private void IndexNeu()
    {
        if (OrdnerOderHinweis() is not { } adir) return;
        Ui.Info(H.Fenster, "Archiv", $"Index neu aufgebaut: {Archiv.IndexNeuAufbauen(adir)} Einträge.");
    }

    /// <summary>Monate, die älter als „Monate behalten“ sind, prüfen, ins Archiv kopieren und aus der Nextcloud löschen.</summary>
    public async void Archivieren(bool automatisch)
    {
        if (H.Dav(automatisch) is not { } dav) return;
        var keep = S.ArchivMonate;
        var todo = Archiv.MonateZumArchivieren(S.Ereignisse, DateOnly.FromDateTime(DateTime.Today), keep);
        if (todo.Count == 0)
        {
            if (!automatisch) Ui.Info(H.Fenster, "Archiv", $"Nichts zu archivieren: es gibt keine Daten, die älter als {keep} Monate sind.");
            return;
        }
        var txt = string.Join("\n", todo.Select(kv => $"{kv.Key}: {kv.Value.Count} Einträge"));
        if (S.Daten.Einstellung("archiv_dir").Length == 0)
        {
            if (!Ui.Frage(H.Fenster, "Archivieren", $"Es gibt Daten, die älter als {keep} Monate sind:\n\n{txt}\n\nDafür muss zuerst ein Archiv-Ordner gewählt werden. Jetzt wählen?") || !OrdnerWaehlen()) return;
        }
        var adir = S.Daten.Einstellung("archiv_dir");
        if (!Ui.Frage(H.Fenster, "Archivieren", $"Diese Monate ins Archiv verschieben?\n\n{txt}\n\nArchiv-Ordner: {adir}\n\nDie Daten werden geprüft und danach aus der Nextcloud gelöscht. Danach liegen sie nur noch im Archiv-Ordner – bitte diesen Ordner in die Datensicherung aufnehmen.")) return;
        if (!S.Sperren()) { Ui.Info(H.Fenster, "Archivieren", "Gerade läuft ein Abgleich – bitte in einem Moment noch einmal versuchen."); return; }   // solange archiviert wird, kein paralleler Abgleich
        var status = (JsonObject)S.Daten.Status.DeepClone();
        var cache = S.Daten.Cache;
        H.Status("Archiviere …");
        try
        {
            var res = await H.Hintergrund(() =>
            {
                EreignisSpeicher.Abholen(dav, cache);   // alles Neueste vorher holen
                var events = EreignisSpeicher.Laden(cache);
                var crew = Auswertung.CrewMap(events);
                var erg = new Dictionary<string, ArchivErgebnis>();
                foreach (var (ym, items) in Archiv.MonateZumArchivieren(events, DateOnly.FromDateTime(DateTime.Today), keep))
                    erg[ym] = Archiv.MonatArchivieren(ym, items, cache, adir, crew, status, dav, m => Dispatcher.BeginInvoke(() => H.Status("Archiviere " + m)));
                return erg;
            });
            foreach (var id in res.Values.SelectMany(r => r.Ids)) S.Daten.Status.Remove(id);
            S.Daten.StatusSpeichern();
            S.EreignisseNeuLaden();
            H.Melden(Aenderung.Ereignisse | Aenderung.Status);
            var mb = res.Values.Sum(r => r.Bytes) / 1e6;
            var fehler = res.Values.Sum(r => r.Fehler);
            var n = res.Values.Sum(r => r.Ids.Count);
            H.Status($"Archiviert: {n} Einträge");
            Ui.Info(H.Fenster, "Archivieren", $"Fertig: {n} Einträge in {res.Count} Monat(en) archiviert, {res.Values.Sum(r => r.Fotos)} Fotos ({mb:0} MB) aus der Nextcloud entfernt."
                + (fehler > 0 ? $"\n\n{fehler} Einträge konnten in der Nextcloud nicht gelöscht werden und werden beim nächsten Mal erneut versucht." : "")
                + "\n\nHinweis: Gelöschte Dateien liegen in Nextcloud noch im Papierkorb (Nextcloud → Gelöschte Dateien → alle löschen), erst danach wird Platz frei.");
        }
        catch (Exception e) when (e is PlanerFehler or IOException or HttpRequestException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            H.Status($"Archiv-Fehler: {e.Message}");
            Ui.Fehler(H.Fenster, "Archivieren", $"Archivieren abgebrochen (es wurde nichts Ungeprüftes gelöscht):\n{e.Message}");
        }
        finally
        {
            S.Freigeben();
        }
    }
}
