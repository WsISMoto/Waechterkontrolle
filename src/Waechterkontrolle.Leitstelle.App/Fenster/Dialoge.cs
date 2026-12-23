using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>Gemeinsames Gerüst der Dialoge: Design, Größe nach Inhalt, mittig über dem Hauptfenster.</summary>
public abstract class DialogFenster : Window
{
    protected readonly StackPanel Inhalt = new();

    protected DialogFenster(string titel, double breite = double.NaN)
    {
        Title = titel;
        Icon = HauptFenster.FensterSymbol;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.CanResize;
        // nie größer als der Bildschirm: breite Tabellen scrollen selbst, statt das Fenster über beide Monitore zu ziehen
        MaxWidth = SystemParameters.WorkArea.Width * 0.92;
        MaxHeight = SystemParameters.WorkArea.Height * 0.92;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        SetResourceReference(BackgroundProperty, "Wk.Hintergrund");
        if (!double.IsNaN(breite))
        {
            Width = breite;
            SizeToContent = SizeToContent.Height;
        }

        var rahmen = new Border { Padding = new Thickness(14) };
        rahmen.Child = Inhalt;
        // hohe Dialoge (z. B. Wachbuch-Eintrag, Tagesplan-Eintrag) bei 1366x768 scrollen statt unten Knöpfe abzuschneiden
        Content = new ScrollViewer { Content = rahmen, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
    }

    /// <summary>Zeile mit Beschriftung und Eingabe.</summary>
    protected static StackPanel Zeile() => new()
    {
        Orientation = Orientation.Horizontal,
        Margin = new Thickness(0, 4, 0, 0),
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>Fußleiste: „Abbrechen“ rechts, davor der Hauptknopf.</summary>
    protected static StackPanel KnopfLeiste(Button haupt, Button? weitere = null)
    {
        var leiste = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
        };
        if (weitere is not null) leiste.Children.Add(weitere);
        haupt.Margin = new Thickness(8, 0, 0, 0);
        leiste.Children.Add(haupt);
        return leiste;
    }

    protected static Button Abbrechen(Window dlg) =>
        Ui.Knopf("Abbrechen", (_, _) => dlg.Close());
}

/// <summary>„Objekt-IDs der Tour“ – Stopps als Zeilen: ID, Objektname, verschließen/aufschließen; Reihenfolge = Fahrreihenfolge.</summary>
public sealed class IdsDialog : DialogFenster
{
    private readonly StoppsEditor _stopps;

    public IdsDialog(Window besitzer, string vorhanden, Func<string, string> objektName) : base("Objekt-IDs der Tour", 760)
    {
        Owner = besitzer;
        Inhalt.Children.Add(Ui.Hinweis("Reihenfolge = Fahrreihenfolge (mit ↑ ↓ ändern). Ein Objekt mehrfach eintragen = mehrfach anfahren. " +
            "„verschließen“ / „aufschließen“ legen fest, an welchem Stopp die Tour das Objekt abschließt bzw. aufschließt.", 700));
        _stopps = new StoppsEditor(objektName) { Margin = new Thickness(0, 8, 0, 0) };
        _stopps.Text = vorhanden.Replace(',', '\n');
        Inhalt.Children.Add(new ScrollViewer { Content = _stopps, MaxHeight = Math.Min(420, SystemParameters.WorkArea.Height * 0.5), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });

        var einfuegen = Ui.Knopf("Mehrere IDs einfügen …", (_, _) => Einfuegen());
        einfuegen.HorizontalAlignment = HorizontalAlignment.Left;
        einfuegen.Margin = new Thickness(0, 6, 0, 0);
        Inhalt.Children.Add(einfuegen);

        var uebernehmen = Ui.Knopf("Übernehmen", (_, _) =>
        {
            Text = string.Join(", ", _stopps.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            DialogResult = true;
        }, primaer: true);
        Inhalt.Children.Add(KnopfLeiste(uebernehmen, Abbrechen(this)));
    }

    /// <summary>Eine kopierte Liste (Komma, Semikolon oder Zeilenumbruch) hinten anhängen.</summary>
    private void Einfuegen()
    {
        var r = EingabeDialog.Fragen(this, "IDs einfügen", [new("ids", "IDs", "", EingabeArt.Mehrzeilig, Breite: 420, Zeilen: 6)],
            "Zum Beispiel aus einer Liste kopiert: IDs getrennt durch Komma oder je Zeile. Sie werden unten angehängt.", "Anhängen");
        if (r is null) return;
        _stopps.Anhaengen(r["ids"].Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>Eingetragener Text (null = abgebrochen).</summary>
    public string? Text { get; private set; }
}

/// <summary>Meldung oder Rückfrage im Design (ersetzt MessageBox). Antwort = Wert des Knopfs, null = geschlossen.</summary>
public sealed class MeldungDialog : DialogFenster
{
    public MeldungDialog(string titel, string text, params (string Text, bool? Wert, bool Primaer)[] knoepfe) : base(titel, 460)
    {
        var t = Ui.Beschriftung(text);
        t.TextWrapping = TextWrapping.Wrap;
        Inhalt.Children.Add(t);

        var leiste = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0),
        };
        Button? haupt = null;
        foreach (var (k, wert, primaer) in knoepfe)
        {
            var b = Ui.Knopf(k, (_, _) =>
            {
                Antwort = wert;
                DialogResult = true;
            }, primaer);
            b.Margin = new Thickness(8, 0, 0, 0);
            b.MinWidth = 88;
            if (primaer)
            {
                b.IsDefault = true;   // Enter = Hauptknopf
                haupt = b;
            }
            leiste.Children.Add(b);
        }
        Inhalt.Children.Add(leiste);
        Loaded += (_, _) => haupt?.Focus();
    }

    public bool? Antwort { get; private set; }
}
