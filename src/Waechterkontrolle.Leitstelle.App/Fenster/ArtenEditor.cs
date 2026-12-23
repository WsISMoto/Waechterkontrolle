using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Waechterkontrolle.Leitstelle.Core;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>
/// Vorkommnis-Arten als Tabelle: Name, Kästchen „wichtig“ und „Foto“, ✕ zum Entfernen.
/// <see cref="Text"/> hat das alte Zeilenformat „Name; wichtig|normal; Foto|kein Foto“ – so bleiben Speichern und Abgleich unverändert.
/// </summary>
public sealed class ArtenEditor : StackPanel
{
    private const double NameBreite = 300, KastenBreite = 110, ColX = 36;
    private readonly StackPanel _zeilen = new();

    public ArtenEditor()
    {
        Children.Add(Zeile(Ui.Beschriftung("Art"), Ui.Beschriftung("❗ wichtig"), Ui.Beschriftung("📷 Foto"), new Border { Width = ColX }));
        Children.Add(_zeilen);
        var neu = Ui.Knopf("＋ Art hinzufügen", (_, _) => Neu(new JsonObject { ["name"] = "", ["wichtig"] = false, ["foto"] = false }, fokus: true));
        neu.HorizontalAlignment = HorizontalAlignment.Left;
        neu.Margin = new Thickness(0, 6, 0, 0);
        Children.Add(neu);
    }

    /// <summary>Zeilenformat „Name; wichtig|normal; Foto|kein Foto“ (leere Namen werden übersprungen).</summary>
    public string Text
    {
        get => string.Join("\n", _zeilen.Children.OfType<Grid>().Select(g => g.Tag as ZeilenWerte).OfType<ZeilenWerte>()
            .Where(z => z.Name.Text.Replace(';', ' ').Trim().Length > 0)
            .Select(z => $"{z.Name.Text.Replace(';', ' ').Trim()}; {(z.Wichtig.IsChecked == true ? "wichtig" : "normal")}; {(z.Foto.IsChecked == true ? "Foto" : "kein Foto")}"));
        set
        {
            _zeilen.Children.Clear();
            foreach (var k in Tagesplan.ParseKategorien(value ?? "")) Neu(k, fokus: false);
        }
    }

    private sealed record ZeilenWerte(TextBox Name, CheckBox Wichtig, CheckBox Foto);

    private static Grid Zeile(FrameworkElement name, FrameworkElement wichtig, FrameworkElement foto, FrameworkElement weg)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        foreach (var b in new[] { NameBreite, KastenBreite, KastenBreite, ColX }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(b) });
        var teile = new[] { name, wichtig, foto, weg };
        for (var i = 0; i < teile.Length; i++)
        {
            teile[i].VerticalAlignment = VerticalAlignment.Center;
            if (i == 0) teile[i].Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(teile[i], i);
            g.Children.Add(teile[i]);
        }
        return g;
    }

    private void Neu(JsonObject k, bool fokus)
    {
        var name = new TextBox { Text = J.Text(k, "name") };
        var wichtig = new CheckBox { IsChecked = J.Haken(k, "wichtig"), ToolTip = "wichtig: geht sofort an die Leitstelle" };
        var foto = new CheckBox { IsChecked = Tagesplan.KatFoto(k), ToolTip = "Foto in der App erlaubt" };
        var weg = Ui.Knopf("×", (_, _) => { }, breite: ColX - 4);
        var zeile = Zeile(name, wichtig, foto, weg);
        zeile.Tag = new ZeilenWerte(name, wichtig, foto);
        weg.Click += (_, _) => _zeilen.Children.Remove(zeile);
        _zeilen.Children.Add(zeile);
        if (fokus) name.Focus();
    }
}
