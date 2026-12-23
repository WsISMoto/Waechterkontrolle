using System.Windows;
using System.Windows.Controls;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>Ein Feld des <see cref="EingabeDialog"/>.</summary>
public sealed record EingabeFeld(string Name, string Beschriftung, string Wert = "", EingabeArt Art = EingabeArt.Text,
    IReadOnlyList<string>? Optionen = null, string Hinweis = "", double Breite = 340, int Zeilen = 1, string Karte = "", Func<ReihenEditor>? Editor = null);

public enum EingabeArt
{
    Text,
    Mehrzeilig,
    Auswahl,
    AuswahlFrei,
    Haken,
    Passwort,
    /// <summary>Liste aus Zeilen mit eigenen Feldern (<see cref="ReihenEditor"/>); der Wert bleibt der bisherige Text.</summary>
    Liste,
    /// <summary>Mehrere Optionen ankreuzen; der Wert ist die Auswahl, getrennt mit „|“.</summary>
    Mehrfach,
}

/// <summary>Allgemeiner Formular-Dialog: Beschriftung links, Eingabe rechts; Ergebnis je Feldname.</summary>
public sealed class EingabeDialog : DialogFenster
{
    private readonly Dictionary<string, Func<string>> _werte = [];
    private readonly Func<IReadOnlyDictionary<string, string>, string?>? _pruefen;

    public EingabeDialog(Window besitzer, string titel, IEnumerable<EingabeFeld> felder, string hinweis = "", string okText = "Speichern",
        Func<IReadOnlyDictionary<string, string>, string?>? pruefen = null) : base(titel)
    {
        Owner = besitzer;
        _pruefen = pruefen;
        MinWidth = 460;
        if (hinweis.Length > 0)
        {
            var h = Ui.Hinweis(hinweis, 560);
            h.Margin = new Thickness(0, 0, 0, 8);
            Inhalt.Children.Add(h);
        }
        // Felder mit gleicher „Karte“ stehen zusammen auf einem Reiter (übersichtlich bei vielen Feldern)
        var karten = new Dictionary<string, Grid>();
        Grid RasterFuer(string karte)
        {
            if (karten.TryGetValue(karte, out var g)) return g;
            g = new Grid { Margin = new Thickness(4, 8, 12, 8) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "Beschriftung" });   // gleiche Beschriftungsbreite auf allen Reitern
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            return karten[karte] = g;
        }
        foreach (var f in felder)
        {
            var raster = RasterFuer(f.Karte);
            raster.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var zeile = raster.RowDefinitions.Count - 1;
            var b = Ui.Beschriftung(f.Beschriftung);
            // Oben, auf Höhe der Eingabezeile: mit Hinweis unter dem Feld würde mittig zentrierter Text vom Feld wegrutschen
            b.Margin = new Thickness(0, 13, 12, 0);
            b.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetRow(b, zeile);
            raster.Children.Add(b);
            var rechts = new StackPanel();
            FrameworkElement eingabe;
            switch (f.Art)
            {
                case EingabeArt.Mehrzeilig:
                    var m = new TextBox { Text = f.Wert, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Width = f.Breite, MinHeight = 24 * f.Zeilen, HorizontalAlignment = HorizontalAlignment.Left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 4, 0, 4) };
                    _werte[f.Name] = () => m.Text;
                    eingabe = m;
                    break;
                case EingabeArt.Liste:
                    var ed = f.Editor!();
                    ed.Text = f.Wert;
                    ed.Margin = new Thickness(0, 4, 0, 4);
                    if (ed.HatKopf) b.Margin = new Thickness(0, 35, 12, 0);   // Beschriftung auf Höhe der ersten Zeile, nicht der Spaltenköpfe
                    _werte[f.Name] = () => ed.Text;
                    eingabe = ed;
                    break;
                case EingabeArt.Mehrfach:
                    var vorher = f.Wert.Split('|', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
                    var haken = new WrapPanel { Width = f.Breite };
                    var boxen = (f.Optionen ?? []).Select(o => new CheckBox { Content = o, IsChecked = vorher.Contains(o), Margin = new Thickness(0, 2, 14, 2) }).ToList();
                    boxen.ForEach(c2 => haken.Children.Add(c2));
                    _werte[f.Name] = () => string.Join("|", boxen.Where(c2 => c2.IsChecked == true).Select(c2 => (string)c2.Content));
                    eingabe = new ScrollViewer { Content = haken, MaxHeight = 150, Width = f.Breite, HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 4, 0, 4) };
                    break;
                case EingabeArt.Auswahl:
                case EingabeArt.AuswahlFrei:
                    var c = new ComboBox { ItemsSource = f.Optionen ?? [], Width = f.Breite, IsEditable = f.Art == EingabeArt.AuswahlFrei, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 4) };
                    if (f.Art == EingabeArt.AuswahlFrei) c.Text = f.Wert; else c.SelectedItem = f.Wert;
                    _werte[f.Name] = () => c.Text;
                    eingabe = c;
                    break;
                case EingabeArt.Haken:
                    var h2 = new CheckBox { IsChecked = f.Wert is "1" or "true" or "True", VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 4) };
                    _werte[f.Name] = () => h2.IsChecked == true ? "1" : "0";
                    eingabe = h2;
                    break;
                case EingabeArt.Passwort:
                    var p = new PasswordBox { Password = f.Wert, Width = f.Breite, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 4) };
                    _werte[f.Name] = () => p.Password;
                    eingabe = p;
                    break;
                default:
                    var t = new TextBox { Text = f.Wert, Width = f.Breite, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 4) };
                    _werte[f.Name] = () => t.Text;
                    eingabe = t;
                    break;
            }
            rechts.Children.Add(eingabe);
            if (f.Hinweis.Length > 0) rechts.Children.Add(Ui.Hinweis(f.Hinweis, Math.Max(f.Breite + 60, 480)));
            Grid.SetRow(rechts, zeile);
            Grid.SetColumn(rechts, 1);
            raster.Children.Add(rechts);
        }
        var hoehe = Math.Min(560, SystemParameters.WorkArea.Height * 0.65);
        if (karten.Count == 1 && karten.ContainsKey(""))
            Inhalt.Children.Add(new ScrollViewer { Content = karten[""], MaxHeight = hoehe, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        else
        {
            // Alle Reiterseiten bleiben im Baum (die nicht gewählten nur unsichtbar): die breiteste bestimmt die Fenstergröße
            // und die Beschriftungsspalte ist auf allen Reitern gleich breit – der Dialog springt nicht mehr beim Wechsel.
            var tabs = new TabControl { Margin = new Thickness(0, 4, 0, 0) };
            var seiten = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            Grid.SetIsSharedSizeScope(seiten, true);
            var blaetter = new List<ScrollViewer>();
            foreach (var (name, g) in karten)
            {
                tabs.Items.Add(new TabItem { Header = name.Length > 0 ? name : "Allgemein" });
                var sv = new ScrollViewer { Content = g, MaxHeight = hoehe, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = blaetter.Count == 0 ? Visibility.Visible : Visibility.Hidden };
                blaetter.Add(sv);
                seiten.Children.Add(sv);
            }
            tabs.SelectionChanged += (_, e) =>
            {
                if (e.Source != tabs) return;
                for (var i = 0; i < blaetter.Count; i++) blaetter[i].Visibility = i == tabs.SelectedIndex ? Visibility.Visible : Visibility.Hidden;
            };
            tabs.SelectedIndex = 0;
            Inhalt.Children.Add(tabs);
            Inhalt.Children.Add(seiten);
        }
        _fehler = Ui.Hinweis("", 560);
        _fehler.SetResourceReference(TextBlock.ForegroundProperty, "Wk.Alarm");
        Inhalt.Children.Add(_fehler);
        Inhalt.Children.Add(KnopfLeiste(Ui.Knopf(okText, (_, _) => Ok(), primaer: true), Abbrechen(this)));
    }

    private readonly TextBlock _fehler;

    public Dictionary<string, string>? Ergebnis { get; private set; }

    private void Ok()
    {
        var w = _werte.ToDictionary(p => p.Key, p => p.Value());
        if (_pruefen?.Invoke(w) is { } fehler)
        {
            _fehler.Text = fehler;
            return;
        }
        Ergebnis = w;
        DialogResult = true;
    }

    /// <summary>Kurzform: Dialog zeigen und die Werte zurückgeben (null bei Abbruch).</summary>
    public static Dictionary<string, string>? Fragen(Window besitzer, string titel, IEnumerable<EingabeFeld> felder, string hinweis = "",
        string okText = "Speichern", Func<IReadOnlyDictionary<string, string>, string?>? pruefen = null)
    {
        var d = new EingabeDialog(besitzer, titel, felder, hinweis, okText, pruefen);
        return d.ShowDialog() == true ? d.Ergebnis : null;
    }
}
