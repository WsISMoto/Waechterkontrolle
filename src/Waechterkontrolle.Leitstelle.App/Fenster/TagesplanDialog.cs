using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Waechterkontrolle.Leitstelle.Core;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>
/// Tagesplan eines Objekts als Tabelle in Worten: Neu / Ändern / Löschen / Reihenfolge.
/// Ergebnis = Liste der Einträge oder null (abgebrochen).
/// </summary>
public sealed partial class TagesplanDialog : DialogFenster
{
    private readonly List<JsonObject> _plan;
    private readonly DataGrid _tabelle;

    public TagesplanDialog(Window besitzer, string titel, List<JsonObject> plan) : base(titel, 860)
    {
        Owner = besitzer;
        _plan = plan.Select(e => (JsonObject)e.DeepClone()).ToList();

        var hinweis = Ui.Beschriftung(
            "Was ist an diesem Objekt wann zu tun? Doppelklick auf eine Zeile = ändern.\n" +
            "Wer ver- oder aufschließt, legen Sie in der Tour fest (🔒 / 🔓 am Stopp).");
        Inhalt.Children.Add(hinweis);

        var (rahmen, tabelle) = Ui.Baum(
        [
            ("Was", 110), ("Wie oft", 110), ("Wann", 170), ("Uhrzeit", 110), ("Zeitraum", 150), ("Hinweis", 0),
        ], "text", mehrfachAuswahl: false);
        _tabelle = tabelle;
        _tabelle.Height = 10 * 26 + 30;
        _tabelle.Margin = new Thickness(0, 6, 0, 0);
        Inhalt.Children.Add(rahmen);
        _tabelle.MouseDoubleClick += (_, _) => Aendern();

        var leiste = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        leiste.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        leiste.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var links = new StackPanel { Orientation = Orientation.Horizontal };
        links.Children.Add(Ui.Knopf("+ Neu …", (_, _) => Neu()));
        foreach (var (text, klick) in new (string, Action)[]
                 {
                     ("Ändern …", Aendern),
                     ("Löschen", Loeschen),
                     ("↑", () => Schieben(-1)),
                     ("↓", () => Schieben(1)),
                 })
        {
            var k = Ui.Knopf(text, (_, _) => klick());
            k.Margin = new Thickness(4, 0, 0, 0);
            links.Children.Add(k);
        }
        leiste.Children.Add(links);
        var rechts = new StackPanel { Orientation = Orientation.Horizontal };
        Grid.SetColumn(rechts, 1);
        rechts.Children.Add(Abbrechen(this));
        var ok = Ui.Knopf("OK", (_, _) =>
        {
            Ergebnis = _plan;
            DialogResult = true;
        }, primaer: true, breite: 100);
        ok.Margin = new Thickness(8, 0, 0, 0);
        rechts.Children.Add(ok);
        leiste.Children.Add(rechts);
        Inhalt.Children.Add(leiste);

        Zeigen();
    }

    /// <summary>Bearbeiteter Tagesplan (null = abgebrochen).</summary>
    public List<JsonObject>? Ergebnis { get; private set; }

    private void Zeigen(int? auswahl = null)
    {
        _tabelle.Items.Clear();
        for (var i = 0; i < _plan.Count; i++)
        {
            var (was, oft, wann, zeit, raum, text) = Tagesplan.Beschreibung(_plan[i]);
            _tabelle.Items.Add(new Ui.Zeile([was, oft, wann, zeit, raum, text], null, i.ToString()));
        }
        if (auswahl is int a && a >= 0 && a < _plan.Count)
        {
            var zeile = _tabelle.Items.Cast<Ui.Zeile>().FirstOrDefault(z => z.Schluessel == a.ToString());
            if (zeile is not null)
            {
                _tabelle.SelectedItem = zeile;
                _tabelle.ScrollIntoView(zeile);
            }
        }
    }

    private int? Index()
    {
        var z = _tabelle.SelectedItem as Ui.Zeile;
        return z?.Schluessel is { } s && int.TryParse(s, out var i) ? i : null;
    }

    private void Neu()
    {
        var dlg = new PlanEintragDialog(this);
        if (Ui.Zeigen(dlg, this) != true || dlg.Ergebnis is null) return;
        _plan.Add(dlg.Ergebnis);
        Zeigen(_plan.Count - 1);
    }

    private void Aendern()
    {
        var i = Index();
        if (i is null) return;
        var dlg = new PlanEintragDialog(this, _plan[i.Value]);
        if (Ui.Zeigen(dlg, this) != true || dlg.Ergebnis is null) return;
        _plan[i.Value] = dlg.Ergebnis;
        Zeigen(i);
    }

    private void Loeschen()
    {
        var i = Index();
        if (i is null) return;
        _plan.RemoveAt(i.Value);
        Zeigen(Math.Min(i.Value, _plan.Count - 1));
    }

    private void Schieben(int d)
    {
        var i = Index();
        if (i is null || i.Value + d < 0 || i.Value + d >= _plan.Count) return;
        (_plan[i.Value], _plan[i.Value + d]) = (_plan[i.Value + d], _plan[i.Value]);
        Zeigen(i.Value + d);
    }
}

/// <summary>Ein Tagesplan-Eintrag: Was, wie oft, an welchen Tagen (oder Datum), Uhrzeit, Zeitraum, Hinweis.</summary>
public sealed partial class PlanEintragDialog : DialogFenster
{
    [GeneratedRegex(@"\d{1,2}:\d{2}")]
    private static partial Regex UhrzeitMuster();

    private string _art;
    private readonly TextBox _anzahl;
    private readonly TextBox _max;
    private readonly string _je;
    private readonly string _modus;
    private readonly Dictionary<string, CheckBox> _tage = [];
    private readonly CheckBox _feiertag;
    private readonly TextBox _datum;
    private readonly TextBox _zeit;
    private readonly TextBox _bis;
    private readonly string _saison;
    private readonly Dictionary<int, CheckBox> _monate = [];
    private readonly TextBox _text;
    private readonly StackPanel _oftBereich;

    public PlanEintragDialog(Window besitzer, JsonObject? eintrag = null) : base("Tagesplan-Eintrag", 640)
    {
        Owner = besitzer;
        var e = eintrag;
        _art = J.Text(e, "art") is { Length: > 0 } a ? a : "K";
        _je = J.Text(e, "je") == "Woche" ? "Woche" : "Tag";
        _modus = J.Text(e, "datum").Length > 0 ? "datum" : "tage";
        _saison = J.Text(e, "saison");

        // Was ist zu tun?
        Inhalt.Children.Add(Ueberschrift("Was ist zu tun?"));
        var artWahl = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 6) };
        foreach (var (k, text) in Tagesplan.Arten)
        {
            var r = new RadioButton
            {
                Content = text, GroupName = "art", IsChecked = k == _art,
                Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            r.SetResourceReference(Control.ForegroundProperty, "Wk.Text");
            r.Checked += (_, _) =>
            {
                _art = k;
                OftSichtbar();
            };
            artWahl.Children.Add(r);
        }
        Inhalt.Children.Add(artWahl);

        // Wie oft?
        Inhalt.Children.Add(Ueberschrift("Wie oft?"));
        _oftBereich = new StackPanel { Margin = new Thickness(0, 2, 0, 6) };
        var oftZeile = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _anzahl = new TextBox { Text = J.Zahl(e, "anzahl", 1).ToString(), Width = 44, Padding = new Thickness(3, 2, 3, 2) };
        oftZeile.Children.Add(_anzahl);
        oftZeile.Children.Add(Ui.Beschriftung("  bis höchstens"));
        _max = new TextBox
        {
            Text = J.Zahl(e, "max", 0) is var mx && mx != 0 ? mx.ToString() : "",
            Width = 44, Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(6, 0, 0, 0),
        };
        oftZeile.Children.Add(_max);
        oftZeile.Children.Add(Ui.Beschriftung(" (leer = genau)  Mal"));
        foreach (var (wert, text) in new[] { ("Tag", "am Tag"), ("Woche", "pro Woche") })
        {
            var r = new RadioButton
            {
                Content = text, GroupName = "je", IsChecked = _je == wert,
                Margin = new Thickness(12, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            r.SetResourceReference(Control.ForegroundProperty, "Wk.Text");
            var wahl = wert;
            r.Checked += (_, _) => _jeWahl = wahl;
            oftZeile.Children.Add(r);
        }
        _oftBereich.Children.Add(oftZeile);
        Inhalt.Children.Add(_oftBereich);

        // Wann?
        Inhalt.Children.Add(Ueberschrift("Wann?"));
        var wannBereich = new Grid { Margin = new Thickness(0, 2, 0, 6) };
        wannBereich.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        wannBereich.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < 5; i++) wannBereich.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var modusTage = new RadioButton
        {
            Content = "an diesen Wochentagen:", GroupName = "modus", IsChecked = _modus == "tage",
            VerticalAlignment = VerticalAlignment.Center,
        };
        modusTage.SetResourceReference(Control.ForegroundProperty, "Wk.Text");
        modusTage.Checked += (_, _) => _modusWahl = "tage";
        wannBereich.Children.Add(modusTage);

        var tageLeiste = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 0) };
        Grid.SetColumn(tageLeiste, 1);
        var vorhandeneTage = J.Liste(e, "tage");
        if (vorhandeneTage.Count == 0 && _modus != "datum") vorhandeneTage = PlanerKonstanten.Tage.ToList();
        foreach (var t in PlanerKonstanten.Tage)
        {
            var haken = new CheckBox
            {
                Content = t, IsChecked = vorhandeneTage.Contains(t), Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            haken.SetResourceReference(Control.ForegroundProperty, "Wk.Text");
            haken.Checked += (_, _) => _modusWahl = "tage";
            haken.Unchecked += (_, _) => _modusWahl = "tage";
            _tage[t] = haken;
            tageLeiste.Children.Add(haken);
        }
        wannBereich.Children.Add(tageLeiste);

        var schnell = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
        Grid.SetColumn(schnell, 1);
        Grid.SetRow(schnell, 1);
        foreach (var (text, auswahl) in new (string, string[])[]
                 {
                     ("täglich", PlanerKonstanten.Tage),
                     ("Mo–Fr", PlanerKonstanten.Tage[..5]),
                     ("Sa + So", PlanerKonstanten.Tage[5..]),
                     ("keine", []),
                 })
        {
            var k = Ui.Knopf(text, (_, _) =>
            {
                modusTage.IsChecked = true;
                _modusWahl = "tage";
                foreach (var (t, haken) in _tage) haken.IsChecked = auswahl.Contains(t);
            });
            k.Margin = new Thickness(0, 0, 4, 0);
            schnell.Children.Add(k);
        }
        wannBereich.Children.Add(schnell);

        _feiertag = new CheckBox
        {
            Content = "auch an Feiertagen", IsChecked = J.Haken(e, "feiertag"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _feiertag.SetResourceReference(Control.ForegroundProperty, "Wk.Text");
        Grid.SetColumn(_feiertag, 1);
        Grid.SetRow(_feiertag, 2);
        wannBereich.Children.Add(_feiertag);

        var modusDatum = new RadioButton
        {
            Content = "nur an einem Tag (Sonderauftrag):", GroupName = "modus", IsChecked = _modus == "datum",
            Margin = new Thickness(0, 6, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        modusDatum.SetResourceReference(Control.ForegroundProperty, "Wk.Text");
        modusDatum.Checked += (_, _) => _modusWahl = "datum";
        Grid.SetRow(modusDatum, 3);
        wannBereich.Children.Add(modusDatum);

        var datumText = J.Text(e, "datum");
        _datum = new TextBox
        {
            Text = datumText.Length > 0 ? Tagesplan.DatumText(datumText) : "",
            Width = 100, Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(0, 6, 0, 0),
        };
        _datum.GotFocus += (_, _) =>
        {
            modusDatum.IsChecked = true;
            _modusWahl = "datum";
        };
        Grid.SetColumn(_datum, 1);
        Grid.SetRow(_datum, 3);
        _datum.HorizontalAlignment = HorizontalAlignment.Left;
        wannBereich.Children.Add(_datum);

        var datumHinweis = Ui.Hinweis("TT.MM.JJJJ");
        Grid.SetColumn(datumHinweis, 1);
        Grid.SetRow(datumHinweis, 4);
        wannBereich.Children.Add(datumHinweis);
        Inhalt.Children.Add(wannBereich);

        // Uhrzeit
        Inhalt.Children.Add(Ueberschrift("Uhrzeit (freiwillig)"));
        var zeitZeile = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 6), VerticalAlignment = VerticalAlignment.Center };
        _zeit = new TextBox { Text = J.Text(e, "zeit"), Width = 60, Padding = new Thickness(3, 2, 3, 2) };
        zeitZeile.Children.Add(_zeit);
        zeitZeile.Children.Add(Ui.Beschriftung(" bis "));
        _bis = new TextBox { Text = J.Text(e, "bis"), Width = 60, Padding = new Thickness(3, 2, 3, 2) };
        zeitZeile.Children.Add(_bis);
        zeitZeile.Children.Add(Ui.Beschriftung("  (HH:MM, „bis“ z. B. bei Wachkraft)"));
        Inhalt.Children.Add(zeitZeile);

        // Zeitraum
        Inhalt.Children.Add(Ueberschrift("Zeitraum"));
        var saisonLeiste = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 4) };
        foreach (var (wert, text) in new[] { ("", "ganzjährig"), ("sommer", "nur Sommerzeit"), ("winter", "nur Winterzeit") })
        {
            var r = new RadioButton
            {
                Content = text, GroupName = "saison", IsChecked = _saison == wert,
                Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            r.SetResourceReference(Control.ForegroundProperty, "Wk.Text");
            var wahl = wert;
            r.Checked += (_, _) => _saisonWahl = wahl;
            saisonLeiste.Children.Add(r);
        }
        Inhalt.Children.Add(saisonLeiste);

        Inhalt.Children.Add(Ui.Beschriftung("in diesen Monaten:"));
        var monatsRaster = new Grid { Margin = new Thickness(0, 2, 0, 6) };
        for (var c = 0; c < 6; c++) monatsRaster.ColumnDefinitions.Add(new ColumnDefinition());
        monatsRaster.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        monatsRaster.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var vorhandeneMonate = J.Zahlen(e, "monate");
        if (vorhandeneMonate.Count == 0) vorhandeneMonate = Enumerable.Range(1, 12).ToList();
        for (var m = 1; m <= 12; m++)
        {
            var haken = new CheckBox
            {
                Content = PlanerKonstanten.Monate[m - 1], IsChecked = vorhandeneMonate.Contains(m),
                VerticalAlignment = VerticalAlignment.Center,
            };
            haken.SetResourceReference(Control.ForegroundProperty, "Wk.Text");
            Grid.SetRow(haken, (m - 1) / 6);
            Grid.SetColumn(haken, (m - 1) % 6);
            _monate[m] = haken;
            monatsRaster.Children.Add(haken);
        }
        Inhalt.Children.Add(monatsRaster);

        // Hinweis
        Inhalt.Children.Add(Ueberschrift("Hinweis für den Fahrer"));
        _text = new TextBox { Text = J.Text(e, "text"), Width = 400, Padding = new Thickness(3, 3, 3, 3), Margin = new Thickness(0, 2, 0, 0) };
        Inhalt.Children.Add(_text);

        var uebernehmen = Ui.Knopf("Übernehmen", (_, _) => Uebernehmen(), primaer: true, breite: 110);
        Inhalt.Children.Add(KnopfLeiste(uebernehmen, Abbrechen(this)));

        OftSichtbar();
    }

    private string _modusWahl
    {
        get => _modusFeld;
        set => _modusFeld = value;
    }

    private string _modusFeld = "";

    private string _jeWahl
    {
        get => _jeFeld;
        set => _jeFeld = value;
    }

    private string _jeFeld = "";

    private string _saisonWahl
    {
        get => _saisonFeld;
        set => _saisonFeld = value;
    }

    private string _saisonFeld = "";

    /// <summary>„Wie oft“ ist für Kontrollen gedacht; bei zu/auf/W bleibt es bei einmal.</summary>
    private void OftSichtbar() => _oftBereich.IsEnabled = _art == "K";

    private void Uebernehmen()
    {
        if (_jeWahl.Length == 0) _jeWahl = _je;
        if (_modusWahl.Length == 0) _modusWahl = _modus;
        if (_saisonWahl.Length == 0) _saisonWahl = _saison;

        var e = new JsonObject { ["art"] = _art, ["anzahl"] = 1 };
        if (_art == "K")
        {
            if (!int.TryParse(_anzahl.Text.Trim(), out var anzahl) || anzahl < 1) anzahl = 1;
            e["anzahl"] = Math.Max(1, anzahl);
            if (int.TryParse(_max.Text.Trim(), out var mx) && mx > anzahl) e["max"] = mx;
            if (_jeWahl == "Woche") e["je"] = "Woche";
        }

        if (_modusWahl == "datum")
        {
            try
            {
                var d = Tagesplan.Datum(_datum.Text);
                if (d is null)
                {
                    Ui.Fehler(this, "Tagesplan", "Bitte das Datum eintragen (TT.MM.JJJJ).");
                    return;
                }
                e["datum"] = d.Value.ToString("yyyy-MM-dd");
            }
            catch (FormatException ex)
            {
                Ui.Fehler(this, "Tagesplan", ex.Message);
                return;
            }
        }
        else
        {
            var tage = PlanerKonstanten.Tage.Where(t => _tage[t].IsChecked == true).ToList();
            if (tage.Count == 0)
            {
                Ui.Fehler(this, "Tagesplan", "Bitte mindestens einen Wochentag ankreuzen (oder ein Datum wählen).");
                return;
            }
            e["tage"] = new JsonArray(tage.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
        }

        if (_feiertag.IsChecked == true) e["feiertag"] = true;

        foreach (var (name, feld) in new[] { ("zeit", _zeit), ("bis", _bis) })
        {
            var wert = feld.Text.Trim();
            if (wert.Length == 0) continue;
            if (!UhrzeitMuster().IsMatch(wert) || int.Parse(wert.Split(':')[0]) > 23 || int.Parse(wert.Split(':')[1]) > 59)
            {
                Ui.Fehler(this, "Tagesplan", $"Uhrzeit bitte als HH:MM eintragen (nicht „{wert}“).");
                return;
            }
            var teile = wert.Split(':');
            e[name] = $"{int.Parse(teile[0]):00}:{teile[1]}";
        }
        if (J.Text(e, "bis").Length > 0 && J.Text(e, "zeit").Length == 0)
        {
            Ui.Fehler(this, "Tagesplan", "Bei „bis“ bitte auch die Anfangszeit eintragen.");
            return;
        }

        if (_saisonWahl.Length > 0) e["saison"] = _saisonWahl;

        var monate = Enumerable.Range(1, 12).Where(m => _monate[m].IsChecked == true).ToList();
        if (monate.Count == 0)
        {
            Ui.Fehler(this, "Tagesplan", "Bitte mindestens einen Monat ankreuzen.");
            return;
        }
        if (monate.Count < 12)
            e["monate"] = new JsonArray(monate.Select(m => (JsonNode?)JsonValue.Create(m)).ToArray());

        if (_text.Text.Trim().Length > 0) e["text"] = _text.Text.Trim();

        Ergebnis = e;
        DialogResult = true;
    }

    private static TextBlock Ueberschrift(string text)
    {
        var t = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 2) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Wk.Text");
        return t;
    }

    /// <summary>Fertiger Eintrag (null = abgebrochen).</summary>
    public JsonObject? Ergebnis { get; private set; }
}
