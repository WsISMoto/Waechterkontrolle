using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>
/// Zugangsdaten der Nextcloud (dieselben wie auf den anderen PCs) eintragen, testen und speichern.
/// </summary>
public sealed class VerbindungDialog : DialogFenster
{
    private readonly LeitstelleDaten _daten;
    private readonly TextBox _url;
    private readonly TextBox _benutzer;
    private readonly PasswordBox _passwort;
    private readonly TextBox _ordner;
    private readonly TextBlock _meldung;
    private readonly Button _speichern;

    public VerbindungDialog(Window besitzer, LeitstelleDaten daten, bool ersterStart)
        : base("Verbindung zur Nextcloud", 560)
    {
        Owner = besitzer;
        _daten = daten;

        if (ersterStart)
        {
            var willkommen = Ui.Beschriftung(
                "Willkommen! Bitte die Zugangsdaten Ihrer Nextcloud eintragen – auf allen PCs und Handys dieselbe Nextcloud und derselbe Ordner.");
            willkommen.TextWrapping = TextWrapping.Wrap;
            willkommen.Margin = new Thickness(0, 0, 0, 10);
            Inhalt.Children.Add(willkommen);
        }

        var raster = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        raster.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        raster.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _url = Feld(raster, 0, "Nextcloud-Adresse", daten.Einstellung("url"), "z. B. https://cloud.example.org");
        _benutzer = Feld(raster, 1, "Benutzer", daten.Einstellung("user"), null);

        ZeileEinfuegen(raster, 2, "App-Passwort");
        _passwort = new PasswordBox { Password = daten.Einstellung("password"), Padding = new Thickness(4, 3, 4, 3), Margin = new Thickness(0, 4, 0, 0) };
        Grid.SetColumn(_passwort, 1);
        Grid.SetRow(_passwort, 2);
        raster.Children.Add(_passwort);

        _ordner = Feld(raster, 3, "Ordner", daten.Einstellung("folder"),
            "wird beim ersten Speichern angelegt; auf allen Geräten gleich");
        Inhalt.Children.Add(raster);

        _meldung = Ui.Hinweis("", 480);
        _meldung.TextWrapping = TextWrapping.Wrap;
        _meldung.Margin = new Thickness(0, 10, 0, 0);
        Inhalt.Children.Add(_meldung);

        var abbrechen = Abbrechen(this);
        _speichern = Ui.Knopf("Testen & speichern", (_, _) => Testen(), primaer: true);
        Inhalt.Children.Add(KnopfLeiste(_speichern, abbrechen));

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Testen();
        };
    }

    /// <summary>Zugangsdaten wurden gespeichert.</summary>
    public bool Gespeichert { get; private set; }

    /// <summary>Andere Nextcloud oder anderer Ordner: zwischengespeicherte Daten verwerfen.</summary>
    public bool Zuruecksetzen { get; private set; }

    private static void ZeileEinfuegen(Grid raster, int zeile, string text)
    {
        if (raster.RowDefinitions.Count <= zeile)
            while (raster.RowDefinitions.Count <= zeile) raster.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var beschriftung = Ui.Beschriftung(text);
        beschriftung.Margin = new Thickness(0, 4, 10, 0);
        beschriftung.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetRow(beschriftung, zeile);
        raster.Children.Add(beschriftung);
    }

    private static TextBox Feld(Grid raster, int zeile, string beschriftung, string wert, string? hinweis)
    {
        ZeileEinfuegen(raster, zeile, beschriftung);
        var feld = new TextBox { Text = wert, Padding = new Thickness(4, 3, 4, 3), Margin = new Thickness(0, 4, 0, 0) };
        Grid.SetColumn(feld, 1);
        Grid.SetRow(feld, zeile);
        raster.Children.Add(feld);
        if (hinweis is null) return feld;

        raster.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var h = Ui.Hinweis(hinweis);
        Grid.SetColumn(h, 1);
        Grid.SetRow(h, raster.RowDefinitions.Count - 1);
        raster.Children.Add(h);
        return feld;
    }

    private void Testen()
    {
        var neu = new Dictionary<string, string>
        {
            ["url"] = _url.Text.Trim(),
            ["user"] = _benutzer.Text.Trim(),
            ["password"] = _passwort.Password,
            ["folder"] = _ordner.Text.Trim().Length > 0 ? _ordner.Text.Trim() : Programm.DatenName,
        };
        if (neu["url"].Length == 0 || neu["user"].Length == 0 || neu["password"].Length == 0)
        {
            _meldung.Text = "Bitte Adresse, Benutzer und App-Passwort eintragen.";
            return;
        }

        _meldung.Text = "Verbindung wird getestet …";
        _meldung.SetResourceReference(TextBlock.ForegroundProperty, "Wk.Text2");
        _speichern.IsEnabled = false;

        Task.Run(() =>
        {
            try
            {
                using var dav = new Dav(neu["url"], neu["user"], neu["password"], neu["folder"]);
                dav.Testen();
                return (Ok: dav.Get("objekte.json") is not null, Fehler: (Exception?)null);
            }
            catch (Exception ex)
            {
                return (Ok: false, Fehler: ex);
            }
        }).ContinueWith(t => Dispatcher.Invoke(() => TestFertig(neu, t.Result.Ok, t.Result.Fehler)));
    }

    private void TestFertig(Dictionary<string, string> neu, bool hatObjekte, Exception? fehler)
    {
        _speichern.IsEnabled = true;
        if (fehler is not null)
        {
            _meldung.Text = $"Verbindung fehlgeschlagen: {fehler.Message}";
            _meldung.SetResourceReference(TextBlock.ForegroundProperty, "Wk.Alarm");
            return;
        }
        if (!hatObjekte && !Ui.Frage(this, "Ordner prüfen",
                $"Die Anmeldung hat geklappt. Im Ordner „{neu["folder"]}“ liegen noch keine Daten.\n\n" +
                "Ist das die erste Einrichtung? Dann mit „Ja“ neu beginnen. Arbeiten schon andere PCs oder Handys damit, bitte „Nein“ und den Ordner prüfen."))
        {
            _meldung.Text = "Bitte den Ordner prüfen.";
            return;
        }

        var zielAlt = (Dav.Normalisieren(_daten.Einstellung("url")), _daten.Einstellung("user"),
            Dav.NormalisiereOrdner(_daten.Einstellung("folder")));
        var zielNeu = (Dav.Normalisieren(neu["url"]), neu["user"], Dav.NormalisiereOrdner(neu["folder"]));
        Zuruecksetzen = _daten.Einstellung("url").Length > 0 && zielAlt != zielNeu;

        foreach (var (name, wert) in neu) _daten.EinstellungSetzen(name, wert);
        _daten.EinstellungenSpeichern();
        Gespeichert = true;
        DialogResult = true;
    }
}
