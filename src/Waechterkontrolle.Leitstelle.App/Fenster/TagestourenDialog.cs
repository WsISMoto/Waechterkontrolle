using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Waechterkontrolle.Leitstelle.Core;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>
/// Ausgewählte Touren (Vorlagen) für einen oder mehrere Tage am Stück freigeben. Jede Tour behält ihren Namen (N1, S1 …);
/// die Streife sieht dann an diesen Tagen genau diese Touren und wählt ihre aus.
/// </summary>
public sealed class TagestourenDialog : DialogFenster
{
    private readonly List<JsonObject> _touren;
    private readonly List<DateTime> _tage;
    private readonly List<(CheckBox Haken, string Id)> _auswahl = [];
    private readonly ComboBox _von;
    private readonly ComboBox _bis;
    private readonly TextBlock _vorschau;

    public TagestourenDialog(Window besitzer, List<JsonObject> touren) : base("Touren freigeben", 620)
    {
        Owner = besitzer;
        _touren = touren;

        var hinweis = Ui.Beschriftung(
            "Haken setzen bei den Touren, die freigegeben werden sollen, und den Zeitraum wählen. " +
            "Die Streife sieht in der App an diesen Tagen nur freigegebene Touren (Nachttouren bis 12 Uhr am Folgetag). " +
            "Erneut freigeben ersetzt die Tage der Tour.");
        hinweis.TextWrapping = TextWrapping.Wrap;
        hinweis.MaxWidth = 560;
        Inhalt.Children.Add(hinweis);

        var vorlagen = Tagestouren.Vorlagen(_touren).OrderBy(t => J.Text(t, "gruppe"), StringComparer.CurrentCultureIgnoreCase).ThenBy(t => J.Text(t, "name"), StringComparer.CurrentCultureIgnoreCase).ToList();
        var gruppen = vorlagen.Select(t => J.Text(t, "gruppe")).Where(g => g.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (gruppen.Count > 0)
        {
            var gz = Zeile();
            gz.Margin = new Thickness(0, 6, 0, 0);
            gz.Children.Add(Ui.Beschriftung("Ganzen Tourensatz ankreuzen"));
            gz.Children.Add(Ui.Abstand(6));
            var gw = new ComboBox { ItemsSource = gruppen, IsReadOnly = true, Width = 190 };
            gw.SelectionChanged += (_, _) =>
            {
                if (gw.SelectedItem is not string g) return;
                foreach (var (haken, id) in _auswahl)
                    haken.IsChecked = string.Equals(J.Text(vorlagen.First(t => J.Text(t, "id") == id), "gruppe"), g, StringComparison.OrdinalIgnoreCase);
            };
            gz.Children.Add(gw);
            Inhalt.Children.Add(gz);
        }
        var liste = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var t in vorlagen)
        {
            var haken = new CheckBox
            {
                Content = $"{J.Text(t, "name")}{(J.Text(t, "gruppe") is { Length: > 0 } gr ? $" ⟨{gr}⟩" : "")}  ·  {J.Text(t, "art")}  ·  {J.Liste(t, "objekte").Count} Stopps",
                Margin = new Thickness(0, 3, 0, 3),
            };
            haken.SetResourceReference(Control.ForegroundProperty, "Wk.Text");
            haken.Checked += (_, _) => VorschauZeigen();
            haken.Unchecked += (_, _) => VorschauZeigen();
            _auswahl.Add((haken, J.Text(t, "id")));
            liste.Children.Add(haken);
        }
        if (vorlagen.Count == 0)
            liste.Children.Add(Ui.Hinweis("Keine Touren zum Freigeben vorhanden (nur Touren ohne festen Wochenplan können freigegeben werden).", 540));
        Inhalt.Children.Add(new ScrollViewer { Content = liste, MaxHeight = 240, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        var heute = DateTime.Today;
        _tage = Enumerable.Range(0, 15).Select(i => heute.AddDays(i)).ToList();
        var namen = _tage.Select((d, i) =>
            (i == 0 ? "Heute, " : i == 1 ? "Morgen, " : "") +
            $"{PlanerKonstanten.Tage[PlanerKonstanten.Wochentag(d)]} {d:dd.MM.yyyy}").ToList();

        var zeile = Zeile();
        zeile.Margin = new Thickness(0, 10, 0, 4);
        zeile.Children.Add(Ui.Beschriftung("Von"));
        zeile.Children.Add(Ui.Abstand(6));
        _von = new ComboBox { ItemsSource = namen, IsReadOnly = true, Width = 190, SelectedIndex = 0 };
        zeile.Children.Add(_von);
        zeile.Children.Add(Ui.Abstand(12));
        zeile.Children.Add(Ui.Beschriftung("bis"));
        zeile.Children.Add(Ui.Abstand(6));
        _bis = new ComboBox { ItemsSource = namen, IsReadOnly = true, Width = 190, SelectedIndex = 0 };
        zeile.Children.Add(_bis);
        _von.SelectionChanged += (_, _) => { if (_bis.SelectedIndex < _von.SelectedIndex) _bis.SelectedIndex = _von.SelectedIndex; VorschauZeigen(); };
        _bis.SelectionChanged += (_, _) => { if (_bis.SelectedIndex < _von.SelectedIndex) _von.SelectedIndex = _bis.SelectedIndex; VorschauZeigen(); };
        Inhalt.Children.Add(zeile);

        _vorschau = Ui.Hinweis("", 540);
        _vorschau.TextWrapping = TextWrapping.Wrap;
        _vorschau.Margin = new Thickness(0, 6, 0, 0);
        Inhalt.Children.Add(_vorschau);

        Inhalt.Children.Add(KnopfLeiste(Ui.Knopf("Freigeben", (_, _) => Freigeben(), primaer: true), Abbrechen(this)));
        VorschauZeigen();
    }

    /// <summary>Anzahl der freigegebenen Touren (null = abgebrochen).</summary>
    public int? Freigegeben { get; private set; }

    private List<string> Zeitraum()
    {
        var von = Math.Max(0, _von.SelectedIndex);
        var bis = Math.Max(von, _bis.SelectedIndex);
        return _tage.Skip(von).Take(bis - von + 1).Select(d => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)).ToList();
    }

    private List<string> Gewaehlt() => [.. _auswahl.Where(a => a.Haken.IsChecked == true).Select(a => a.Id)];

    private void VorschauZeigen()
    {
        if (_vorschau is null) return;
        var n = Gewaehlt().Count;
        var tage = Zeitraum();
        _vorschau.Text = n == 0
            ? "Noch keine Tour ausgewählt."
            : $"{n} Tour(en) für {tage.Count} Tag(e) ({_tage[Math.Max(0, _von.SelectedIndex)]:dd.MM.} – {_tage[Math.Max(Math.Max(0, _von.SelectedIndex), _bis.SelectedIndex)]:dd.MM.yyyy}).";
    }

    private void Freigeben()
    {
        var ids = Gewaehlt();
        if (ids.Count == 0) { Ui.Info(this, "Touren", "Bitte mindestens eine Tour ankreuzen."); return; }
        var neu = Tagestouren.FreigebenAuswahl(_touren, ids, Zeitraum());
        Tagestouren.Aufraeumen(_touren);
        Freigegeben = neu.Count;
        DialogResult = true;
    }
}
