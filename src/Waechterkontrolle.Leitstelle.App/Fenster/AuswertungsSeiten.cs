using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Ereignisse;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>Reiter „Einsätze“: alle Fahrten der Streifen, darunter der Ablauf des gewählten Einsatzes.</summary>
public sealed class EinsaetzeSeite : Seite
{
    private readonly DataGrid _tabelle;
    private readonly TextBox _ablauf = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinHeight = 150, AcceptsReturn = true };
    private List<EinsatzZeile> _zeilen = [];

    public EinsaetzeSeite(IHaupt haupt) : base(haupt)
    {
        var raster = new Grid();
        raster.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        raster.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
        raster.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        raster.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
        raster.Children.Add(Ui.Titel("Einsätze der Fahrer"));
        var (rahmen, tabelle) = Ui.Baum([("Tour", 200), ("Fahrer", 140), ("Beifahrer", 140), ("Fahrzeug", 120), ("Funk (F|B)", 80), ("Bodycam (F|B)", 100), ("Datum", 90), ("Ende", 70), ("Objekte", 70)], "Tour", mehrfachAuswahl: false);
        _tabelle = tabelle;
        _tabelle.SelectionChanged += (_, _) => Ablauf();
        Grid.SetRow(rahmen, 1);
        raster.Children.Add(rahmen);
        var b = Ui.Beschriftung("Ablauf des gewählten Einsatzes");
        b.Margin = new Thickness(0, 12, 0, 4);
        Grid.SetRow(b, 2);
        raster.Children.Add(b);
        Grid.SetRow(_ablauf, 3);
        raster.Children.Add(_ablauf);
        Content = raster;
    }

    public override void Aktualisieren(Aenderung was)
    {
        if ((was & (Aenderung.Ereignisse | Aenderung.Status)) == 0) return;
        _zeilen = Auswertung.Einsaetze(S.Ereignisse);
        _tabelle.ItemsSource = _zeilen.Select(r => new Ui.Zeile([r.Tour, r.Fahrer, r.Beifahrer, r.Fahrzeug, r.Funk, r.Bodycam,
            r.Start.LocalDateTime.ToString("dd.MM.yyyy"), r.Ende is { } e ? e.LocalDateTime.ToString("HH:mm") : "läuft", r.Objekte.ToString()])).ToList();
    }

    private void Ablauf()
    {
        _ablauf.Clear();
        if (_tabelle.SelectedIndex < 0 || _tabelle.SelectedIndex >= _zeilen.Count) return;
        _ablauf.Text = string.Join("\n", _zeilen[_tabelle.SelectedIndex].Ereignisse.OrderBy(e => e.Zeit).Select(e =>
            $"{e.Ortszeit:HH:mm}  {Auswertung.ArtText(e.Typ)}  {e.Objekt}  {Auswertung.Text(e)}{(J.Haken(e.Daten, "wichtig") ? "  [WICHTIG]" : "")}"));
    }
}

/// <summary>Reiter „Kontrollpunkte“: wann wurde welcher QR-Punkt zuletzt geprüft.</summary>
public sealed class KontrollpunkteSeite : Seite
{
    private readonly DataGrid _tabelle;
    private readonly TextBox _tage = Feld(50, "30");
    private readonly CheckBox _nurOffen = Haken("Nur nicht geprüfte zeigen");
    private readonly TextBlock _summe = Ui.Hinweis("", 600);

    public KontrollpunkteSeite(IHaupt haupt) : base(haupt)
    {
        var wurzel = new DockPanel();
        _nurOffen.Click += (_, _) => Neu();
        var leiste = Leiste(Ui.Beschriftung("Zeitraum (Tage)"), _tage, Ui.Knopf("Aktualisieren", (_, _) => Neu()), _nurOffen, _summe);
        DockPanel.SetDock(leiste, Dock.Top);
        wurzel.Children.Add(leiste);
        var (rahmen, tabelle) = Ui.Baum([("Status", 110), ("Objekt", 70), ("Objektname", 200), ("Kontrollpunkt", 160), ("Standort", 170), ("Soll-Tage", 90), ("Zuletzt geprüft", 130), ("Von", 170), ("Scans im Zeitraum", 70)], "Objektname");
        _tabelle = tabelle;
        rahmen.Margin = new Thickness(0, 8, 0, 0);
        wurzel.Children.Add(rahmen);
        Content = wurzel;
    }

    public override void Aktualisieren(Aenderung was)
    {
        if ((was & (Aenderung.Ereignisse | Aenderung.Stammdaten)) != 0) Neu();
    }

    private void Neu()
    {
        var tage = int.TryParse(_tage.Text, out var t) ? t : 30;
        var crew = Auswertung.CrewMap(S.Ereignisse);
        var soll = S.Daten.Objekte.SelectMany(o => J.ObjektListe(o["kontrollpunkte"]).Select(kp => (Key: (J.Text(o, "id"), J.Text(kp, "id")), Tage: J.Text(kp, "tage"))))
            .ToDictionary(x => x.Key, x => x.Tage);
        var alle = Auswertung.KpUebersicht(S.Daten.Objekte, S.Ereignisse, tage);
        var offen = alle.Count(r => r.Anzahl == 0);
        _summe.Text = $"{alle.Count - offen} von {alle.Count} geprüft · {offen} offen";
        // Nicht geprüfte zuerst, danach nach Objekt – so steht das Wichtige oben
        _tabelle.ItemsSource = alle.Where(r => !_nurOffen.IsChecked.GetValueOrDefault() || r.Anzahl == 0)
            .OrderBy(r => r.Anzahl == 0 ? 0 : 1).ThenBy(r => r.Objekt, StringComparer.Ordinal).Select(r => new Ui.Zeile(
            [r.Anzahl == 0 ? "✗ nicht geprüft" : "✓ geprüft", r.Objekt, r.ObjektName, r.KpName.Length > 0 ? r.KpName : r.KpId, r.Standort,
             soll.GetValueOrDefault((r.Objekt, r.KpId), "") is { Length: > 0 } st ? st : "täglich",
             r.Letzter is { } l ? l.Ortszeit.ToString("dd.MM.yyyy HH:mm") : "",
             r.Letzter is { } l2 ? crew.GetValueOrDefault(l2.Einsatz, "") : "", r.Anzahl.ToString()],
            r.Anzahl == 0 ? Pinsel("Wk.Warnung") : null)).ToList();
    }
}

/// <summary>Reiter „Auswertung“: Wochenauswertung (Mo–So) und Zeiten am Objekt / Fahrt.</summary>
public sealed class AuswertungSeite : Seite
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private readonly TextBox _montag = Feld(95);
    private readonly TextBlock _info = Ui.Hinweis("", 1000);
    private readonly Dictionary<string, DataGrid> _tabellen = [];
    private Wochenergebnis? _ergebnis;

    // Zeiten
    private readonly TextBox _von = Feld(95), _bis = Feld(95);
    private readonly ComboBox _fahrzeug = new() { Width = 150, IsEditable = true }, _fahrer = new() { Width = 150, IsEditable = true }, _objekt = new() { Width = 150, IsEditable = true };
    private readonly DataGrid _summe, _besuche;
    private List<Besuch> _liste = [];

    public AuswertungSeite(IHaupt haupt) : base(haupt)
    {
        var heute = DateTime.Today;
        _montag.Text = heute.AddDays(-((int)heute.DayOfWeek + 6) % 7 - 7).ToString("dd.MM.yyyy", De);
        _von.Text = heute.AddDays(-30).ToString("dd.MM.yyyy", De);
        _bis.Text = heute.ToString("dd.MM.yyyy", De);

        var wurzel = new DockPanel();
        var leiste = Umbruch(Ui.Knopf("◀ Vorwoche", (_, _) => Verschieben(-7)), Ui.Beschriftung("Woche ab Montag"), _montag,
            Ui.Knopf("Nächste Woche ▶", (_, _) => Verschieben(7)), Ui.Knopf("Auswerten", (_, _) => Auswerten(), primaer: true), Ui.Knopf("Als PDF speichern …", (_, _) => Pdf()));
        DockPanel.SetDock(leiste, Dock.Top);
        wurzel.Children.Add(leiste);
        DockPanel.SetDock(_info, Dock.Top);
        wurzel.Children.Add(_info);

        var reiter = new TabControl { Margin = new Thickness(0, 8, 0, 0) };
        void Blatt(string key, string titel, (string, double)[] spalten, string stretch)
        {
            var (r, t) = Ui.Baum(spalten, stretch);
            _tabellen[key] = t;
            reiter.Items.Add(new TabItem { Header = titel, Content = r });
        }
        Blatt("mitarbeiter", "Zusammenfassung je Fahrer", [("Fahrer", 150), ("Kontrollen", 80), ("Stopps geplant", 100), ("durchgeführt", 90), ("nicht durchgeführt", 135), ("verpasst", 80), ("QR gescannt", 90), ("Pflicht-QR fehlt", 100), ("Alarmfahrten", 90)], "Fahrer");
        Blatt("je", "Scans je Kontrolle", [("Datum", 90), ("Tour", 150), ("Mitarbeiter", 150), ("Objekt", 70), ("Name", 170), ("Kontrolle", 90), ("Stand", 150), ("KP", 90), ("Bezeichnung", 170), ("Gescannt um", 110)], "Bezeichnung");
        Blatt("verpasst", "Verpasste Kontrollen", [("Datum", 90), ("Tour", 200), ("Mitarbeiter", 200), ("Objekt", 80), ("Name", 240), ("Fehlende Kontrollen", 60)], "Name");
        Blatt("nicht", "Nicht durchgeführt (Grund)", [("Datum", 90), ("Tour", 160), ("Mitarbeiter", 160), ("Objekt", 80), ("Name", 200), ("Grund", 320)], "Grund");
        Blatt("kp", "Pflicht-QR nicht gescannt", [("Datum", 90), ("Tour", 150), ("Mitarbeiter", 150), ("Objekt", 70), ("Name", 170), ("KP", 90), ("Bezeichnung", 170), ("Kontrolle Nr.", 90)], "Name");
        Blatt("alarm", "Alarmfahrten", [("Datum", 90), ("Mitarbeiter", 180), ("Objekt", 70), ("Name", 180), ("Ablauf", 450)], "Ablauf");
        Blatt("termine", "Feste Zeiten verpasst", [("Datum", 90), ("Tour", 160), ("Mitarbeiter", 160), ("Objekt", 80), ("Hinweis", 400)], "Hinweis");
        reiter.Items.Add(new TabItem { Header = "Zeiten am Objekt / Fahrt", Content = ZeitenAufbauen(out _summe, out _besuche) });
        wurzel.Children.Add(reiter);
        Content = wurzel;
    }

    private UIElement ZeitenAufbauen(out DataGrid summe, out DataGrid besuche)
    {
        var wurzel = new DockPanel { Margin = new Thickness(4) };
        var leiste = Umbruch(Gruppe("Von", _von), Gruppe("bis", _bis), Gruppe("Fahrzeug", _fahrzeug), Gruppe("Fahrer", _fahrer), Gruppe("Objekt", _objekt),
            Ui.Knopf("Auswerten", (_, _) => ZeitenAuswerten(), primaer: true), Ui.Knopf("Als Excel speichern …", (_, _) => Excel()));
        DockPanel.SetDock(leiste, Dock.Top);
        wurzel.Children.Add(leiste);
        var h = Ui.Hinweis("Zeit am Objekt = erster Eintrag bis „Fertig – Objekt abgeschlossen“ (ältere App-Versionen ohne „Fertig“-Meldung: bis zum letzten Eintrag, „geschätzt“). Fahrt = vom „Fertig“ des vorigen Objekts bis zum ersten Eintrag am nächsten.", 1000);
        DockPanel.SetDock(h, Dock.Top);
        wurzel.Children.Add(h);
        var raster = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        raster.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        raster.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
        var (r1, t1) = Ui.Baum(Berichte.ZeitSummeKopf.Zip([130.0, 220, 70, 120, 110, 70, 100]).Select(p => (p.First, p.Second)), "Gruppe");
        var (r2, t2) = Ui.Baum(Berichte.ZeitKopf.Zip([85.0, 90, 140, 140, 70, 180, 60, 60, 100, 75, 110]).Select(p => (p.First, p.Second)), "Name");
        r2.Margin = new Thickness(0, 8, 0, 0);
        Grid.SetRow(r2, 1);
        raster.Children.Add(r1);
        raster.Children.Add(r2);
        wurzel.Children.Add(raster);
        summe = t1;
        besuche = t2;
        return wurzel;
    }

    public override void Aktualisieren(Aenderung was)
    {
        if ((was & (Aenderung.Ereignisse | Aenderung.Stammdaten)) != 0 && _ergebnis is not null)
        {
            Auswerten();
            ZeitenListenFuellen();
        }
    }

    public override void Gezeigt()
    {
        if (_ergebnis is null) Auswerten();
        ZeitenListenFuellen();   // Auswahllisten schon vor dem ersten „Auswerten“ füllen
    }

    /// <summary>Fahrzeug, Fahrer und Objekt zur Auswahl aus den vorhandenen Ereignissen; getippter Text bleibt erhalten.</summary>
    private void ZeitenListenFuellen()
    {
        var alle = Zeiten.Berechnen(S.Ereignisse);
        Fuellen(_fahrzeug, alle.Select(b => b.Fahrzeug));
        Fuellen(_fahrer, alle.Select(b => b.Fahrer).Concat(alle.Select(b => b.Beifahrer)));
        Fuellen(_objekt, alle.Select(b => b.Objekt));
    }

    private static void Fuellen(ComboBox c, IEnumerable<string> werte)
    {
        var alt = c.Text;
        c.ItemsSource = new[] { "" }.Concat(werte.Where(w => w.Length > 0).Distinct().Order(StringComparer.CurrentCulture)).ToList();
        c.Text = alt;
    }

    private static bool Datum(string s, out DateOnly d) => DateOnly.TryParseExact(s.Trim(), "dd.MM.yyyy", De, DateTimeStyles.None, out d);

    private DateOnly? Montag()
    {
        if (!Datum(_montag.Text, out var d)) { Ui.Fehler(H.Fenster, "Auswertung", "Bitte das Datum als TT.MM.JJJJ eingeben."); return null; }
        return d.AddDays(-(((int)d.DayOfWeek + 6) % 7));
    }

    private void Verschieben(int tage)
    {
        var d = Datum(_montag.Text, out var x) ? x : DateOnly.FromDateTime(DateTime.Today);
        _montag.Text = d.AddDays(tage).ToString("dd.MM.yyyy", De);
        Auswerten();
    }

    private void Auswerten()
    {
        if (Montag() is not { } mon) return;
        _montag.Text = mon.ToString("dd.MM.yyyy", De);
        var r = _ergebnis = Auswertung.Woche(S.Daten.Objekte, S.Ereignisse, mon);
        var rot = Pinsel("Wk.Alarm");
        _tabellen["mitarbeiter"].ItemsSource = r.Mitarbeiter.Select(p => new Ui.Zeile(
            [p.Key, p.Value.Einsaetze.ToString(), p.Value.Geplant.ToString(), p.Value.Erledigt.ToString(), p.Value.Nicht.ToString(), p.Value.Verpasst.ToString(), p.Value.Scans.ToString(), p.Value.KpFehlt.ToString(), p.Value.Alarm.ToString()],
            p.Value.Verpasst > 0 || p.Value.KpFehlt > 0 ? rot : null)).ToList();
        _tabellen["je"].ItemsSource = r.Kontrollen.Select(x => new Ui.Zeile(
            [x.Tag, x.Tour, x.Crew, x.Objekt, x.Name, x.Geplant >= x.Nr ? $"{x.Nr}. von {x.Geplant}" : $"{x.Nr}.", x.Stand, x.Kp, x.KpName, x.Gescannt],
            x.Fehlt ? rot : null)).ToList();
        _tabellen["verpasst"].ItemsSource = r.Verpasst.Select(x => new Ui.Zeile([x.Tag, x.Tour, x.Crew, x.Objekt, x.Name, x.Fehlt.ToString()], rot)).ToList();
        _tabellen["nicht"].ItemsSource = r.NichtDurchgefuehrt.Select(x => new Ui.Zeile([x.Tag, x.Tour, x.Crew, x.Objekt, x.Name, x.Text])).ToList();
        _tabellen["kp"].ItemsSource = r.KpFehlt.Select(x => new Ui.Zeile([x.Tag, x.Tour, x.Crew, x.Objekt, x.Name, x.Kp, x.KpName, x.Besuch.ToString()], rot)).ToList();
        _tabellen["alarm"].ItemsSource = r.Alarmfahrten.Select(x => new Ui.Zeile([x.Tag, x.Crew, x.Objekt, x.Name, x.Text])).ToList();
        _tabellen["termine"].ItemsSource = r.Termine.Select(x => new Ui.Zeile([x.Tag, x.Tour, x.Crew, x.Objekt, x.Text])).ToList();
        _info.Text = $"{mon:dd.MM.yyyy} – {mon.AddDays(6):dd.MM.yyyy}:  {r.Verpasst.Count} verpasste Kontrollen,  {r.NichtDurchgefuehrt.Count} nicht durchgeführt (mit Grund),  {r.KpFehlt.Count}× Pflicht-QR nicht gescannt,  {r.Alarmfahrten.Count} Alarmfahrten";
    }

    private void Pdf()
    {
        if (Montag() is not { } mon) return;
        Auswerten();
        var dlg = new SaveFileDialog { DefaultExt = ".pdf", Filter = "PDF|*.pdf", FileName = $"Wochenauswertung_{mon:yyyy-MM-dd}.pdf" };
        if (dlg.ShowDialog(H.Fenster) != true) return;
        try
        {
            Berichte.WochePdf(_ergebnis!, mon, dlg.FileName);
            Oeffnen(dlg.FileName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Ui.Fehler(H.Fenster, "Auswertung", $"PDF konnte nicht gespeichert werden:\n{e.Message}");
        }
    }

    private bool ZeitenAuswerten()
    {
        if (!Datum(_von.Text, out var von) && _von.Text.Trim().Length > 0 || !Datum(_bis.Text, out var bis) && _bis.Text.Trim().Length > 0)
        {
            Ui.Fehler(H.Fenster, "Zeiten", "Bitte das Datum als TT.MM.JJJJ eingeben.");
            return false;
        }
        var alle = Zeiten.Berechnen(S.Ereignisse);
        ZeitenListenFuellen();
        _liste = Zeiten.Filtern(alle, _von.Text.Trim().Length > 0 ? von : null, _bis.Text.Trim().Length > 0 ? bis : null, _fahrzeug.Text.Trim(), _fahrer.Text.Trim(), _objekt.Text.Trim());
        _summe.ItemsSource = Zeiten.Zusammenfassen(_liste).Select(s => new Ui.Zeile(
            [s.Art, s.Gruppe, s.Besuche.ToString(), s.MinutenSchnitt.ToString("0.#", De), s.Geschaetzt.ToString(), s.Fahrten.ToString(), s.FahrtSchnitt?.ToString("0.#", De) ?? ""])).ToList();
        var grau = Pinsel("Wk.TextGedimmt");
        _besuche.ItemsSource = Enumerable.Reverse(_liste).Select(b => new Ui.Zeile([.. Berichte.ZeitZeile(b).Select(v => Convert.ToString(v, De) ?? "")], b.Geschaetzt ? grau : null)).ToList();
        H.Status($"Zeiten: {_liste.Count} Besuche ausgewertet");
        return true;
    }

    private void Excel()
    {
        if (!ZeitenAuswerten()) return;
        if (_liste.Count == 0) { Ui.Info(H.Fenster, "Zeiten", "Im gewählten Zeitraum gibt es keine Besuche."); return; }
        var dlg = new SaveFileDialog { DefaultExt = ".xlsx", Filter = "Excel|*.xlsx", FileName = $"Zeiten_{DateTime.Today:yyyy-MM-dd}.xlsx" };
        if (dlg.ShowDialog(H.Fenster) != true) return;
        try
        {
            Berichte.ZeitenXlsx(_liste, dlg.FileName);
            Oeffnen(dlg.FileName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Ui.Fehler(H.Fenster, "Zeiten", $"Excel-Datei konnte nicht gespeichert werden:\n{e.Message}");
        }
    }
}
