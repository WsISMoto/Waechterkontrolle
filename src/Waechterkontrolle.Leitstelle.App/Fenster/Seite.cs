using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>Was sich geändert hat – die Seiten aktualisieren sich entsprechend.</summary>
[Flags]
public enum Aenderung
{
    Keine = 0,
    Ereignisse = 1,
    Status = 2,
    Stammdaten = 4,
    Config = 8,
    Hausverbote = 16,
    Besonderheiten = 32,
    Alles = 63,
}

/// <summary>Was das Hauptfenster den Seiten anbietet.</summary>
public interface IHaupt
{
    Sitzung S { get; }
    Window Fenster { get; }

    /// <summary>Text in der Statuszeile unten.</summary>
    void Status(string text);

    /// <summary>Nextcloud-Zugang; ohne Zugangsdaten null (und ohne <paramref name="still"/> ein Hinweis).</summary>
    Dav? Dav(bool still = false);

    /// <summary>Arbeit im Hintergrund erledigen, die Oberfläche bleibt bedienbar.</summary>
    Task<T> Hintergrund<T>(Func<T> arbeit);

    /// <summary>Objekte/Touren/Einstellungen gespeichert: lokal sichern und mit der Nextcloud abgleichen (Main.publish).</summary>
    void Veroeffentlichen();

    void SyncJetzt();

    /// <summary>Alle Seiten über eine Änderung informieren.</summary>
    void Melden(Aenderung was);

    void SeiteZeigen(string name);
}

/// <summary>Grundlage einer Seite (Reiter) des Hauptfensters.</summary>
public abstract class Seite : UserControl
{
    protected Seite(IHaupt haupt)
    {
        H = haupt;
        Margin = new Thickness(20, 16, 20, 8);
    }

    protected IHaupt H { get; }
    protected Sitzung S => H.S;

    /// <summary>Wird beim Wechsel auf die Seite und nach Änderungen aufgerufen.</summary>
    public virtual void Aktualisieren(Aenderung was) { }

    /// <summary>Beim Anzeigen der Seite.</summary>
    public virtual void Gezeigt() { }

    protected static void Oeffnen(string pfadOderUrl)
    {
        try { Process.Start(new ProcessStartInfo(pfadOderUrl) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            Ui.Fehler(null, "Öffnen", $"{pfadOderUrl}\n\n{e.Message}");
        }
    }

    /// <summary>Bild ohne Dateisperre laden (Vorschau, auf Breite verkleinert).</summary>
    protected static BitmapImage? Vorschau(string pfad, int breite = 200)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.DecodePixelWidth = breite;
            b.UriSource = new Uri(pfad);
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or UriFormatException)
        {
            return null;
        }
    }

    protected static StackPanel Leiste(params UIElement[] kinder)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var k in kinder)
        {
            if (k is FrameworkElement f && f.Margin == default) f.Margin = new Thickness(0, 0, 8, 0);
            p.Children.Add(k);
        }
        return p;
    }

    protected static WrapPanel Umbruch(params UIElement[] kinder)
    {
        var p = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var k in kinder)
        {
            if (k is FrameworkElement f && f.Margin == default) f.Margin = new Thickness(0, 0, 8, 6);
            p.Children.Add(k);
        }
        return p;
    }

    /// <summary>Beschriftung + Eingabe als Gruppe nebeneinander (für Filterleisten).</summary>
    protected static StackPanel Gruppe(string beschriftung, FrameworkElement eingabe)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 6) };
        var t = Ui.Beschriftung(beschriftung);
        t.Margin = new Thickness(0, 0, 6, 0);
        p.Children.Add(t);
        eingabe.Margin = new Thickness(0);
        eingabe.VerticalAlignment = VerticalAlignment.Center;
        p.Children.Add(eingabe);
        return p;
    }

    protected static TextBox Feld(double breite, string text = "")
    {
        var t = new TextBox { Width = breite, Text = text, Margin = new Thickness(0) };
        return t;
    }

    protected static ComboBox Auswahl(IEnumerable<string> werte, string aktuell, double breite = double.NaN, bool bearbeitbar = false)
    {
        var c = new ComboBox { ItemsSource = werte.ToList(), Width = breite, IsEditable = bearbeitbar, Margin = new Thickness(0) };
        c.Text = aktuell;
        if (!bearbeitbar) c.SelectedItem = aktuell;
        return c;
    }

    protected static CheckBox Haken(string text, bool wert = false)
    {
        var c = new CheckBox { Content = text, IsChecked = wert, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 6) };
        c.SetResourceReference(Control.ForegroundProperty, "Wk.Text");
        return c;
    }

    protected static Brush Pinsel(string schluessel) => (Brush)Application.Current.Resources[schluessel];
}
