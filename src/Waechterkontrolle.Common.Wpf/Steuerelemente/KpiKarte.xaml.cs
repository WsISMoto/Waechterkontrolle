using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Waechterkontrolle.Common.Wpf.Steuerelemente;

/// <summary>Kennzahl-Karte im Design (Titel, großer Wert, Untertitel, farbiger Balken links).</summary>
public partial class KpiKarte : UserControl
{
    public static readonly DependencyProperty TitelProperty =
        DependencyProperty.Register(nameof(Titel), typeof(string), typeof(KpiKarte), new PropertyMetadata(""));

    public static readonly DependencyProperty WertProperty =
        DependencyProperty.Register(nameof(Wert), typeof(string), typeof(KpiKarte), new PropertyMetadata("–"));

    public static readonly DependencyProperty UntertitelProperty =
        DependencyProperty.Register(nameof(Untertitel), typeof(string), typeof(KpiKarte), new PropertyMetadata(""));

    public static readonly DependencyProperty AkzentProperty =
        DependencyProperty.Register(nameof(Akzent), typeof(Brush), typeof(KpiKarte), new PropertyMetadata(Brushes.SteelBlue));

    public KpiKarte()
    {
        InitializeComponent();
    }

    /// <summary>Flache Karte für Seiten, die den Platz für eine Tabelle brauchen.</summary>
    public bool Kompakt
    {
        get => _kompakt;
        set
        {
            _kompakt = value;
            Rahmen.Padding = value ? new Thickness(14, 8, 14, 8) : new Thickness(20);
            Rahmen.Margin = value ? new Thickness(0, 0, 12, 4) : new Thickness(0, 0, 12, 12);
            WertText.FontSize = value ? 22 : 30;
            WertText.Margin = new Thickness(0, value ? 0 : 4, 0, 0);
        }
    }

    private bool _kompakt;

    public string Titel { get => (string)GetValue(TitelProperty); set => SetValue(TitelProperty, value); }
    public string Wert { get => (string)GetValue(WertProperty); set => SetValue(WertProperty, value); }
    public string Untertitel { get => (string)GetValue(UntertitelProperty); set => SetValue(UntertitelProperty, value); }
    public Brush Akzent { get => (Brush)GetValue(AkzentProperty); set => SetValue(AkzentProperty, value); }
}
