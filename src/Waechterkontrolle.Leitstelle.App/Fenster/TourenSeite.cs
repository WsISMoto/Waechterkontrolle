using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Waechterkontrolle.Leitstelle.Core;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>Reiter „Touren“: Touren anlegen, Objekte zuordnen, ver-/aufschließen markieren, Tagestouren freigeben.</summary>
public sealed class TourenSeite : Seite
{
    private readonly ListBox _liste = new() { Width = 260, MinHeight = 200 };
    private readonly ListBox _verfuegbar = new() { SelectionMode = SelectionMode.Extended };
    private readonly ListBox _inTour = new() { SelectionMode = SelectionMode.Extended };
    private readonly TextBox _name = Feld(240);
    private readonly ComboBox _art = new() { Width = 120 };
    private readonly ComboBox _gruppe = new() { Width = 140, IsEditable = true };
    private readonly ComboBox _sort = new() { Width = 150 };
    private readonly CheckBox _nurFehlend = Haken("nur noch nicht (voll) geplante zeigen");
    private readonly TextBlock _info = Ui.Hinweis("");
    private readonly Dictionary<string, CheckBox> _wochentage = PlanerKonstanten.Tage.ToDictionary(d => d, d => new CheckBox { Content = d, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
    private List<string> _ids = [];
    private List<string> _verfuegbarIds = [];
    private JsonObject? _aktuell;
    private bool _fuelle;

    public TourenSeite(IHaupt haupt) : base(haupt)
    {
        var wurzel = new DockPanel();

        var links = new DockPanel { Width = 270, Margin = new Thickness(0, 0, 14, 0) };
        var lk = new StackPanel();
        DockPanel.SetDock(lk, Dock.Bottom);
        lk.Children.Add(Block(Ui.Knopf("📅 Touren freigeben …", (_, _) => TagestourenFreigeben(), primaer: true)));
        foreach (var (t, a) in new (string, Action)[] { ("＋ Neue Tour", NeueTour), ("Duplizieren", Duplizieren), ("Löschen", Loeschen),
                     ("➕ Zusatzobjekt (befristet) …", ZusatzObjekt), ("Ein Klick: Tour aus Gruppe …", AusGruppe), ("Ein Klick: Tour mit allen Objekten", AlleObjekte), ("Admin-Änderungen der App anzeigen …", AdminZeigen) })
            lk.Children.Add(Block(Ui.Knopf(t, (_, _) => a())));
        links.Children.Add(lk);
        var kopfL = Ui.Beschriftung("Touren");
        DockPanel.SetDock(kopfL, Dock.Top);
        links.Children.Add(kopfL);
        links.Children.Add(_liste);
        DockPanel.SetDock(links, Dock.Left);
        wurzel.Children.Add(links);

        var tageZeile = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in _wochentage.Values) { c.SetResourceReference(Control.ForegroundProperty, "Wk.Text"); tageZeile.Children.Add(c); }
        var oben = Umbruch(Gruppe("Name", _name), Gruppe("Art", _art), Gruppe("Tourensatz", _gruppe), Gruppe("Fester Wochenplan (leer = nur nach Freigabe)", tageZeile),
            Ui.Knopf("Speichern & veröffentlichen", (_, _) => Speichern(), primaer: true), Ui.Knopf("IDs eingeben …", (_, _) => IdsEingeben()), Ui.Knopf("Touren importieren …", (_, _) => Importieren()));
        DockPanel.SetDock(oben, Dock.Top);
        wurzel.Children.Add(oben);
        DockPanel.SetDock(_info, Dock.Bottom);
        _info.Margin = new Thickness(0, 6, 0, 0);
        wurzel.Children.Add(_info);

        var mitte = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        mitte.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mitte.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mitte.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var a1 = new DockPanel();
        var kopf1 = new StackPanel();
        DockPanel.SetDock(kopf1, Dock.Top);
        kopf1.Children.Add(Ui.Beschriftung("Verfügbare Objekte"));
        kopf1.Children.Add(Ui.Hinweis("✔ voll geplant · ◐ teilweise · ✖ fehlt noch · Doppelklick = hinzufügen"));
        _sort.ItemsSource = new[] { "Nummer", "Name", "Fehlt zuerst", "Manuell" };
        _sort.SelectedItem = S.Daten.Einstellung("touren_sortierung") is { Length: > 0 } sg && _sort.Items.Contains(sg) ? sg : "Nummer";
        _sort.SelectionChanged += (_, _) => { if (_fuelle) return; S.Daten.EinstellungSetzen("touren_sortierung", (string)_sort.SelectedItem); S.Daten.EinstellungenSpeichern(); Neu(); };
        var sortZeile = Gruppe("Sortierung", _sort);
        sortZeile.Margin = new Thickness(0, 4, 0, 0);
        kopf1.Children.Add(sortZeile);
        kopf1.Children.Add(_nurFehlend);
        a1.Children.Add(kopf1);
        a1.Children.Add(_verfuegbar);
        mitte.Children.Add(a1);
        var knoepfe = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
        foreach (var (t, a, abstand) in new (string, Action, double)[] { ("→", Hinzufuegen, 4), ("←", Entfernen, 4), ("🔒", () => Markieren('!'), 18), ("🔓", () => Markieren('+'), 4), ("↑", () => Bewegen(-1), 18), ("↓", () => Bewegen(1), 4) })
        {
            var k = Ui.Knopf(t, (_, _) => a(), breite: 44);
            k.Margin = new Thickness(0, abstand, 0, 4);
            knoepfe.Children.Add(k);
        }
        Grid.SetColumn(knoepfe, 1);
        mitte.Children.Add(knoepfe);
        var b1 = new DockPanel();
        var kopf2 = new StackPanel();
        DockPanel.SetDock(kopf2, Dock.Top);
        kopf2.Children.Add(Ui.Beschriftung("Objekte in der Tour"));
        kopf2.Children.Add(Ui.Hinweis("Reihenfolge = Fahrreihenfolge · 🔒 = diese Tour verschließt · 🔓 = diese Tour schließt auf (an welchen Tagen: Tagesplan des Objekts) · Doppelklick = Info für den Fahrer", 640));
        b1.Children.Add(kopf2);
        b1.Children.Add(_inTour);
        Grid.SetColumn(b1, 2);
        mitte.Children.Add(b1);
        wurzel.Children.Add(mitte);
        Content = wurzel;

        _art.ItemsSource = PlanerKonstanten.TourArten;
        _art.SelectedIndex = 0;
        _art.SelectionChanged += (_, _) => { if (!_fuelle) Neu(); };
        _nurFehlend.Click += (_, _) => Neu();
        _gruppe.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => { if (!_fuelle) Neu(); }));
        _liste.SelectionChanged += (_, _) => { if (!_fuelle) Laden(); };
        _verfuegbar.MouseDoubleClick += (_, _) => Hinzufuegen();
        _inTour.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject quelle && ItemsControl.ContainerFromElement(_inTour, quelle) is ListBoxItem zeile)
                InfoBearbeiten(_inTour.ItemContainerGenerator.IndexFromContainer(zeile));
        };
    }

    private static FrameworkElement Block(Button k)
    {
        k.Margin = new Thickness(0, 2, 0, 2);
        k.HorizontalAlignment = HorizontalAlignment.Stretch;
        return k;
    }

    public override void Aktualisieren(Aenderung was)
    {
        if ((was & (Aenderung.Stammdaten | Aenderung.Config)) == 0) return;
        Neu();
    }

    public override void Gezeigt() => Aktualisieren(Aenderung.Alles);

    private static string TageText(JsonObject tour) => string.Join(", ", J.Liste(tour, "tage").Select(x => $"{x[8..]}.{x[5..7]}."));

    private string Etikett(string oid) =>
        S.Daten.Objekte.FirstOrDefault(o => J.Text(o, "id") == oid) is { } o ? $"{oid} – {J.Text(o, "name")}" : $"{oid} (gelöscht)";

    private static TextBlock Zeile(string text, string? farbe = null)
    {
        var t = new TextBlock { Text = text };
        if (farbe is not null) t.SetResourceReference(TextBlock.ForegroundProperty, farbe);
        return t;
    }

    private static string Natuerlich(string id) => System.Text.RegularExpressions.Regex.Replace(id, @"\d+", m => m.Value.PadLeft(12, '0'));

    /// <summary>Verfügbare Objekte in der gewählten Reihenfolge (wie unter Verwaltung → Objekte; „Manuell“ = dortige Reihenfolge).</summary>
    private IEnumerable<(JsonObject Objekt, int Geplant, int Soll, string Touren)> Sortiert(List<(JsonObject Objekt, int Geplant, int Soll, string Touren)> z)
    {
        string Id((JsonObject Objekt, int Geplant, int Soll, string Touren) r) => Natuerlich(J.Text(r.Objekt, "id"));
        var reihenfolge = S.Daten.Einstellung("objekte_reihenfolge").Split('|', StringSplitOptions.RemoveEmptyEntries).ToList();
        return (_sort.SelectedItem as string) switch
        {
            "Name" => z.OrderBy(r => J.Text(r.Objekt, "name"), StringComparer.CurrentCultureIgnoreCase).ThenBy(Id, StringComparer.Ordinal),
            "Fehlt zuerst" => z.OrderBy(r => r.Geplant == 0 ? 0 : r.Geplant < r.Soll ? 1 : 2).ThenBy(Id, StringComparer.Ordinal),
            "Manuell" => z.OrderBy(r => { var i = reihenfolge.IndexOf(J.Text(r.Objekt, "id")); return i < 0 ? int.MaxValue : i; }).ThenBy(Id, StringComparer.Ordinal),
            _ => z.OrderBy(Id, StringComparer.Ordinal),
        };
    }

    private void Neu()
    {
        _fuelle = true;
        var gewaehlt = _liste.SelectedIndex;
        var gtext = _gruppe.Text;
        _gruppe.ItemsSource = S.Daten.Touren.Select(t => J.Text(t, "gruppe")).Where(g => g.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        _gruppe.Text = gtext;
        _liste.Items.Clear();
        var heute = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var t in S.Daten.Touren)
        {
            if (Tagestouren.IstTagestour(t))
                _liste.Items.Add(Zeile($"📅 {J.Text(t, "name")}{(J.Text(t, "besetzung").Length > 0 ? "  " + TageText(t) : "")}  [{J.Liste(t, "objekte").Count} Stopps]", string.CompareOrdinal(heute, J.Liste(t, "tage").Max(StringComparer.Ordinal)) <= 0 ? "Wk.Ok" : "Wk.TextGedimmt"));
            else
                _liste.Items.Add(Zeile($"{J.Text(t, "name")}{(J.Text(t, "gruppe") is { Length: > 0 } gr ? $" ⟨{gr}⟩" : "")}  [{J.Liste(t, "objekte").Count} Stopps]" + (J.Liste(t, "wochentage").Count > 0 ? $"  ⟳ {Tagesplan.TageKurz(J.Liste(t, "wochentage"))}" : "")));
        }
        if (gewaehlt >= 0 && gewaehlt < _liste.Items.Count) _liste.SelectedIndex = gewaehlt;
        _fuelle = false;

        var art = _art.SelectedItem as string ?? PlanerKonstanten.TourArten[0];
        // Eine freigegebene Tagestour zählt nicht zur Planung (sie ist eine Kopie der Vorlagen) – sonst würde sie doppelt gezählt (7/4 statt 4/4)
        var tagesTour = _aktuell is not null && Tagestouren.IstTagestour(_aktuell);
        var zeilen = Planung.Berechnen(S.Daten.Objekte, S.Daten.Touren, "", art, tagesTour ? null : _ids, _aktuell is null ? null : J.Text(_aktuell, "id"), liveName: _name.Text, gruppe: _gruppe.Text);
        _verfuegbar.Items.Clear();
        _verfuegbarIds = [];
        int fehlt = 0, teil = 0, ok = 0;
        foreach (var (o, got, soll, touren) in Sortiert(zeilen))
        {
            string mark, farbe;
            if (got == 0) { mark = "✖"; farbe = "Wk.Alarm"; fehlt++; }
            else if (got < soll) { mark = "◐"; farbe = "Wk.Warnung"; teil++; }
            else { mark = "✔"; farbe = "Wk.Ok"; ok++; }
            if (_nurFehlend.IsChecked == true && got >= soll) continue;
            _verfuegbarIds.Add(J.Text(o, "id"));
            _verfuegbar.Items.Add(Zeile($"{mark} [{got}/{soll}]  {Etikett(J.Text(o, "id"))}" + (got > 1 ? $"   ({touren})" : ""), farbe));
        }
        var planText = $"Planung {art}: {ok} voll geplant, {teil} teilweise, {fehlt} noch nicht geplant";

        var gew = _inTour.SelectedItems.Count > 0 ? _inTour.Items.IndexOf(_inTour.SelectedItem) : -1;
        _inTour.Items.Clear();
        var gesehen = new Dictionary<string, int>();
        var basis = _ids.Select(e => Marken.Split(e).Id).ToList();
        foreach (var e in _ids)
        {
            var (oid, zu, auf) = Marken.Split(e);
            gesehen[oid] = gesehen.GetValueOrDefault(oid) + 1;
            var n = basis.Count(x => x == oid);
            var o = S.Daten.Objekte.FirstOrDefault(x => J.Text(x, "id") == oid);
            var plan = o is null ? [] : Tagesplan.Plan(o);
            var arten = plan.Select(x => J.Text(x, "art")).ToHashSet();
            var sperre = "";
            if (zu) sperre += "   🔒 VERSCHLIESSEN" + (arten.Contains("zu") ? " (Tage laut Tagesplan)" : plan.Count > 0 ? " (laut Tagesplan nie!)" : "");
            if (auf) sperre += "   🔓 AUFSCHLIESSEN" + (arten.Contains("auf") ? " (Tage laut Tagesplan)" : plan.Count > 0 ? " (laut Tagesplan nie!)" : "");
            if (plan.Count > 0 && gesehen[oid] == 1) sperre += $"   📅 {Tagesplan.Kurz(o)}";
            if (Marken.Info(e) is { Length: > 0 } info) sperre = $"   ℹ {info}{sperre}";
            _inTour.Items.Add(Zeile(Etikett(oid) + (n > 1 ? $"   (Stopp {gesehen[oid]} von {n})" : "") + sperre));
        }
        if (gew >= 0 && gew < _inTour.Items.Count) _inTour.SelectedIndex = gew;
        var mehr = string.Join(", ", basis.Distinct().Select(o => (o, n: basis.Count(x => x == o))).Where(p => p.n > 1).Select(p => $"{p.o}: {p.n}×"));
        var nv = _ids.Count(e => Marken.Split(e).Zu);
        var na = _ids.Count(e => Marken.Split(e).Auf);
        _info.Text = $"{basis.Count} Stopps, {basis.Distinct().Count()} verschiedene Objekte" + (mehr.Length > 0 ? $"   |   mehrfach: {mehr}" : "") + (nv > 0 ? $"   |   {nv}× verschließen" : "") + (na > 0 ? $"   |   {na}× aufschließen" : "") + $"\n{planText}";
    }

    private void Laden()
    {
        if (_liste.SelectedIndex < 0 || _liste.SelectedIndex >= S.Daten.Touren.Count) return;
        _aktuell = S.Daten.Touren[_liste.SelectedIndex];
        _name.Text = J.Text(_aktuell, "name");
        _fuelle = true;
        _art.SelectedItem = J.Text(_aktuell, "art") is { Length: > 0 } a ? a : PlanerKonstanten.TourArten[0];
        _gruppe.Text = J.Text(_aktuell, "gruppe");
        var fest = J.Liste(_aktuell, "wochentage");
        foreach (var (d, c) in _wochentage) c.IsChecked = fest.Contains(d);
        _fuelle = false;
        _ids = Marken.AusTour(_aktuell);
        Neu();
    }

    private void NeueTour()
    {
        _aktuell = null;
        _fuelle = true;
        _liste.SelectedIndex = -1;
        _art.SelectedIndex = 0;
        _gruppe.Text = "";
        foreach (var c in _wochentage.Values) c.IsChecked = false;
        _fuelle = false;
        _name.Text = "Neue Tour";
        _ids = [];
        Neu();
    }

    private void Hinzufuegen()
    {
        foreach (var i in _verfuegbar.SelectedItems.Cast<object>().Select(x => _verfuegbar.Items.IndexOf(x)).Order())
            _ids.Add(_verfuegbarIds[i]);   // auch mehrfach: jede Auswahl ist ein weiterer Stopp
        Neu();
    }

    private IEnumerable<int> Gewaehlte() => _inTour.SelectedItems.Cast<object>().Select(x => _inTour.Items.IndexOf(x)).Order().ToList();

    private void Entfernen()
    {
        foreach (var i in Gewaehlte().Reverse()) _ids.RemoveAt(i);
        Neu();
    }

    private void Markieren(char zeichen)
    {
        var sel = Gewaehlte().ToList();
        foreach (var i in sel) _ids[i] = Marken.Toggle(_ids[i], zeichen);
        Neu();
        foreach (var i in sel) _inTour.SelectedItems.Add(_inTour.Items[i]);
    }

    /// <summary>Doppelklick auf einen Stopp: Info für den Fahrer, gilt nur für diesen Stopp dieser Tour.</summary>
    private void InfoBearbeiten(int i)
    {
        if (i < 0 || i >= _ids.Count) return;
        var dauer = _aktuell is not null && Tagestouren.IstTagestour(_aktuell)
            ? $"Gilt nur an diesem Stopp und nur für die freigegebenen Tage ({TageText(_aktuell)})."
            : "Gilt nur an diesem Stopp, aber bei jeder Fahrt dieser Tour, bis die Info gelöscht wird. Nur für eine Nacht: in der freigegebenen Tagestour (📅) eintragen.";
        var r = EingabeDialog.Fragen(H.Fenster, "Info für den Fahrer", [new("info", Etikett(Marken.Split(_ids[i]).Id), Marken.Info(_ids[i]), EingabeArt.Mehrzeilig, Breite: 380, Zeilen: 3,
            Hinweis: "z. B. „Hier aufteilen“ oder „Haus bewohnt“ – leer = keine Info")], dauer, "Übernehmen");
        if (r is null) return;
        _ids[i] = Marken.MitInfo(_ids[i], r["info"]);
        Neu();
        _inTour.SelectedIndex = i;
        H.Status("Info eingetragen – „Speichern & veröffentlichen“ nicht vergessen");
    }

    private void Bewegen(int d)
    {
        var s = Gewaehlte().ToList();
        if (s.Count != 1) return;
        var (i, j) = (s[0], s[0] + d);
        if (j < 0 || j >= _ids.Count) return;
        (_ids[i], _ids[j]) = (_ids[j], _ids[i]);
        Neu();
        _inTour.SelectedIndex = j;
    }

    private void IdsEingeben()
    {
        var dlg = new IdsDialog(H.Fenster, string.Join(", ", _ids.Select(e => Marken.MitInfo(e, ""))), id => S.Daten.Objekte.FirstOrDefault(o => J.Text(o, "id") == id) is { } ob ? J.Text(ob, "name") : "");
        if (dlg.ShowDialog() != true || dlg.Text is not { } text) return;
        var (ids, unbekannt) = Marken.ParseEintraege(text, S.Daten.Objekte.Select(o => J.Text(o, "id")));
        if (unbekannt.Count > 0 && !Ui.Frage(H.Fenster, "Unbekannte IDs", "Diese IDs gibt es nicht in der Objektliste und werden übersprungen:\n\n" + string.Join(", ", unbekannt) + "\n\nTrotzdem übernehmen?")) return;
        _ids = Marken.InfosUebernehmen(_ids, ids);
        Neu();
    }

    private void Speichern()
    {
        var name = _name.Text.Trim();
        if (name.Length == 0) { Ui.Fehler(H.Fenster, "Tour", "Bitte einen Namen eingeben."); return; }
        var fest = PlanerKonstanten.Tage.Where(d => _wochentage[d].IsChecked == true).ToList();
        if (_aktuell is not null && Tagestouren.IstTagestour(_aktuell) && fest.Count > 0)
        {
            Ui.Fehler(H.Fenster, "Tour", "Eine freigegebene Tagestour gilt schon für feste Daten – bitte keine Wochentage ankreuzen.");
            return;
        }
        if (_aktuell is null)
        {
            _aktuell = new JsonObject { ["id"] = Marken.NeueTourId(), ["revier"] = "" };
            S.Daten.Touren.Add(_aktuell);
        }
        var (ids, zu, auf) = Marken.InTour(_ids);
        _aktuell["name"] = name;
        _aktuell["art"] = _art.SelectedItem as string ?? PlanerKonstanten.TourArten[0];
        if (_gruppe.Text.Trim().Length > 0) _aktuell["gruppe"] = _gruppe.Text.Trim(); else _aktuell.Remove("gruppe");
        if (fest.Count > 0) _aktuell["wochentage"] = new JsonArray(fest.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
        else _aktuell.Remove("wochentage");
        _aktuell["objekte"] = new JsonArray(ids.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
        _aktuell["verschluss"] = new JsonArray(zu.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
        _aktuell["aufschluss"] = new JsonArray(auf.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
        Marken.InfosSetzen(_aktuell, _ids);
        H.Veroeffentlichen();   // aktualisiert auch die Warnung „in keiner Tour markiert“ bei den Objekten
    }

    private void Importieren()
    {
        var dlg = new OpenFileDialog { Title = "CSV mit Touren (Tour;Revier;Objekte – Revier darf leer sein)", Filter = "CSV|*.csv|Alle Dateien|*.*" };
        if (dlg.ShowDialog(H.Fenster) != true) return;
        try
        {
            var (t, o) = Stammdaten.ImportTourenCsv(dlg.FileName, S.Daten.Objekte, S.Daten.Touren);
            Ui.Info(H.Fenster, "Import", $"{t} Touren neu, {o} neue Objekte (ohne Namen – bitte im Tab Objekte ergänzen).");
            H.Veroeffentlichen();
        }
        catch (Exception e) when (e is PlanerFehler or IOException or FormatException or UnauthorizedAccessException)
        {
            Ui.Fehler(H.Fenster, "Import", e.Message);
        }
    }

    private void Duplizieren()
    {
        if (_aktuell is null) return;
        var t = (JsonObject)_aktuell.DeepClone();
        t["id"] = Marken.NeueTourId();
        t["name"] = J.Text(_aktuell, "name") + " (Kopie)";
        t.Remove("zuletzt");
        S.Daten.Touren.Add(t);
        H.Veroeffentlichen();
    }

    private void Loeschen()
    {
        if (_aktuell is null || !Ui.Frage(H.Fenster, "Löschen", $"Tour '{J.Text(_aktuell, "name")}' löschen?")) return;
        S.Daten.Touren.Remove(_aktuell);
        NeueTour();
        H.Veroeffentlichen();
    }

    private void TourErzeugen(string name, IEnumerable<string> ids)
    {
        var t = new JsonObject { ["id"] = Marken.NeueTourId(), ["name"] = name, ["revier"] = "", ["objekte"] = new JsonArray(ids.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()) };
        S.Daten.Touren.Add(t);
        H.Veroeffentlichen();
        _liste.SelectedIndex = S.Daten.Touren.Count - 1;
    }

    private void AusGruppe()
    {
        var gruppen = S.Daten.Objekte.Select(o => J.Text(o, "gruppe")).Where(g => g.Length > 0).Distinct().Order(StringComparer.Ordinal).ToList();
        if (gruppen.Count == 0) { Ui.Info(H.Fenster, "Gruppe", "Keine Objekte mit Gruppe vorhanden (Feld 'Gruppe' im Objekt eintragen)."); return; }
        var r = EingabeDialog.Fragen(H.Fenster, "Tour aus Gruppe", [new("gruppe", "Gruppe", gruppen[0], EingabeArt.Auswahl, gruppen, Breite: 240)], okText: "Tour anlegen");
        if (r is null) return;
        TourErzeugen(r["gruppe"], S.Daten.Objekte.OrderBy(o => J.Text(o, "id"), StringComparer.Ordinal).Where(o => J.Text(o, "gruppe") == r["gruppe"]).Select(o => J.Text(o, "id")));
    }

    /// <summary>Kurzfristiges Objekt direkt in die Tour: ID, Wachbuch, Kontrollen je Tour und „bis“ – danach fällt es automatisch heraus.</summary>
    private void ZusatzObjekt()
    {
        var art = _art.SelectedItem as string ?? PlanerKonstanten.TourArten[0];
        var r = EingabeDialog.Fragen(H.Fenster, "Zusatzobjekt in diese Tour", [
            new("id", "ID", Zusatzobjekt.NaechsteId(S.Daten.Objekte), Breite: 120),
            new("name", "Name", "", Breite: 380),
            new("adresse", "Adresse", "", Breite: 380),
            new("wachbuch", "Wachbuch (Objekt-Nr.)", "", Breite: 140, Hinweis: "in welches Wachbuch die Kontrollen gehören – leer = eigenes Wachbuch"),
            new("kontrollen", $"Kontrollen je Tour ({art})", "1", Breite: 80),
            new("bis", "Zusätzlich anfahren bis (einschließlich)", DateTime.Today.AddDays(7).ToString("dd.MM.yyyy"), Breite: 120, Hinweis: "TT.MM.JJJJ – danach verschwindet es automatisch aus den Touren"),
            new("hinweis", "Hinweis für die Fahrer", "", EingabeArt.Mehrzeilig, Breite: 380, Zeilen: 2),
        ], "Ein befristetes Objekt für diese Tour. Für etwas Längerfristiges bitte unter „Objekte“ anlegen.", "Hinzufügen",
        w =>
        {
            try { Zusatzobjekt.Erzeugen(S.Daten.Objekte, w["id"], w["name"], w["adresse"], w["wachbuch"], int.TryParse(w["kontrollen"], out var k) ? k : 0, art, Tagesplan.Datum(w["bis"]) ?? DateTime.MinValue, "", w["hinweis"]); return null; }
            catch (PlanerFehler e) { return e.Message; }
            catch (FormatException) { return "Datum bitte als TT.MM.JJJJ eintragen."; }
        });
        if (r is null) return;
        var o = Zusatzobjekt.Erzeugen(S.Daten.Objekte, r["id"], r["name"], r["adresse"], r["wachbuch"], int.Parse(r["kontrollen"]), art, Tagesplan.Datum(r["bis"])!.Value, "", r["hinweis"]);
        S.Daten.Objekte.Add(o);
        _ids.Add(J.Text(o, "id"));
        Neu();
        H.Status($"Zusatzobjekt {J.Text(o, "id")} in der Tour – „Speichern & veröffentlichen“ nicht vergessen");
    }

    private void AlleObjekte() => TourErzeugen("Alle Objekte", S.Daten.Objekte.OrderBy(o => J.Text(o, "id"), StringComparer.Ordinal).Select(o => J.Text(o, "id")));

    private void TagestourenFreigeben()
    {
        var dlg = new TagestourenDialog(H.Fenster, S.Daten.Touren);
        if (dlg.ShowDialog() != true || dlg.Freigegeben is not { } n) return;
        S.Daten.Config["tagestouren"] = true;
        H.Veroeffentlichen();
        H.Status($"{n} Tagestour(en) freigegeben");
    }

    private async void AdminZeigen()
    {
        if (H.Dav() is not { } dav) return;
        try
        {
            var res = await H.Hintergrund(() => Stammdaten.AdminBefehle(dav));
            if (res.Count == 0) { Ui.Info(H.Fenster, "Admin-Änderungen", "Keine Änderungen in den letzten 20 Stunden."); return; }
            var txt = string.Join("\n", res.Select(b => Stammdaten.BefehlText(b, S.Daten.Objekte, S.Daten.Touren)));
            if (!Ui.Frage(H.Fenster, "Admin-Änderungen (letzte 20 Std)", txt + "\n\nDiese Änderungen jetzt verwerfen?\n(Die Handys zeigen danach wieder die Touren von hier.)")) return;
            await H.Hintergrund(() => { Stammdaten.AdminBefehleLoeschen(dav); return 0; });
            H.Status("Admin-Änderungen verworfen");
        }
        catch (Exception e) when (e is PlanerFehler or IOException or HttpRequestException)
        {
            Ui.Fehler(H.Fenster, "Admin-Änderungen", e.Message);
        }
    }
}
