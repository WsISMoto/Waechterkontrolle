using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>Bausteine der Oberfläche: Listen, Knöpfe, Meldungen.</summary>
public static class Ui
{
    /// <summary>Zeile der Tabelle: Werte, Vordergrundfarbe (ok/warn/err) und der Schlüssel (ID bzw. Nummer).</summary>
    public sealed class Zeile(string[] werte, Brush? vordergrund = null, string? schluessel = null)
    {
        public string[] Werte { get; } = werte;
        public Brush? Vordergrund { get; } = vordergrund;
        public bool HatFarbe => Vordergrund is not null;
        public string? Schluessel { get; } = schluessel;
    }

    /// <summary>Farbe für „ok“ (grün), „warn“ (orange), „err“ (rot).</summary>
    public static Brush Status(string art) =>
        (Brush)Application.Current.Resources[art switch
        {
            "ok" => "Wk.Ok",
            "warn" => "Wk.Warnung",
            _ => "Wk.Alarm",
        }];

    /// <summary>
    /// Tabelle mit Laufbalken (wie ttk.Treeview mit Kopfzeile): reine Textspalten, nicht sortierbar,
    /// Zeilenhöhe 26, Kopf fett. Breite 0 = Spalte füllt den Rest.
    /// </summary>
    public static (Grid Rahmen, DataGrid Tabelle) Baum(IEnumerable<(string Kopf, double Breite)> spalten,
        string stretch, bool mehrfachAuswahl = true)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var tabelle = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            CanUserReorderColumns = false,
            CanUserResizeRows = false,
            CanUserSortColumns = false,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            SelectionMode = mehrfachAuswahl ? DataGridSelectionMode.Extended : DataGridSelectionMode.Single,
            SelectionUnit = DataGridSelectionUnit.FullRow,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            MinRowHeight = 30,   // höher, wenn die Textspalte umbricht
            BorderThickness = new Thickness(1),
            EnableRowVirtualization = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Visible,   // immer sichtbar
        };
        tabelle.SetResourceReference(Control.BackgroundProperty, "Wk.Flaeche");
        tabelle.SetResourceReference(DataGrid.RowBackgroundProperty, "Wk.Flaeche");
        tabelle.SetResourceReference(Control.ForegroundProperty, "Wk.Text");
        tabelle.SetResourceReference(Control.BorderBrushProperty, "Wk.Haarlinie");
        tabelle.SetResourceReference(DataGrid.HorizontalGridLinesBrushProperty, "Wk.Haarlinie");

        var kopf = new Style(typeof(DataGridColumnHeader));
        kopf.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("Wk.Flaeche")));
        kopf.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("Wk.TextGedimmt")));
        kopf.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
        kopf.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.Medium));
        kopf.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 6, 8, 6)));
        kopf.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Left));
        kopf.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("Wk.Haarlinie")));
        kopf.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
        tabelle.ColumnHeaderStyle = kopf;

        var zeile = new Style(typeof(DataGridRow));
        zeile.Setters.Add(new Setter(Control.FontSizeProperty, 13.0));
        // ohne eigene Farbe die Textfarbe des Designs – eine Bindung auf null machte den Text unsichtbar
        zeile.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("Wk.Text")));
        var farbig = new DataTrigger { Binding = new Binding(nameof(Zeile.HatFarbe)), Value = true };
        farbig.Setters.Add(new Setter(Control.ForegroundProperty, new Binding(nameof(Zeile.Vordergrund))));
        zeile.Triggers.Add(farbig);
        tabelle.RowStyle = zeile;

        // markierte Zeile ruhig hervorheben (Fläche „erhöht“) statt Windows-Blau
        var zelle = new Style(typeof(DataGridCell));
        zelle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        zelle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 4, 8, 4)));
        zelle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        var markiert = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
        markiert.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("Wk.FlaecheHover")));
        markiert.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("Wk.Text")));
        markiert.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("Wk.FlaecheHover")));
        zelle.Triggers.Add(markiert);
        tabelle.CellStyle = zelle;

        var umbruch = new Style(typeof(TextBlock));   // lange Texte brechen um statt abgeschnitten zu werden
        umbruch.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
        umbruch.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(8, 4, 8, 4)));   // Zellen-Padding greift in WPF nicht
        var dehnen = -1;
        foreach (var (k, b) in spalten)
        {
            if (k == stretch) dehnen = tabelle.Columns.Count;
            tabelle.Columns.Add(new DataGridTextColumn
            {
                Header = k,
                Binding = new Binding("Werte[" + tabelle.Columns.Count + "]"),
                Width = DataGridLength.Auto,
                ElementStyle = umbruch,
            });
        }
        tabelle.EnableColumnVirtualization = false;
        tabelle.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;   // Laufbalken, wenn es nicht passt

        // Optimale Breite aus allen Zeilen (nicht nur den sichtbaren), passend zur Tabellenbreite
        var geplant = false;
        void Anpassen()
        {
            geplant = false;
            if (!tabelle.IsLoaded || tabelle.ActualWidth <= 0 || tabelle.Columns.Count == 0) return;
            var dpi = VisualTreeHelper.GetDpi(tabelle).PixelsPerDip;
            var normal = new Typeface(tabelle.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var fett = new Typeface(tabelle.FontFamily, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
            double Text(string t, Typeface f, double groesse) => new FormattedText(t, CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, f, groesse, Brushes.Black, dpi).WidthIncludingTrailingWhitespace + 22;   // Innenabstand

            var natur = tabelle.Columns.Select(c => Text(c.Header?.ToString() ?? "", fett, 12)).ToArray();
            foreach (var z in tabelle.Items.OfType<Zeile>())
                for (var i = 0; i < natur.Length && i < z.Werte.Length; i++)
                    natur[i] = Math.Max(natur[i], Text(z.Werte[i] ?? "", normal, 13));

            var breiten = Core.Spalten.Breiten(natur, tabelle.ActualWidth - SystemParameters.VerticalScrollBarWidth - 4, dehnen);
            for (var i = 0; i < breiten.Length; i++) tabelle.Columns[i].Width = new DataGridLength(breiten[i]);
        }
        void Spaeter()
        {
            if (geplant) return;
            geplant = true;
            tabelle.Dispatcher.BeginInvoke(Anpassen, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        tabelle.Loaded += (_, _) => { geplant = false; Spaeter(); };
        tabelle.SizeChanged += (_, e) => { if (e.WidthChanged) Spaeter(); };
        ((System.Collections.Specialized.INotifyCollectionChanged)tabelle.Items).CollectionChanged += (_, _) => Spaeter();

        grid.Children.Add(tabelle);

        return (grid, tabelle);
    }

    /// <summary>Dialog fertig aufbauen, über dem Hauptfenster platzieren, modal zeigen.</summary>
    public static bool? Zeigen(Window dlg, Window? parent)
    {
        dlg.ShowInTaskbar = false;
        if (parent is not null && !ReferenceEquals(parent, dlg))
        {
            dlg.Owner = parent;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        return dlg.ShowDialog();
    }

    // Meldungen im Design (MessageBox bliebe im Dunkel-Modus weiß)
    public static void Info(Window? von, string titel, string text) =>
        Melden(von, titel, text, ("OK", true, true));

    public static void Warnung(Window? von, string titel, string text) =>
        Melden(von, titel, text, ("OK", true, true));

    public static void Fehler(Window? von, string titel, string text) =>
        Melden(von, titel, text, ("OK", true, true));

    public static bool Frage(Window? von, string titel, string text) =>
        Melden(von, titel, text, ("Nein", false, false), ("Ja", true, true)) == true;

    /// <summary>Ja / Nein / Abbrechen (Esc/Schließen = Abbrechen).</summary>
    public static bool? FrageJaNeinAbbrechen(Window? von, string titel, string text) =>
        Melden(von, titel, text, ("Abbrechen", null, false), ("Nein", false, false), ("Ja", true, true));

    private static bool? Melden(Window? von, string titel, string text, params (string Text, bool? Wert, bool Primaer)[] knoepfe)
    {
        var dlg = new MeldungDialog(titel, text, knoepfe);
        var besitzer = von ?? Application.Current?.MainWindow;
        Zeigen(dlg, besitzer is { IsLoaded: true } ? besitzer : null);   // Owner nur, wenn das Fenster schon sichtbar war
        return dlg.Antwort;
    }

    /// <summary>Knopf („Neue Tour“ …) im Stil des Programms.</summary>
    public static Button Knopf(string text, RoutedEventHandler klick, bool primaer = false, double breite = double.NaN)
    {
        var b = new Button
        {
            Content = text,
            Padding = new Thickness(12, 6, 12, 6),
            MinWidth = 24,
            MinHeight = 36,
            Width = breite,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        b.SetResourceReference(FrameworkElement.StyleProperty, primaer ? "Wk.Stil.Knopf" : "Wk.Stil.KnopfFlach");
        if (!primaer)
        {
            b.SetResourceReference(Control.ForegroundProperty, "Wk.Text");
            b.SetResourceReference(Control.BackgroundProperty, "Wk.Flaeche");
            b.SetResourceReference(Control.BorderBrushProperty, "Wk.Rand");
            b.BorderThickness = new Thickness(1);
        }
        b.Click += klick;
        return b;
    }

    /// <summary>Überschrift einer Liste („Touren“, „Verfügbare Objekte“ …).</summary>
    public static TextBlock Titel(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Wk.Text");
        return t;
    }

    /// <summary>Gedimmter Hinweistext („Strg/Umschalt + Klick …“).</summary>
    public static TextBlock Hinweis(string text, double umbruch = 0)
    {
        var t = new TextBlock
        {
            Text = text,
            FontSize = 12,
            TextWrapping = umbruch > 0 ? TextWrapping.Wrap : TextWrapping.NoWrap,
            // sonst wird ein Text mit MaxWidth in breiteren Behältern mittig statt linksbündig gezeigt
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        if (umbruch > 0) t.MaxWidth = umbruch;
        // Beschreibung = Text 2 (Kontrast ≥ 4,5:1 auch auf dem Fensterhintergrund)
        t.SetResourceReference(TextBlock.ForegroundProperty, "Wk.Text2");
        return t;
    }

    public static TextBlock Beschriftung(string text)
    {
        var t = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Wk.Text");
        return t;
    }

    /// <summary>Trennlinie (ttk.Separator).</summary>
    public static Border Trennlinie()
    {
        var b = new Border { Height = 1, Margin = new Thickness(0, 6, 0, 6) };
        b.SetResourceReference(Border.BackgroundProperty, "Wk.Haarlinie");
        return b;
    }

    /// <summary>Waagerechter Abstand.</summary>
    public static FrameworkElement Abstand(double breite) => new Border { Width = breite };

    /// <summary>Knopf der Kopfzeile (weiße Schrift auf dem blauen Balken).</summary>
    public static Button KopfKnopf(string text, RoutedEventHandler klick)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 8, 12, 8), MinHeight = 36, Margin = new Thickness(4, 0, 0, 0) };
        b.SetResourceReference(FrameworkElement.StyleProperty, "Wk.Stil.KnopfFlach");
        b.SetResourceReference(Control.ForegroundProperty, "Wk.KopfzeileText");
        b.Click += klick;
        return b;
    }
}
