using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Nextcloud;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>Reiter „Einstellungen“: Nextcloud, Mitarbeiter/Fahrzeuge, Vorkommnisse, App-Zugang, Mail, Wachbuch-Automatik, Sicherung.</summary>
public sealed class EinstellungenSeite : Seite, ITagesAufgabe
{
    private sealed record Feld_(Func<string> Lesen, Action<string> Setzen, Func<JsonNode?, string> Text, Func<string, JsonNode?> Parse);

    private readonly Dictionary<string, TextBox> _felder = [];
    private readonly Dictionary<string, PasswordBox> _passwoerter = [];
    private readonly Dictionary<string, ComboBox> _auswahl = [];
    private TextBox _signatur = null!;
    private ListenEditor _mitarbeiter = null!, _fahrzeuge = null!, _bausteine = null!;
    private ArtenEditor _kategorien = null!;
    private TextBox _funk = null!, _bodycams = null!, _reviere = null!, _benachrichtigen = null!, _vorwarnung = null!, _karenz = null!, _firma = null!;
    private CheckBox _sofort = null!, _auto = null!, _sichAuto = null!, _sichFotos = null!;
    private PasswordBox _appPw = null!, _adminPw = null!;
    private TextBox _sichUhr = null!, _sichOrdner = null!, _sichAnzahl = null!;
    private TextBlock _logo = null!, _sichInfo = null!;
    private Dictionary<string, Feld_> _cfgFelder = [];
    private readonly Dictionary<string, string> _gezeigt = [];
    private bool _sichertGerade;

    public EinstellungenSeite(IHaupt haupt) : base(haupt)
    {
        var stapel = new StackPanel { MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
        var d = S.Daten;
        GroupBox Abschnitt(string titel, string hinweis = "")
        {
            var g = new GroupBox { Header = titel, Content = new StackPanel() };
            g.SetResourceReference(FrameworkElement.StyleProperty, "Wk.Stil.Gruppe");
            if (hinweis.Length > 0) ((StackPanel)g.Content).Children.Add(Ui.Hinweis(hinweis, 800));
            stapel.Children.Add(g);
            return g;
        }
        StackPanel Inh(GroupBox g) => (StackPanel)g.Content;
        void Zeile(GroupBox g, string beschriftung, FrameworkElement eingabe)
        {
            var z = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
            z.Children.Add(Ui.Beschriftung(beschriftung));
            eingabe.Margin = new Thickness(0, 2, 0, 0);
            eingabe.HorizontalAlignment = HorizontalAlignment.Left;
            z.Children.Add(eingabe);
            Inh(g).Children.Add(z);
        }
        TextBox Text(string key, double breite = 460)
        {
            var t = new TextBox { Text = d.Einstellung(key), Width = breite };
            _felder[key] = t;
            return t;
        }
        TextBox Mehr(string text, double breite = 460, int zeilen = 4) => new() { Text = text, Width = breite, MinHeight = 22 * zeilen, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        CheckBox Haken_(string text, bool wert)
        {
            var c = new CheckBox { Content = text, IsChecked = wert, Margin = new Thickness(0, 6, 0, 6) };
            c.SetResourceReference(Control.ForegroundProperty, "Wk.Text");
            return c;
        }
        var cfg = d.Config;

        var g = Abschnitt("Nextcloud-Verbindung", "Über die Nextcloud tauschen dieses Programm und die Handys alle Daten aus.");
        Zeile(g, "Nextcloud-URL (https://…)", Text("url"));
        Zeile(g, "Benutzer", Text("user"));
        var pw = new PasswordBox { Password = d.Einstellung("password"), Width = 460 };
        _passwoerter["password"] = pw;
        Zeile(g, "App-Passwort", pw);
        Zeile(g, "Ordner", Text("folder"));
        Inh(g).Children.Add(Ui.Hinweis("Wird der Ordner in der Nextcloud verschoben oder umbenannt, findet das Programm ihn automatisch und trägt den neuen Ort hier ein.", 800));

        g = Abschnitt("Mitarbeiter, Fahrzeuge & Ausstattung", "Erscheinen in der App zur Auswahl beim Start einer Kontrolle.");
        _mitarbeiter = new ListenEditor("Mitarbeiter hinzufügen"); Zeile(g, "Mitarbeiter", _mitarbeiter);
        _fahrzeuge = new ListenEditor("Fahrzeug hinzufügen"); Zeile(g, "Fahrzeuge", _fahrzeuge);
        _funk = new TextBox { Width = 460 }; Zeile(g, "Funkgeräte (Komma-getrennt)", _funk);
        _bodycams = new TextBox { Width = 460 }; Zeile(g, "Bodycams (Komma-getrennt)", _bodycams);
        _reviere = new TextBox { Width = 460 }; Zeile(g, "Reviere – jedes Handy bekommt eines davon (Komma-getrennt)", _reviere);

        g = Abschnitt("Vorkommnisse & Benachrichtigung");
        _kategorien = new ArtenEditor(); Zeile(g, "Vorkommnis-Arten", _kategorien);
        Inh(g).Children.Add(Ui.Hinweis("❗ wichtig = geht sofort an die Leitstelle · 📷 Foto = in der App kann ein Foto angehängt werden. Neue Arten erscheinen nach dem Speichern auf den Handys.", 800));
        _bausteine = new ListenEditor("Textvorschlag hinzufügen", 560); Zeile(g, "Textvorschläge für die App (erscheinen beim Tippen)", _bausteine);
        _benachrichtigen = new TextBox { Width = 460 }; Zeile(g, "Nextcloud-Benutzer für Benachrichtigung (wichtig, Komma-getrennt)", _benachrichtigen);
        _sofort = Haken_("Wichtige Ereignisse sofort per Nextcloud melden (sonst nur Sammelanzeige um 8 Uhr hier im Programm)", false);
        Inh(g).Children.Add(_sofort);
        _vorwarnung = new TextBox { Width = 60 }; _karenz = new TextBox { Width = 60 };
        var zf = new StackPanel { Orientation = Orientation.Horizontal };
        zf.Children.Add(_vorwarnung);
        zf.Children.Add(new TextBlock { Text = "  Min vorher warnen,   ±  ", VerticalAlignment = VerticalAlignment.Center });
        zf.Children.Add(_karenz);
        zf.Children.Add(new TextBlock { Text = "  Min Karenz", VerticalAlignment = VerticalAlignment.Center });
        Zeile(g, "Feste Zeiten", zf);

        g = Abschnitt("App-Zugang (Handys)", "Leer lassen = unverändert.  Ein Minus „-“ eintragen = Schutz bzw. Admin-Modus ausschalten.");
        _appPw = new PasswordBox { Width = 460 }; Zeile(g, "Passwort für App-Einstellungen", _appPw);
        _adminPw = new PasswordBox { Width = 460 }; Zeile(g, "Admin-Passwort für die App (Änderung sperrt alle Admin-Handys)", _adminPw);

        g = Abschnitt("E-Mail an Kunden (SMTP)");
        Zeile(g, "SMTP-Server", Text("smtp_host"));
        Zeile(g, "SMTP-Port", Text("smtp_port", 100));
        var sec = new ComboBox { ItemsSource = new[] { "SSL", "STARTTLS", "Keine" }, Width = 140, SelectedItem = d.Einstellung("smtp_security") is { Length: > 0 } s0 ? s0 : "SSL" };
        _auswahl["smtp_security"] = sec;
        Zeile(g, "Verschlüsselung", sec);
        Zeile(g, "SMTP-Benutzer", Text("smtp_user"));
        var sp = new PasswordBox { Password = d.Einstellung("smtp_password"), Width = 460 };
        _passwoerter["smtp_password"] = sp;
        Zeile(g, "SMTP-Passwort", sp);
        Zeile(g, "Absender-Adresse", Text("smtp_from"));
        _signatur = Mehr(d.Einstellung("signatur"), 460, 3); Zeile(g, "Mail-Signatur", _signatur);

        g = Abschnitt("Firma, Wachbuch & Automatik");
        _firma = new TextBox { Width = 460 }; Zeile(g, "Firmenname (Fußzeile der Wachbücher, QR-Aufkleber)", _firma);
        _logo = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        var lz = new StackPanel { Orientation = Orientation.Horizontal };
        lz.Children.Add(_logo);
        lz.Children.Add(Ui.Knopf("Logo hochladen …", (_, _) => LogoLaden()));
        var le = Ui.Knopf("Logo entfernen", (_, _) => LogoEntfernen());
        le.Margin = new Thickness(6, 0, 0, 0);
        lz.Children.Add(le);
        Zeile(g, "Firmenlogo (Wachbücher und QR-Aufkleber)", lz);
        LogoZeigen();
        _auto = Haken_("Wachbücher in der Nextcloud automatisch aktualisieren (höchstens stündlich, solange das Programm läuft)", d.Einstellung("auto_wachbuch") is "1" or "true" or "True");
        Inh(g).Children.Add(_auto);
        var az = new StackPanel { Orientation = Orientation.Horizontal };
        az.Children.Add(Ui.Knopf("Windows-Aufgabe 8:00 einrichten (auch ohne offenes Programm)", (_, _) => AufgabeAnlegen()));
        var ae = Ui.Knopf("entfernen", (_, _) => AufgabeEntfernen());
        ae.Margin = new Thickness(6, 0, 0, 0);
        az.Children.Add(ae);
        Inh(g).Children.Add(az);

        g = Abschnitt("Datensicherung (Backup)", "Sichert alle Daten der Leitstelle als ZIP-Datei – am besten auf eine externe Platte oder ein Netzlaufwerk. Gilt nur für diesen PC.");
        _sichAuto = Haken_("Täglich automatisch sichern ab", J.Haken(d.Einstellungen, "backup_auto"));
        _sichUhr = new TextBox { Width = 70, Text = d.Einstellung("backup_uhr") is { Length: > 0 } u ? u : "12:00" };
        var bz = new StackPanel { Orientation = Orientation.Horizontal };
        bz.Children.Add(_sichAuto);
        bz.Children.Add(_sichUhr);
        bz.Children.Add(new TextBlock { Text = "  Uhr  (verpasst: beim nächsten Start)", VerticalAlignment = VerticalAlignment.Center });
        Inh(g).Children.Add(bz);
        _sichOrdner = new TextBox { Width = 380, Text = d.Einstellung("backup_ordner") is { Length: > 0 } bo ? bo : Sicherung.StandardOrdner() };
        var bor = new StackPanel { Orientation = Orientation.Horizontal };
        bor.Children.Add(_sichOrdner);
        var wahl = Ui.Knopf("Ordner wählen …", (_, _) =>
        {
            var dlg = new OpenFolderDialog { Title = "Ordner für die Sicherungen" };
            if (dlg.ShowDialog(H.Fenster) == true) _sichOrdner.Text = dlg.FolderName;
        });
        wahl.Margin = new Thickness(6, 0, 0, 0);
        bor.Children.Add(wahl);
        Zeile(g, "Sicherungsordner", bor);
        _sichAnzahl = new TextBox { Width = 50, Text = d.Einstellung("backup_anzahl") is { Length: > 0 } ba ? ba : "14" };
        var bn = new StackPanel { Orientation = Orientation.Horizontal };
        bn.Children.Add(_sichAnzahl);
        bn.Children.Add(new TextBlock { Text = "  Sicherungen behalten (ältere werden gelöscht)", VerticalAlignment = VerticalAlignment.Center });
        Zeile(g, "Aufbewahren", bn);
        _sichFotos = Haken_("Fotos mitsichern (Sicherung wird deutlich größer; die Fotos liegen ohnehin in der Nextcloud)", J.Haken(d.Einstellungen, "backup_fotos"));
        Inh(g).Children.Add(_sichFotos);
        var bb = new StackPanel { Orientation = Orientation.Horizontal };
        bb.Children.Add(Ui.Knopf("Jetzt sichern", (_, _) => SicherungStarten(manuell: true)));
        var bof = Ui.Knopf("Sicherungsordner öffnen", (_, _) => Oeffnen(_sichOrdner.Text.Trim().Length > 0 ? _sichOrdner.Text.Trim() : Sicherung.StandardOrdner()));
        bof.Margin = new Thickness(6, 0, 6, 0);
        bb.Children.Add(bof);
        _sichInfo = Ui.Hinweis("");
        _sichInfo.VerticalAlignment = VerticalAlignment.Center;
        bb.Children.Add(_sichInfo);
        Inh(g).Children.Add(bb);
        SicherungAnzeigen();

        var aktionen = new WrapPanel { Margin = new Thickness(0, 4, 0, 16) };
        foreach (var k in new[] { Ui.Knopf("Speichern, testen & hochladen", (_, _) => Speichern(), primaer: true), Ui.Knopf("Jetzt mit Nextcloud abgleichen", (_, _) => H.Veroeffentlichen()), Ui.Knopf("Daten aus Nextcloud laden …", (_, _) => RemoteLaden()) })
        {
            k.Margin = new Thickness(0, 0, 8, 6);
            aktionen.Children.Add(k);
        }
        stapel.Children.Add(aktionen);
        Content = new ScrollViewer { Content = stapel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 12, 0) };

        _cfgFelder = CfgFelder();
        FelderAktualisieren(alle: true);
    }

    // ------------------------------------------------------------------ Felder der config.json (mit anderen PCs und den Apps geteilt)

    private static IEnumerable<string> ListeVon(JsonNode? n) => n is JsonArray a ? a.Select(x => x?.ToString() ?? "") : [];
    private static List<string> Zeilen(string s) => [.. s.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0)];
    private static List<string> Komma(string s) => [.. s.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0)];
    private static JsonArray Arr(IEnumerable<string> l) => new(l.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());

    private Dictionary<string, Feld_> CfgFelder()
    {
        Feld_ Liste(TextBox t, string sep) => new(() => t.Text.Trim(), v => t.Text = v, n => string.Join(sep, ListeVon(n)), s => Arr(sep == ", " ? Komma(s) : Zeilen(s)));
        Feld_ Eintraege(ReihenEditor e) => new(() => e.Text.Trim(), v => e.Text = v, n => string.Join("\n", ListeVon(n).Select(x => x.Trim()).Where(x => x.Length > 0)), s => Arr(Zeilen(s)));
        Feld_ Zahl(TextBox t, int std) => new(() => t.Text.Trim(), v => t.Text = v, n => (n is null ? std : int.TryParse(n.ToString(), out var x) ? x : std).ToString(CultureInfo.InvariantCulture),
            s => int.TryParse(s, out var x) ? Math.Max(0, x) : std);
        return new Dictionary<string, Feld_>
        {
            ["firma"] = new(() => _firma.Text.Trim(), v => _firma.Text = v, n => n?.ToString() ?? "", s => s),
            ["mitarbeiter"] = Eintraege(_mitarbeiter),
            ["fahrzeuge"] = Eintraege(_fahrzeuge),
            ["kategorien"] = new(() => _kategorien.Text.Trim(), v => _kategorien.Text = v, n => Tagesplan.KategorienZeilen(n is JsonArray a ? a.OfType<JsonObject>() : []),
                s => Tagesplan.ParseKategorien(s) is { Count: > 0 } k ? J.AlsArray(k) : J.AlsArray(Konfiguration.Standardkategorien())),
            ["textbausteine"] = Eintraege(_bausteine),
            ["funkgeraete"] = Liste(_funk, ", "),
            ["bodycams"] = Liste(_bodycams, ", "),
            ["reviere"] = new(() => _reviere.Text.Trim(), v => _reviere.Text = v, n => string.Join(", ", ListeVon(n)), s => Komma(s) is { Count: > 0 } l ? Arr(l) : Arr(PlanerKonstanten.DefaultReviere)),
            ["benachrichtigen"] = Liste(_benachrichtigen, ", "),
            ["vorwarnungMin"] = Zahl(_vorwarnung, 30),
            ["karenzMin"] = Zahl(_karenz, 10),
            ["wichtigSofort"] = new(() => _sofort.IsChecked == true ? "1" : "0", v => _sofort.IsChecked = v == "1", n => n is not null && J.Haken(new JsonObject { ["x"] = n.DeepClone() }, "x") ? "1" : "0", s => s == "1"),
        };
    }

    /// <summary>Einstellungsfelder mit config.json abgleichen. Felder, an denen gerade getippt wird, bleiben unberührt.</summary>
    private void FelderAktualisieren(bool alle = false)
    {
        foreach (var (key, f) in _cfgFelder)
        {
            if (S.Daten.Config[key] is null)
            {
                if (alle || !_gezeigt.ContainsKey(key)) _gezeigt[key] = f.Lesen();
                continue;
            }
            var neu = f.Text(S.Daten.Config[key]).Trim();
            if (alle || !_gezeigt.TryGetValue(key, out var g) || f.Lesen() == g)
            {
                if (f.Lesen() != neu) f.Setzen(neu);
                _gezeigt[key] = neu;
            }
        }
    }

    public override void Aktualisieren(Aenderung was)
    {
        if ((was & Aenderung.Config) != 0) FelderAktualisieren();
    }

    // ------------------------------------------------------------------ Speichern

    private static string Hash(string pw) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(pw)));

    private bool SicherungLesen()
    {
        if (!TimeOnly.TryParseExact(_sichUhr.Text.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var uhr) || !int.TryParse(_sichAnzahl.Text.Trim(), out var anz))
        {
            Ui.Fehler(H.Fenster, "Datensicherung", "Uhrzeit bitte als HH:MM und die Anzahl als Zahl eingeben.");
            return false;
        }
        var d = S.Daten;
        d.EinstellungSetzen("backup_auto", _sichAuto.IsChecked == true ? "1" : "0");
        d.EinstellungSetzen("backup_uhr", uhr.ToString("HH:mm", CultureInfo.InvariantCulture));
        d.EinstellungSetzen("backup_anzahl", Math.Max(1, anz).ToString(CultureInfo.InvariantCulture));
        d.EinstellungSetzen("backup_ordner", _sichOrdner.Text.Trim());
        d.EinstellungSetzen("backup_fotos", _sichFotos.IsChecked == true ? "1" : "0");
        return true;
    }

    private async void Speichern()
    {
        var d = S.Daten;
        foreach (var (k, t) in _felder) d.EinstellungSetzen(k, t.Text.Trim());
        foreach (var (k, p) in _passwoerter) d.EinstellungSetzen(k, p.Password.Trim());
        foreach (var (k, c) in _auswahl) d.EinstellungSetzen(k, c.SelectedItem as string ?? "");
        d.EinstellungSetzen("url", Dav.Normalisieren(d.Einstellung("url")));
        _felder["url"].Text = d.Einstellung("url");
        if (d.Einstellung("folder").Length == 0) d.EinstellungSetzen("folder", Programm.DatenName);
        d.EinstellungSetzen("auto_wachbuch", _auto.IsChecked == true ? "1" : "0");
        if (!SicherungLesen()) return;
        d.EinstellungSetzen("signatur", _signatur.Text.Trim());
        // Nur Felder übernehmen, die hier tatsächlich geändert wurden – sonst würde dieser PC beim Speichern die Listen überschreiben, die ein anderer PC inzwischen geändert hat.
        foreach (var (key, f) in _cfgFelder)
            if (d.Config[key] is null || f.Lesen() != _gezeigt.GetValueOrDefault(key)) d.Config[key] = f.Parse(f.Lesen());
        foreach (var (feld, box) in new[] { ("appPasswortHash", _appPw), ("adminPasswortHash", _adminPw) })
        {
            var p = box.Password.Trim();
            if (p == "-") d.Config.Remove(feld);
            else if (p.Length > 0) d.Config[feld] = Hash(p);
            box.Password = "";
        }
        if (J.Text(d.Config, "appPasswortHash").Length == 0)
            Ui.Warnung(H.Fenster, "App-Einstellungen", "Es ist noch kein Passwort für die App-Einstellungen gesetzt.\nBis dahin sind die Einstellungen auf den Handys gesperrt (nur die erste Einrichtung geht ohne).\n\nBitte unten bei „Passwort für App-Einstellungen“ eines eintragen und erneut speichern.");
        FelderAktualisieren(alle: true);
        d.EinstellungenSpeichern();
        if (H.Dav() is not { } dav) return;
        try
        {
            await H.Hintergrund(() => { dav.Testen(); return 0; });
            H.Status("Verbindung OK");
            H.Veroeffentlichen();
        }
        catch (Exception e) when (e is PlanerFehler or IOException or HttpRequestException)
        {
            Ui.Fehler(H.Fenster, "Nextcloud", $"Verbindung fehlgeschlagen:\n{e.Message}");
        }
    }

    private async void RemoteLaden()
    {
        if (H.Dav() is not { } dav) return;
        try
        {
            var roh = await H.Hintergrund(() => new[] { "objekte", "touren", "config" }.ToDictionary(f => f, f => dav.Get($"{f}.json")));
            JsonNode? Lesen(string f) => roh[f] is { Length: > 0 } b ? JsonNode.Parse(Encoding.UTF8.GetString(b).TrimStart('﻿')) : null;
            var objekte = Lesen("objekte") as JsonArray; var touren = Lesen("touren") as JsonArray; var config = Lesen("config") as JsonObject;
            if (objekte is null && touren is null && config is null) { Ui.Info(H.Fenster, "Nextcloud", "In der Nextcloud liegen noch keine Objekte, Touren oder Einstellungen."); return; }
            var text = $"In der Nextcloud liegen {objekte?.Count ?? 0} Objekte, {touren?.Count ?? 0} Touren sowie die Einstellungen (Mitarbeiter, Fahrzeuge, Reviere …).\n\n";
            if (S.Daten.Objekte.Count > 0 || S.Daten.Touren.Count > 0)
                text += "Die lokalen Daten dieses Programms werden dadurch ersetzt – auch Änderungen, die nur auf diesem PC gemacht wurden. (Normalerweise nicht nötig: der Abgleich läuft automatisch.) ";
            if (!Ui.Frage(H.Fenster, "Aus Nextcloud laden", text + "Jetzt laden?")) return;
            var stand = new Stammstand(J.ObjektListe(objekte), J.ObjektListe(touren), config ?? new JsonObject());
            S.StammdatenUebernehmen(new Stammstand(objekte is null ? S.Daten.Objekte : stand.Objekte, touren is null ? S.Daten.Touren : stand.Touren, config ?? S.Daten.Config), stand, out _);
            H.Melden(Aenderung.Stammdaten | Aenderung.Config);
            H.Status("Daten aus der Nextcloud übernommen");
        }
        catch (Exception e) when (e is PlanerFehler or IOException or HttpRequestException or System.Text.Json.JsonException)
        {
            Ui.Fehler(H.Fenster, "Nextcloud", $"Laden fehlgeschlagen:\n{e.Message}");
        }
    }

    // ------------------------------------------------------------------ Logo

    private void LogoZeigen()
    {
        var png = S.Daten.Datei("logo.png");
        _logo.Inlines.Clear();
        _logo.Text = File.Exists(png) ? "Logo vorhanden" : "(kein Logo)";
    }

    private void LogoLaden()
    {
        var dlg = new OpenFileDialog { Title = "Firmenlogo wählen (PNG oder JPG)", Filter = "Bilder|*.png;*.jpg;*.jpeg;*.gif;*.bmp|Alle Dateien|*.*" };
        if (dlg.ShowDialog(H.Fenster) != true) return;
        try
        {
            var bild = new BitmapImage();
            bild.BeginInit();
            bild.CacheOption = BitmapCacheOption.OnLoad;
            bild.UriSource = new Uri(dlg.FileName);
            bild.EndInit();
            File.WriteAllBytes(S.Daten.Datei("logo.png"), QrExport.Png(bild));   // Transparenz bleibt (QR-Aufkleber)
            // für die PDF-Wachbücher: auf Weiß gesetzt als JPEG
            var dv = new System.Windows.Media.DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new Rect(0, 0, bild.PixelWidth, bild.PixelHeight));
                dc.DrawImage(bild, new Rect(0, 0, bild.PixelWidth, bild.PixelHeight));
            }
            var rtb = new RenderTargetBitmap(bild.PixelWidth, bild.PixelHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(dv);
            File.WriteAllBytes(S.Daten.Datei("logo.jpg"), QrExport.Jpeg(rtb));
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or UriFormatException or UnauthorizedAccessException)
        {
            Ui.Fehler(H.Fenster, "Logo", $"Die Datei konnte nicht als Bild gelesen werden:\n{e.Message}");
            return;
        }
        LogoZeigen();
        Ui.Info(H.Fenster, "Logo", "Logo gespeichert. Es erscheint ab jetzt oben rechts auf den PDF-Wachbüchern (neu erstellte Wachbücher; bestehende bei Bedarf neu erstellen) und oben auf neu erzeugten QR-Aufklebern.");
    }

    private void LogoEntfernen()
    {
        if (!File.Exists(S.Daten.Datei("logo.png")) && !File.Exists(S.Daten.Datei("logo.jpg"))) return;
        if (!Ui.Frage(H.Fenster, "Logo", "Logo entfernen?")) return;
        foreach (var n in new[] { "logo.png", "logo.jpg", "logo.jpeg" }) File.Delete(S.Daten.Datei(n));
        LogoZeigen();
    }

    // ------------------------------------------------------------------ Windows-Aufgabe 8:00

    public const string Aufgabe = "Waechterkontrolle Wachbuecher";

    private static (int Code, string Text) Schtasks(params string[] args)
    {
        var psi = new ProcessStartInfo("schtasks") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var aus = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, aus.Trim());
    }

    private void AufgabeAnlegen()
    {
        try
        {
            var (code, text) = Schtasks("/Create", "/SC", "DAILY", "/ST", "08:00", "/TN", Aufgabe, "/TR", $"\"{Environment.ProcessPath}\" --auto", "/F");
            if (code == 0) Ui.Info(H.Fenster, "Aufgabe", "Eingerichtet: täglich 8:00 Uhr werden die Wachbücher automatisch aktualisiert.\nDer PC muss dafür an sein. Protokoll: auto.log im Programmdatenordner.");
            else Ui.Fehler(H.Fenster, "Aufgabe", text.Length > 0 ? text : "Fehler");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Ui.Fehler(H.Fenster, "Aufgabe", $"Nicht möglich: {e.Message}"); }
    }

    private void AufgabeEntfernen()
    {
        try
        {
            var (code, text) = Schtasks("/Delete", "/TN", Aufgabe, "/F");
            Ui.Info(H.Fenster, "Aufgabe", code == 0 ? "Entfernt." : text);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Ui.Fehler(H.Fenster, "Aufgabe", e.Message); }
    }

    // ------------------------------------------------------------------ Datensicherung

    private void SicherungAnzeigen(string? text = null)
    {
        var ordner = S.Daten.Einstellung("backup_ordner") is { Length: > 0 } o ? o : Sicherung.StandardOrdner();
        _sichInfo.Text = text ?? (Sicherung.Letzte(ordner) is { } p ? $"Letzte Sicherung: {File.GetLastWriteTime(p):dd.MM.yyyy HH:mm}" : "Noch keine Sicherung vorhanden.");
    }

    private async void SicherungStarten(bool manuell = false)
    {
        var d = S.Daten;
        if (manuell)
        {
            if (!SicherungLesen()) return;
            d.EinstellungenSpeichern();
        }
        if (_sichertGerade) return;
        var ziel = d.Einstellung("backup_ordner") is { Length: > 0 } o ? o : Sicherung.StandardOrdner();
        Sicherung.Quelle[] quellen = [new(Programm.DatenName, d.Ordner, J.Haken(d.Einstellungen, "backup_fotos") ? [] : ["Fotos"])];
        var behalten = int.TryParse(d.Einstellung("backup_anzahl"), out var b) ? b : 14;
        var heute = DateTime.Today.ToString("yyyy-MM-dd");
        _sichertGerade = true;
        SicherungAnzeigen("Sicherung läuft …");
        try
        {
            var (pfad, n, weg) = await H.Hintergrund(() => Sicherung.Sichern(ziel, quellen, behalten));
            d.EinstellungSetzen("backup_last", heute);
            d.EinstellungSetzen("backup_fehler", "");
            d.EinstellungenSpeichern();
            SicherungAnzeigen();
            H.Status($"Datensicherung erstellt: {Path.GetFileName(pfad)} ({n} Dateien" + (weg.Count > 0 ? $", {weg.Count} alte gelöscht)" : ")"));
            if (manuell) Ui.Info(H.Fenster, "Datensicherung", $"Sicherung erstellt:\n{pfad}\n\n{n} Dateien.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SicherungAnzeigen($"Sicherung FEHLGESCHLAGEN: {e.Message}");
            H.Status($"Datensicherung fehlgeschlagen: {e.Message}");
            if (manuell || d.Einstellung("backup_fehler") != heute)
            {
                d.EinstellungSetzen("backup_fehler", heute);
                Ui.Warnung(H.Fenster, "Datensicherung", $"Die Datensicherung ist fehlgeschlagen:\n{e.Message}\n\nOrdner: {ziel}\n(z. B. externe Platte nicht angeschlossen)");
            }
        }
        finally
        {
            _sichertGerade = false;
        }
    }

    /// <summary>Jede Minute: fällige Datensicherung starten (auto_tick).</summary>
    public void Minute(DateTime jetzt)
    {
        if (Sicherung.Faellig(S.Daten.Einstellungen, jetzt) && S.Daten.Einstellung("backup_fehler") != jetzt.ToString("yyyy-MM-dd")) SicherungStarten();
    }
}
