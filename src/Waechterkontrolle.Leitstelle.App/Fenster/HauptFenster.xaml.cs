using System.Net.Http;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Waechterkontrolle.Common.Wpf;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>
/// Das Hauptfenster: blaue Kopfzeile, Navigation links, Seite rechts, Statuszeile unten.
/// Es verwaltet nur Anzeige und Zeitgeber; die Logik steckt in <see cref="Sitzung"/>.
/// </summary>
public partial class HauptFenster : Window, IHaupt
{
    private sealed record Eintrag(string Name, string Anzeige, Func<IHaupt, Seite> Erzeuge, string? Abschnitt = null);

    private readonly List<Eintrag> _seiten;
    private readonly Dictionary<string, Seite> _erzeugt = [];
    private readonly Dictionary<string, RadioButton> _knoepfe = [];
    private readonly ContentControl _inhalt = new();
    private readonly TextBlock _status = new();
    private readonly TextBlock _syncText = new();
    private readonly Border _syncPunkt = new() { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly DispatcherTimer _syncZeitgeber = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly DispatcherTimer _tagZeitgeber = new() { Interval = TimeSpan.FromMinutes(1) };
    private DateTime _wachbuchZeit = DateTime.MinValue;
    private bool _wachbuchOffen = true, _wachbuchLaeuft;
    private string _aktuell = "";

    internal static readonly System.Windows.Media.ImageSource FensterSymbol = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Ressourcen/leitstelle.ico"));

    public HauptFenster()
    {
        InitializeComponent();
        Icon = FensterSymbol;   // Taskleiste: Symbol nicht nur aus der Exe, sondern ausdrücklich setzen
        S = Sitzung.Laden(App.DatenOrdner);
        S.EreignisseNeuLaden();

        _seiten =
        [
            new("Eingang", "Wachbuch", h => new EingangSeite(h), "Streife"),
            new("Einsätze", "Einsätze", h => new EinsaetzeSeite(h)),
            new("Kontrollpunkte", "Kontrollpunkte", h => new KontrollpunkteSeite(h)),
            new("Auswertung", "Auswertung", h => new AuswertungSeite(h)),
            new("Archiv", "Archiv", h => new ArchivSeite(h)),
            new("Objekte", "Kunden & Objekte", h => new ObjekteSeite(h), "Verwaltung"),
            new("Touren", "Touren", h => new TourenSeite(h)),
            new("Einstellungen", "Einstellungen", h => new EinstellungenSeite(h)),
        ];

        Aufbauen();
        Title = Programm.Name;
        WindowState = WindowState.Maximized;
        Loaded += (_, _) => Gestartet();
    }

    public Sitzung S { get; }
    public Window Fenster => this;

    // ------------------------------------------------------------------ Aufbau

    private void Aufbauen()
    {
        // Kopfzeile mit rotem Streifen
        var kopf = new Border { Padding = new Thickness(16, 10, 16, 10) };
        kopf.SetResourceReference(Border.BackgroundProperty, "Wk.Kopfzeile");
        var kopfInhalt = new DockPanel();
        var logo = new Image { Height = 40, Margin = new Thickness(0, 0, 12, 0), Source = new BitmapImage(new Uri("pack://application:,,,/Ressourcen/logo_96.png")) };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        DockPanel.SetDock(logo, Dock.Left);
        kopfInhalt.Children.Add(logo);

        var rechts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(rechts, Dock.Right);
        _syncText.FontSize = 12;
        _syncText.VerticalAlignment = VerticalAlignment.Center;
        _syncText.Margin = new Thickness(0, 0, 12, 0);
        _syncText.SetResourceReference(TextBlock.ForegroundProperty, "Wk.KopfzeileText");
        _syncPunkt.Background = Brushes.Gray;
        rechts.Children.Add(_syncPunkt);
        rechts.Children.Add(_syncText);
        rechts.Children.Add(Ui.KopfKnopf("Jetzt synchronisieren", (_, _) => SyncJetzt()));
        rechts.Children.Add(Ui.KopfKnopf("Hell / Dunkel", (_, _) => Design.Umschalten(Application.Current)));
        rechts.Children.Add(Ui.KopfKnopf("Verbindung …", (_, _) => VerbindungZeigen()));
        kopfInhalt.Children.Add(rechts);

        var titel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var t1 = new TextBlock { Text = Programm.Name, FontSize = 20, FontWeight = FontWeights.SemiBold };
        t1.SetResourceReference(TextBlock.ForegroundProperty, "Wk.KopfzeileText");
        var t2 = new TextBlock { Text = "Touren planen, Kontrollen auswerten", FontSize = 12, Opacity = 0.8 };
        t2.SetResourceReference(TextBlock.ForegroundProperty, "Wk.KopfzeileText");
        titel.Children.Add(t1);
        titel.Children.Add(t2);
        kopfInhalt.Children.Add(titel);
        kopf.Child = kopfInhalt;

        var streifen = new Border { Height = 3 };
        streifen.SetResourceReference(Border.BackgroundProperty, "Wk.Marke");

        var oben = new StackPanel();
        oben.Children.Add(streifen);
        oben.Children.Add(kopf);
        DockPanel.SetDock(oben, Dock.Top);
        Wurzel.Children.Add(oben);

        // Statuszeile
        var unten = new Border { Padding = new Thickness(16, 6, 16, 6), BorderThickness = new Thickness(0, 1, 0, 0) };
        unten.SetResourceReference(Border.BackgroundProperty, "Wk.Flaeche");
        unten.SetResourceReference(Border.BorderBrushProperty, "Wk.Haarlinie");
        _status.FontSize = 12;
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Wk.Text2");
        unten.Child = _status;
        DockPanel.SetDock(unten, Dock.Bottom);
        Wurzel.Children.Add(unten);

        // Navigation
        var seitenleiste = new Border();
        seitenleiste.SetResourceReference(FrameworkElement.StyleProperty, "Wk.Stil.Seitenleiste");
        var nav = new DockPanel();
        var fuss = new TextBlock { Text = $"Version {Programm.Version}", FontSize = 11, Margin = new Thickness(0, 8, 0, 12), HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.7 };
        fuss.SetResourceReference(TextBlock.ForegroundProperty, "Wk.SeitenleisteText");
        DockPanel.SetDock(fuss, Dock.Bottom);
        nav.Children.Add(fuss);
        var liste = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var e in _seiten)
        {
            if (e.Abschnitt is { } ab)
            {
                var ueb = new TextBlock { Text = ab, FontSize = 11, FontWeight = FontWeights.Medium, Margin = new Thickness(20, liste.Children.Count == 0 ? 0 : 14, 12, 4), Opacity = 0.75 };
                ueb.SetResourceReference(TextBlock.ForegroundProperty, "Wk.SeitenleisteText");
                liste.Children.Add(ueb);
            }
            var k = new RadioButton { Content = e.Anzeige, GroupName = "nav", Tag = e.Name };
            k.SetResourceReference(FrameworkElement.StyleProperty, "Wk.Stil.SeitenleisteKnopf");
            k.Checked += (_, _) => Zeigen(e.Name);
            _knoepfe[e.Name] = k;
            liste.Children.Add(k);
        }
        nav.Children.Add(new ScrollViewer { Content = liste, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        seitenleiste.Child = nav;
        DockPanel.SetDock(seitenleiste, Dock.Left);
        Wurzel.Children.Add(seitenleiste);

        _inhalt.SetResourceReference(Control.BackgroundProperty, "Wk.Hintergrund");
        // Farbband je Bereich: auf einen Blick erkennbar, wo man gerade ist
        var band = new DockPanel { Margin = new Thickness(0) };
        _bandText.FontSize = 18; _bandText.FontWeight = FontWeights.SemiBold; _bandText.VerticalAlignment = VerticalAlignment.Center;
        _bandUnter.FontSize = 12; _bandUnter.VerticalAlignment = VerticalAlignment.Center; _bandUnter.Margin = new Thickness(14, 0, 0, 0);
        var bandInhalt = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 8, 20, 8) };
        bandInhalt.Children.Add(_bandText);
        bandInhalt.Children.Add(_bandUnter);
        // ruhiges Design: Fläche in Theme-Farben, die Bereichsfarbe steht nur als Unterstrich
        _bandText.SetResourceReference(TextBlock.ForegroundProperty, "Wk.Text");
        _bandUnter.SetResourceReference(TextBlock.ForegroundProperty, "Wk.Text2");
        _band.SetResourceReference(Border.BackgroundProperty, "Wk.Flaeche");
        _band.BorderThickness = new Thickness(0, 0, 0, 3);
        _band.Child = bandInhalt;
        DockPanel.SetDock(_band, Dock.Top);
        var rechtsInhalt = new DockPanel();
        rechtsInhalt.Children.Add(_band);
        rechtsInhalt.Children.Add(_inhalt);
        Wurzel.Children.Add(rechtsInhalt);
        Wurzel.SetResourceReference(Panel.BackgroundProperty, "Wk.Hintergrund");
    }

    private void Gestartet()
    {
        SyncAnzeige(null);
        var start = S.Daten.Einstellung("url").Length == 0 ? "Einstellungen" : "Eingang";
        var args = Environment.GetCommandLineArgs();
        var wunsch = Array.IndexOf(args, "--seite") is var i and > 0 && i + 1 < args.Length ? args[i + 1] : "";   // zum Ausprobieren
        _knoepfe[_knoepfe.ContainsKey(wunsch) ? wunsch : start].IsChecked = true;
        _syncZeitgeber.Tick += (_, _) => { if (Dav(true) is not null) SyncJetzt(still: true); };
        _syncZeitgeber.Start();
        _tagZeitgeber.Tick += (_, _) => TagesAufgaben();
        _tagZeitgeber.Start();
        var erste = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        erste.Tick += (_, _) => { erste.Stop(); if (Dav(true) is not null) SyncJetzt(still: true); };
        erste.Start();
        if (S.Daten.Einstellung("url").Length == 0) VerbindungZeigen(ersterStart: true);
    }

    private void Zeigen(string name)
    {
        if (!_erzeugt.TryGetValue(name, out var s))
        {
            try
            {
                s = _seiten.First(e => e.Name == name).Erzeuge(this);
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or ArgumentException or NullReferenceException)
            {
                App.Protokolliere(e);   // eine kaputte Seite darf die anderen nicht blockieren
                s = new FehlerSeite(this, name, e);
            }
            _erzeugt[name] = s;
        }
        _aktuell = name;
        BandSetzen(name);
        _inhalt.Content = s;
        s.Aktualisieren(Aenderung.Alles);
        s.Gezeigt();
    }

    private readonly Border _band = new();
    private readonly TextBlock _bandText = new(), _bandUnter = new();

    /// <summary>Bereichsfarbe und Titel: Streife (Blau), Verwaltung (Violett), Einstellungen (Grau-Orange).</summary>
    private void BandSetzen(string name)
    {
        var (farbe, titel, unter) = name switch
        {
            "Eingang" or "Einsätze" or "Kontrollpunkte" or "Auswertung" or "Archiv" => ("#1D4ED8", name == "Eingang" ? "Wachbuch der Streife" : $"Streife – {name}", "Meldungen und Kontrollen aus der App"),
            "Objekte" or "Touren" => ("#7C3AED", name == "Objekte" ? "Verwaltung – Kunden & Objekte" : $"Verwaltung – {name}", "Stammdaten und Planung"),
            _ => ("#B45309", name, "Programm und Zugangsdaten"),
        };
        _band.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(farbe));
        _bandText.Text = titel;
        _bandUnter.Text = unter;
    }

    // ------------------------------------------------------------------ IHaupt

    public void Status(string text) => _status.Text = text;

    public Dav? Dav(bool still = false)
    {
        var d = S.NeuesDav();
        if (d is null && !still) Ui.Info(this, "Nextcloud", "Bitte zuerst unter „Einstellungen“ die Nextcloud-Zugangsdaten eintragen.");
        return d;
    }

    public Task<T> Hintergrund<T>(Func<T> arbeit) => Task.Run(arbeit);

    public void Veroeffentlichen()
    {
        var (abg, aufger) = S.Veroeffentlichen();
        if (abg > 0) Status($"{abg} Stopp(s) abgelaufener Sonderobjekte aus den Touren entfernt");
        Melden(Aenderung.Stammdaten);
        if (Dav(true) is null) return;
        if (S.Laeuft) { Status("Änderung gespeichert – wird gleich mit der Nextcloud abgeglichen …"); return; }
        SyncJetzt(still: true);
    }

    public void Melden(Aenderung was)
    {
        if ((was & (Aenderung.Ereignisse | Aenderung.Status | Aenderung.Stammdaten)) != 0) _wachbuchOffen = true;
        foreach (var s in _erzeugt.Values) s.Aktualisieren(was);
    }

    public void SeiteZeigen(string name)
    {
        if (_knoepfe.TryGetValue(name, out var k)) k.IsChecked = true;
    }

    // ------------------------------------------------------------------ Abgleich

    public async void SyncJetzt() => await SyncAsync(still: false);

    private async void SyncJetzt(bool still) => await SyncAsync(still);

    private async Task SyncAsync(bool still)
    {
        var dav = Dav(still);
        if (dav is null) return;
        var auftrag = S.Vorbereiten(dav);
        if (auftrag is null) return;
        Status("Synchronisiere …");
        SyncRohErgebnis? roh = null;
        Exception? fehler = null;
        try { roh = await Task.Run(() => S.Ausfuehren(auftrag)); }
        catch (Exception e) when (e is not OutOfMemoryException) { fehler = e; }   // alles abfangen: sonst bliebe der Abgleich bis zum Neustart gesperrt
        var m = S.Uebernehmen(auftrag, roh, fehler);
        Status(m.Zeile);
        SyncAnzeige(m.Fehler ? fehler?.Message ?? "Fehler" : null);
        var was = Aenderung.Keine;
        if (m.NeueEreignisse > 0) was |= Aenderung.Ereignisse;
        if (m.StatusGeaendert) was |= Aenderung.Status;
        if (m.StammdatenGeaendert) was |= Aenderung.Stammdaten;
        if (m.ConfigGeaendert) was |= Aenderung.Config;
        if (m.HausverboteNeu) was |= Aenderung.Hausverbote;
        if (m.BesonderheitenNeu) was |= Aenderung.Besonderheiten;
        if (was != Aenderung.Keine) Melden(was);
        if (m.StatusWarnungZeigen) Ui.Warnung(this, "Status-Abgleich", m.Warnung);
        if (m.NochmalSyncen) _ = Task.Delay(500).ContinueWith(_ => Dispatcher.Invoke(() => SyncJetzt(still: true)));
        Nachfragen(m);
    }

    private void Nachfragen(SyncMeldung m)
    {
        if (m.NeueBesonderheiten.Count > 0)
        {
            System.Media.SystemSounds.Exclamation.Play();
            var zeilen = string.Join("\n", m.NeueBesonderheiten.Take(8).Select(b =>
                $"• {J.Text(b, "objekt")} {J.Text(b, "objektName")}: {J.Text(b, "text")} (bis {J.Text(b, "bis")}, {(J.Text(b, "wer").Length > 0 ? J.Text(b, "wer") : "Streife")})"));
            if (Ui.Frage(this, "Neue Besonderheit von der Streife", $"{zeilen}\n\nBitte prüfen, ob das berechtigt ist. Jetzt ansehen?"))
            {
                SeiteZeigen("Objekte");
                if (_erzeugt.GetValueOrDefault("Objekte") is ObjekteSeite o) o.BesonderheitenOeffnen();
            }
        }
        if (m.NeueWichtige.Count > 0)
        {
            System.Media.SystemSounds.Exclamation.Play();
            var zeilen = string.Join("\n", m.NeueWichtige.Take(8).Select(e => $"Objekt {e["objekt"]}: {Kurz(e["text"], 80)}"));
            if (Ui.Frage(this, "Wichtiges Ereignis", $"{m.NeueWichtige.Count} wichtige(s) Ereignis(se):\n\n{zeilen}\n\nJetzt Mail an den Kunden vorbereiten?"))
            {
                SeiteZeigen("Eingang");
                if (_erzeugt.GetValueOrDefault("Eingang") is EingangSeite ein) ein.MailFuer(m.NeueWichtige[0]);
            }
        }
        if (m.ArchivFragen && _erzeugt.GetValueOrDefault("Archiv") is not null || m.ArchivFragen)
        {
            SeiteZeigen("Archiv");
            if (_erzeugt.GetValueOrDefault("Archiv") is ArchivSeite a) a.Archivieren(automatisch: true);
        }
    }

    private static string Kurz(string t, int n) => t.Length > n ? t[..n] : t;

    private void SyncAnzeige(string? fehler)
    {
        var ok = fehler is null;
        _syncPunkt.Background = Brushes.Transparent;
        _syncPunkt.SetResourceReference(Border.BackgroundProperty, S.Ereignisse.Count == 0 && !S.ErsterAbgleichFertig ? "Wk.TextGedimmt" : ok ? "Wk.Ok" : "Wk.Alarm");
        _syncText.Text = !S.ErsterAbgleichFertig && ok ? "Noch nicht synchronisiert"
            : ok ? $"Heute, {DateTime.Now:HH:mm} Uhr – {S.Ereignisse.Count} Ereignisse lokal" : $"Fehler ({DateTime.Now:HH:mm}): {Kurz(fehler!, 60)}";
    }

    private void VerbindungZeigen(bool ersterStart = false)
    {
        var d = new VerbindungDialog(this, S.Daten, ersterStart);
        if (d.ShowDialog() == true) { Melden(Aenderung.Config); SyncJetzt(still: true); }
    }

    // ------------------------------------------------------------------ tägliche Aufgaben (auto_tick)

    private void TagesAufgaben()
    {
        var jetzt = DateTime.Now;
        var heute = jetzt.ToString("yyyy-MM-dd");
        foreach (var s in _erzeugt.Values.OfType<ITagesAufgabe>()) s.Minute(jetzt);
        if (jetzt.Hour >= 8 && S.Daten.Einstellung("wichtig_info_last") != heute && !S.Laeuft && S.Ereignisse.Count > 0)
        {
            S.Daten.EinstellungSetzen("wichtig_info_last", heute);
            S.Daten.EinstellungenSpeichern();
            if (_erzeugt.GetValueOrDefault("Eingang") is EingangSeite e) e.Sammelinfo();
        }
        if (S.Daten.Einstellung("auto_wachbuch") is not ("1" or "true" or "True") || _wachbuchLaeuft || S.Laeuft || !S.ErsterAbgleichFertig) return;
        // einmal täglich alles, dazwischen höchstens stündlich die Wachbücher, die sich geändert haben
        var taeglich = jetzt.Hour >= 8 && S.Daten.Einstellung("auto_wachbuch_last") != heute;
        if ((jetzt - _wachbuchZeit).TotalMinutes < 60 || !taeglich && !_wachbuchOffen || Dav(true) is not { } dav) return;
        _wachbuchZeit = jetzt;
        _ = WachbuecherAutomatisch(dav, taeglich ? heute : null);
    }

    private async Task WachbuecherAutomatisch(Dav dav, string? taeglich)
    {
        _wachbuchLaeuft = true;
        _wachbuchOffen = false;
        try
        {
            var objekte = S.Daten.Objekte.ToList();
            var status = (System.Text.Json.Nodes.JsonObject)S.Daten.Status.DeepClone();
            var n = await Task.Run(() => Automatik.WachbuchLauf(dav, S.Daten, objekte, status, nurGeaenderte: taeglich is null));
            if (taeglich is not null)
            {
                S.Daten.EinstellungSetzen("auto_wachbuch_last", taeglich);
                S.Daten.EinstellungenSpeichern();
            }
            if (n > 0) Status($"Kunden-Wachbücher in der Nextcloud aktualisiert: {n} ({DateTime.Now:HH:mm} Uhr)");
        }
        catch (Exception e) when (e is IOException or HttpRequestException or PlanerFehler or InvalidOperationException or UnauthorizedAccessException)
        {
            _wachbuchOffen = true;   // in einer Stunde noch einmal
            Status($"Automatische Wachbücher: {e.Message}");
        }
        finally
        {
            _wachbuchLaeuft = false;
        }
    }
}

/// <summary>Seiten, die jede Minute etwas zu tun haben (Datensicherung, automatische Wachbücher).</summary>
public interface ITagesAufgabe
{
    void Minute(DateTime jetzt);
}

/// <summary>Ersatzseite, wenn eine Seite nicht aufgebaut werden konnte.</summary>
public sealed class FehlerSeite : Seite
{
    public FehlerSeite(IHaupt haupt, string name, Exception e) : base(haupt)
    {
        var t = Ui.Hinweis($"Die Seite „{name}“ konnte nicht geladen werden:\n{e.Message}\n\nDetails: fehler.log im Datenordner.", 700);
        Content = t;
    }
}
