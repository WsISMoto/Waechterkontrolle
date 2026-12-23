using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Waechterkontrolle.Leitstelle.Core;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>
/// Liste als Zeilen mit eigenen Feldern statt Text mit „;“ und „je Zeile“. <see cref="Text"/> behält das bisherige
/// Zeilenformat – Speichern, Abgleich mit der App und die vorhandenen Prüfungen bleiben dadurch unverändert.
/// Enter in einer Zeile fügt darunter eine neue ein.
/// </summary>
public abstract class ReihenEditor : StackPanel
{
    private sealed record Reihe(Grid Raster, Func<string?> Wert);

    private const double AktionBreite = 34;
    private readonly StackPanel _reihen = new();
    private readonly List<Reihe> _liste = [];
    private readonly double[] _breiten;
    private readonly string _neuText;
    private readonly bool _verschieben;

    /// <summary>Hat die Liste eine Kopfzeile mit Spaltentiteln?</summary>
    public bool HatKopf { get; }

    /// <param name="titel">Spaltenköpfe (leer = ohne Kopfzeile)</param>
    /// <param name="breiten">Breite je Spalte; 0 = füllt den Rest</param>
    /// <param name="neuText">Beschriftung des Knopfs unter der Liste</param>
    protected ReihenEditor(string[] titel, double[] breiten, string neuText, bool verschieben = false)
    {
        _breiten = breiten;
        _neuText = neuText;
        _verschieben = verschieben;
        HatKopf = titel.Length > 0;
        if (titel.Length > 0)
        {
            var kopf = Raster();
            for (var i = 0; i < titel.Length; i++)
            {
                var t = Ui.Hinweis(titel[i]);
                Grid.SetColumn(t, i);
                kopf.Children.Add(t);
            }
            Children.Add(kopf);
        }
        Children.Add(_reihen);
        var neu = Ui.Knopf("＋ " + _neuText, (_, _) => Einfuegen(_liste.Count, "", fokus: true));
        neu.HorizontalAlignment = HorizontalAlignment.Left;
        neu.Margin = new Thickness(0, 6, 0, 0);
        Children.Add(neu);
    }

    /// <summary>Zeilen im bisherigen Textformat (leere Einträge werden übersprungen).</summary>
    public string Text
    {
        get => string.Join("\n", _liste.Select(r => r.Wert()).Where(s => !string.IsNullOrWhiteSpace(s)));
        set
        {
            _reihen.Children.Clear();
            _liste.Clear();
            foreach (var z in (value ?? "").Split('\n').Select(z => z.TrimEnd('\r')).Where(z => z.Trim().Length > 0)) Einfuegen(_liste.Count, z, fokus: false);
        }
    }

    /// <summary>Eine Zeile aufbauen: Felder (je Spalte eins) und die Funktion, die sie wieder in eine Textzeile verwandelt (null = leer, überspringen).</summary>
    protected abstract (FrameworkElement[] Teile, Func<string?> Wert) NeueReihe(string zeile);

    /// <summary>Semikolons gehören zum Zeilenformat und dürfen nicht in Namen und Texten stehen.</summary>
    protected static string Frei(string s) => s.Replace(';', ',').Replace('\n', ' ').Replace('\r', ' ').Trim();

    protected static TextBox Feld(string text, string hinweis = "")
    {
        var t = new TextBox { Text = text, VerticalAlignment = VerticalAlignment.Center };
        if (hinweis.Length > 0) t.ToolTip = hinweis;
        return t;
    }

    private Grid Raster()
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        foreach (var b in _breiten)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = b > 0 ? new GridLength(b) : new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AktionBreite * (_verschieben ? 3 : 1) + 4) });
        return g;
    }

    private void Einfuegen(int stelle, string zeile, bool fokus)
    {
        var (teile, wert) = NeueReihe(zeile);
        var g = Raster();
        for (var i = 0; i < teile.Length; i++)
        {
            teile[i].VerticalAlignment = VerticalAlignment.Center;
            teile[i].Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(teile[i], i);
            g.Children.Add(teile[i]);
        }
        var reihe = new Reihe(g, wert);
        var aktionen = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        if (_verschieben)
        {
            aktionen.Children.Add(Ui.Knopf("↑", (_, _) => Verschieben(reihe, -1), breite: AktionBreite));
            aktionen.Children.Add(Ui.Knopf("↓", (_, _) => Verschieben(reihe, 1), breite: AktionBreite));
        }
        var weg = Ui.Knopf("×", (_, _) => { _liste.Remove(reihe); _reihen.Children.Remove(g); }, breite: AktionBreite);
        weg.ToolTip = "Entfernen";
        aktionen.Children.Add(weg);
        Grid.SetColumn(aktionen, _breiten.Length);
        g.Children.Add(aktionen);
        g.PreviewKeyDown += (_, e) =>
        {
            // Enter im Textfeld: darunter eine neue Zeile (nicht in aufgeklappten Auswahllisten)
            if (e.Key != Key.Enter || e.OriginalSource is not TextBox || Keyboard.Modifiers != ModifierKeys.None) return;
            Einfuegen(_liste.IndexOf(reihe) + 1, "", fokus: true);
            e.Handled = true;
        };
        _liste.Insert(stelle, reihe);
        _reihen.Children.Insert(stelle, g);
        if (fokus) g.Dispatcher.BeginInvoke(() => g.Children.OfType<TextBox>().FirstOrDefault()?.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void Verschieben(Reihe r, int d)
    {
        var i = _liste.IndexOf(r);
        var j = i + d;
        if (i < 0 || j < 0 || j >= _liste.Count) return;
        _liste.RemoveAt(i);
        _liste.Insert(j, r);
        _reihen.Children.RemoveAt(i);
        _reihen.Children.Insert(j, r.Raster);
    }

    /// <summary>Zeile von „Feld; Feld; …“ in Teile zerlegen (mindestens <paramref name="mindestens"/> Stück, fehlende leer).</summary>
    protected static string[] Teile(string zeile, int mindestens)
    {
        var t = zeile.Split(';').Select(x => x.Trim()).ToList();
        while (t.Count < mindestens) t.Add("");
        return [.. t];
    }
}

/// <summary>Wochentage als Kästchen. Keiner oder alle angekreuzt = täglich (leerer Text).</summary>
public sealed class TageWaehler : StackPanel
{
    private readonly CheckBox[] _tage;

    public TageWaehler(IEnumerable<string> gewaehlt)
    {
        Orientation = Orientation.Horizontal;
        var an = gewaehlt.ToHashSet();
        _tage = [.. PlanerKonstanten.Tage.Select(t => new CheckBox { Content = t, IsChecked = an.Contains(t), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Kein Tag angekreuzt = täglich" })];
        foreach (var c in _tage) Children.Add(c);
    }

    /// <summary>„Mo,Di,Fr“ – leer bei „täglich“.</summary>
    public string Wert
    {
        get
        {
            var n = _tage.Where(c => c.IsChecked == true).Select(c => (string)c.Content).ToList();
            return n.Count == _tage.Length ? "" : string.Join(",", n);
        }
    }
}

/// <summary>Kontrollpunkte eines Objekts: ID, Name, Standort und Pflicht je Zeile (Format „KP-ID; Name; Standort; Pflicht“).</summary>
public sealed class KontrollpunkteEditor : ReihenEditor
{
    private static readonly string[] Pflicht = ["keine", "alle", "1", "2", "3"];

    public KontrollpunkteEditor() : base(["ID", "Name", "Standort", "Pflicht bei Kontrolle Nr.", "Nur an Tagen (leer = täglich)"], [90, 170, 170, 130, 0], "Kontrollpunkt hinzufügen") { }

    protected override (FrameworkElement[], Func<string?>) NeueReihe(string zeile)
    {
        var t = Teile(zeile, 5);
        var id = Feld(t[0], "leer = wird automatisch vergeben");
        var name = Feld(t[1]);
        var standort = Feld(t[2], "leer = wie der Name");
        // frei tippbar, z. B. „1,3“ = bei der 1. und 3. Kontrolle
        var pflicht = new ComboBox { ItemsSource = Pflicht, IsEditable = true, Text = t[3].Length > 0 ? t[3] : "keine", ToolTip = "keine · alle · oder Nummern wie 1,3" };
        var tage = new TageWaehler(t[4].Length > 0 ? Tagesplan.ParseTermine("00:00; " + t[4])[0].Tage : []);
        return ([id, name, standort, pflicht, tage], () =>
        {
            var n = Frei(name.Text);
            if (n.Length == 0 && Frei(id.Text).Length == 0) return null;
            var p = Frei(pflicht.Text).ToLowerInvariant();
            var pf = p is "" or "keine" ? "" : p;
            return $"{Frei(id.Text)}; {n}; {(Frei(standort.Text) is { Length: > 0 } s ? s : n)}" + (pf.Length > 0 || tage.Wert.Length > 0 ? $"; {pf}" : "") + (tage.Wert.Length > 0 ? $"; {tage.Wert}" : "");
        });
    }
}

/// <summary>Feste Kontrollzeiten: Uhrzeit und Tage je Zeile (Format „22:00; Mo,Di“).</summary>
public sealed class KontrollzeitenEditor : ReihenEditor
{
    public KontrollzeitenEditor() : base(["Uhrzeit (HH:MM)", "Tage"], [110, 0], "Kontrollzeit hinzufügen") { }

    protected override (FrameworkElement[], Func<string?>) NeueReihe(string zeile)
    {
        var t = Teile(zeile, 2);
        var zeit = Feld(t[0]);
        zeit.Width = 80;
        zeit.HorizontalAlignment = HorizontalAlignment.Left;
        var tage = new TageWaehler(t[1].Length > 0 ? Tagesplan.ParseTermine("00:00; " + t[1])[0].Tage : []);
        return ([zeit, tage], () => Frei(zeit.Text) is { Length: > 0 } z ? z + (tage.Wert.Length > 0 ? "; " + tage.Wert : "") : null);
    }
}

/// <summary>Zeitfenster „Wachkraft vor Ort“: von, bis und Tage je Zeile (Format „18:00-22:00; Mo-Fr“).</summary>
public sealed class ZeitfensterEditor : ReihenEditor
{
    public ZeitfensterEditor() : base(["von (HH:MM)", "bis (HH:MM)", "Tage"], [100, 100, 0], "Zeitfenster hinzufügen") { }

    protected override (FrameworkElement[], Func<string?>) NeueReihe(string zeile)
    {
        var t = Teile(zeile, 2);
        var zeiten = t[0].Split(['-', '–'], 2).Select(x => x.Trim()).ToList();
        while (zeiten.Count < 2) zeiten.Add("");
        var von = Feld(zeiten[0]);
        var bis = Feld(zeiten[1]);
        von.Width = bis.Width = 80;
        von.HorizontalAlignment = bis.HorizontalAlignment = HorizontalAlignment.Left;
        var tage = new TageWaehler(t[1].Length > 0 ? Tagesplan.ParseTermine("00:00; " + t[1])[0].Tage : []);
        // unvollständige Eingabe („18:00-“) geht unverändert weiter, damit die Prüfung des Dialogs sie meldet
        return ([von, bis, tage], () => Frei(von.Text).Length + Frei(bis.Text).Length == 0 ? null : $"{Frei(von.Text)}-{Frei(bis.Text)}" + (tage.Wert.Length > 0 ? "; " + tage.Wert : ""));
    }
}

/// <summary>Einfache Liste (Mitarbeiter, Fahrzeuge, Textvorschläge): ein Eintrag je Zeile.</summary>
public sealed class ListenEditor : ReihenEditor
{
    public ListenEditor(string neuText, double breite = 360) : base([], [breite], neuText) { }

    protected override (FrameworkElement[], Func<string?>) NeueReihe(string zeile)
    {
        var f = Feld(zeile.Trim());
        // ein Eintrag ist eine Zeile: Zeilenumbrüche aus eingefügtem Text werden zu Leerzeichen
        return ([f], () => f.Text.Replace('\n', ' ').Replace('\r', ' ').Trim() is { Length: > 0 } s ? s : null);
    }
}

/// <summary>Stopps einer Tour: ID, Objektname (nur Anzeige), „verschließen“ und „aufschließen“. Text = „1201!, 1001+, 1002“.</summary>
public sealed class StoppsEditor : ReihenEditor
{
    private readonly Func<string, string> _name;

    public StoppsEditor(Func<string, string> objektName) : base(["ID", "Objekt", "verschließen", "aufschließen"], [90, 240, 110, 110], "Stopp hinzufügen", verschieben: true)
    {
        _name = objektName;
    }

    /// <summary>Mehrere IDs auf einmal anhängen (z. B. aus einer Liste kopiert, getrennt durch Komma oder Zeilenumbruch).</summary>
    public void Anhaengen(IEnumerable<string> eintraege)
    {
        var alt = Text;
        Text = string.Join("\n", (alt.Length > 0 ? [alt] : Enumerable.Empty<string>()).Concat(eintraege.Where(e => e.Trim().Length > 0)));
    }

    protected override (FrameworkElement[], Func<string?>) NeueReihe(string zeile)
    {
        var (id0, zu0, auf0) = Marken.Split(zeile.Trim());
        var id = Feld(id0);
        var name = Ui.Hinweis("");
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        void Anzeigen() => name.Text = id.Text.Trim().Length > 0 ? _name(id.Text.Trim()) is { Length: > 0 } n ? n : "(unbekannte ID)" : "";
        id.TextChanged += (_, _) => Anzeigen();
        Anzeigen();
        var zu = new CheckBox { IsChecked = zu0, ToolTip = "diese Tour verschließt das Objekt an diesem Stopp" };
        var auf = new CheckBox { IsChecked = auf0, ToolTip = "diese Tour schließt das Objekt an diesem Stopp auf" };
        return ([id, name, zu, auf], () => Frei(id.Text) is { Length: > 0 } i ? Marken.Mit(i, zu.IsChecked == true, auf.IsChecked == true) : null);
    }
}
