using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Qr;
using Waechterkontrolle.Leitstelle.Core.Wachbuch;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>Reiter „Objekte“: Stammdaten der Objekte, Tagesplan, Sonderaufträge, Besonderheiten, Hausverbote, QR-Aufkleber.</summary>
public sealed class ObjekteSeite : Seite
{
    private readonly DataGrid _tabelle;
    private readonly ComboBox _sort = new() { Width = 120 };

    public ObjekteSeite(IHaupt haupt) : base(haupt)
    {
        QrStandAnlegen();
        var wurzel = new DockPanel();
        var leiste = Umbruch(
            Ui.Knopf("＋ Neu", (_, _) => Neu(), primaer: true), Ui.Knopf("Bearbeiten", (_, _) => Bearbeiten()), Ui.Knopf("Löschen", (_, _) => Loeschen()),
            Ui.Knopf("Mehrere ändern …", (_, _) => Mehrere()), Ui.Knopf("📅 Tagesplan anzeigen …", (_, _) => new TagesUebersicht(H).ShowDialog()),
            Ui.Knopf("🗓 Tagesplan bearbeiten …", (_, _) => PlanBearbeiten()), Ui.Knopf("📋 Tagesplan-Liste einfügen …", (_, _) => PlanImport()),
            Ui.Knopf("🔒 Sonderauftrag …", (_, _) => Sonder()), Ui.Knopf("⚠ Besonderheiten …", (_, _) => BesonderheitenOeffnen()),
            Ui.Knopf("🚫 Hausverbote …", (_, _) => HausverboteOeffnen()), Ui.Knopf("📄 PDF-Unterlagen …", (_, _) => DokumenteOeffnen()), Ui.Knopf("CSV importieren …", (_, _) => CsvImport()),
            Ui.Knopf("Neue IDs der Fahrer übernehmen", (_, _) => Uebernehmen()), Ui.Knopf("QR → PDF (Etiketten 99×42)", (_, _) => QrPdf(false)), Ui.Knopf("QR → PDF nur neue/geänderte", (_, _) => QrPdf(true)), Ui.Knopf("QR → PDF alle Kontrollpunkte", (_, _) => QrPdf(false, alle: true)),
            Ui.Knopf("Kunden-Link (Wachbuch) …", (_, _) => KundenLink()));
        DockPanel.SetDock(leiste, Dock.Top);
        wurzel.Children.Add(leiste);
        _sort.ItemsSource = new[] { "Nummer", "Name", "Manuell" };
        _sort.SelectedItem = S.Daten.Einstellung("objekte_sortierung") is { Length: > 0 } sg && _sort.Items.Contains(sg) ? sg : "Nummer";
        _sort.SelectionChanged += (_, _) => { S.Daten.EinstellungSetzen("objekte_sortierung", (string)_sort.SelectedItem); S.Daten.EinstellungenSpeichern(); Neu_(); };
        var sortLeiste = Umbruch(Gruppe("Sortierung", _sort), Ui.Knopf("▲ Nach oben", (_, _) => Verschieben(-1)), Ui.Knopf("▼ Nach unten", (_, _) => Verschieben(1)));
        DockPanel.SetDock(sortLeiste, Dock.Top);
        wurzel.Children.Add(sortLeiste);
        var hinweis = Ui.Hinweis("Doppelklick auf eine Zeile = bearbeiten · Strg/Umschalt + Klick = mehrere markieren · Soll mit 📅 = automatisch aus dem Tagesplan berechnet");
        hinweis.Margin = new Thickness(0, 6, 0, 0);
        DockPanel.SetDock(hinweis, Dock.Bottom);
        wurzel.Children.Add(hinweis);
        var (rahmen, tabelle) = Ui.Baum([("ID", 80), ("Name", 200), ("Adresse", 240), ("Soll N/T", 90), ("📅 Tagesplan", 260), ("Sonderobjekt bis", 125), ("E-Mail", 190), ("Gruppe", 90), ("Kontrollpunkte", 110), ("Feste Zeiten", 130), ("Wachkraft vor Ort von–bis", 125), ("Hinweis", 240)], "Hinweis");
        _tabelle = tabelle;
        _tabelle.MouseDoubleClick += (_, _) => Bearbeiten();
        wurzel.Children.Add(rahmen);
        Content = wurzel;
    }

    public override void Aktualisieren(Aenderung was)
    {
        if ((was & (Aenderung.Stammdaten | Aenderung.Config)) != 0) Neu_();
    }

    public override void Gezeigt() => Neu_();

    public void BesonderheitenOeffnen() => new BesonderheitenFenster(H).ShowDialog();

    private void DokumenteOeffnen()
    {
        var sel = Markierte();
        if (sel.Count != 1) { Ui.Info(H.Fenster, "PDF-Unterlagen", "Bitte genau ein Objekt in der Liste markieren."); return; }
        var oid = sel.First();
        var name = S.Daten.Objekte.FirstOrDefault(o => J.Text(o, "id") == oid) is { } ob ? J.Text(ob, "name") : "";
        new ObjektdokumenteFenster(H, oid, name).ShowDialog();
    }

    private void HausverboteOeffnen()
    {
        if (!S.Daten.Objekte.Any(o => J.Haken(o, "hausverbote")) && S.Hausverbote.Count == 0)
        {
            Ui.Info(H.Fenster, "Hausverbote", "Hausverbote sind noch bei keinem Objekt eingeschaltet.\n\nObjekt markieren → Bearbeiten → Häkchen „Hausverbote führen“ setzen.\nDanach sehen die Fahrer bei diesem Objekt in der App den Knopf „Hausverbote“.");
            return;
        }
        new HausverboteFenster(H).ShowDialog();
    }

    // ------------------------------------------------------------------ Liste

    private void Neu_()
    {
        var auswahl = Markierte();
        var touren = S.Daten.Touren;
        var zeilen = new List<Ui.Zeile>();
        foreach (var o in Sortiert())
        {
            var bis = J.Text(o, "gueltig_bis");
            if (bis.Length > 0)
            {
                try { bis = Tagesplan.Datum(bis)!.Value.ToString("dd.MM.yyyy") + (Tagesplan.Aktiv(o) ? "" : " (abgelaufen)"); }
                catch (FormatException) { /* unlesbares Datum bleibt wie eingetragen stehen */ }
            }
            var fehlt = Tagesplan.OhneTour(o, touren);
            var plan = (fehlt.Count > 0 ? "⚠ " + string.Join("/", fehlt.Select(a => a == "zu" ? "🔒" : "🔓")) + " in keiner Tour · " : "") + Tagesplan.Kurz(o);
            zeilen.Add(new Ui.Zeile([J.Text(o, "id"), J.Text(o, "name"), J.Text(o, "adresse"),
                $"{Tagesplan.ObjSoll(o, "Nacht")}/{Tagesplan.ObjSoll(o, "Tag")}" + (Tagesplan.SollAutomatisch(o) ? " 📅" : ""), plan, bis, J.Text(o, "email"), J.Text(o, "gruppe"),
                J.ObjektListe(o["kontrollpunkte"]).Count.ToString(), string.Join(", ", J.ObjektListe(o["termine"]).Select(t => J.Text(t, "zeit"))),
                string.Join(", ", J.ObjektListe(o["zeitfenster"]).Select(f => J.Text(f, "von") + "–" + J.Text(f, "bis"))), J.Text(o, "hinweis").Replace("\n", " ")], null, J.Text(o, "id")));
        }
        _tabelle.ItemsSource = zeilen;
        foreach (var z in zeilen.Where(z => auswahl.Contains(z.Schluessel!))) _tabelle.SelectedItems.Add(z);
    }

    private static string Natuerlich(string id) => System.Text.RegularExpressions.Regex.Replace(id, @"\d+", m => m.Value.PadLeft(12, '0'));

    /// <summary>Objekte in der gewählten Reihenfolge: Nummer (137, 601, 1201 …), Name oder von Hand (nur auf diesem PC gemerkt).</summary>
    private List<JsonObject> Sortiert()
    {
        var alle = S.Daten.Objekte.ToList();
        var art = _sort.SelectedItem as string ?? "Nummer";
        IEnumerable<JsonObject> q = art switch
        {
            "Name" => alle.OrderBy(o => J.Text(o, "name"), StringComparer.CurrentCultureIgnoreCase).ThenBy(o => Natuerlich(J.Text(o, "id")), StringComparer.Ordinal),
            "Manuell" => alle.OrderBy(o => { var i = Reihenfolge().IndexOf(J.Text(o, "id")); return i < 0 ? int.MaxValue : i; }).ThenBy(o => Natuerlich(J.Text(o, "id")), StringComparer.Ordinal),
            _ => alle.OrderBy(o => Natuerlich(J.Text(o, "id")), StringComparer.Ordinal),
        };
        return [.. q];
    }

    private List<string> Reihenfolge() => [.. S.Daten.Einstellung("objekte_reihenfolge").Split('|', StringSplitOptions.RemoveEmptyEntries)];

    /// <summary>Markiertes Objekt eine Zeile nach oben/unten (schaltet auf „Manuell“).</summary>
    private void Verschieben(int richtung)
    {
        if (Markierte().FirstOrDefault() is not { } id) { Ui.Info(H.Fenster, "Objekte", "Bitte zuerst ein Objekt markieren."); return; }
        var liste = Sortiert().Select(o => J.Text(o, "id")).ToList();
        var i = liste.IndexOf(id);
        var j = i + richtung;
        if (i < 0 || j < 0 || j >= liste.Count) return;
        (liste[i], liste[j]) = (liste[j], liste[i]);
        S.Daten.EinstellungSetzen("objekte_reihenfolge", string.Join("|", liste));
        S.Daten.EinstellungSetzen("objekte_sortierung", "Manuell");
        S.Daten.EinstellungenSpeichern();
        if (_sort.SelectedItem as string != "Manuell") _sort.SelectedItem = "Manuell"; else Neu_();
    }

    private HashSet<string> Markierte() => [.. _tabelle.SelectedItems.OfType<Ui.Zeile>().Select(z => z.Schluessel!)];

    private JsonObject? Aktuelles(string id) => S.Daten.Objekte.FirstOrDefault(o => J.Text(o, "id") == id);

    private void Geaendert()
    {
        H.Veroeffentlichen();
        QrHinweis();
    }

    // ------------------------------------------------------------------ Formular

    private static string Ziffer(JsonObject o, string k, string std) => o[k] is null ? std : J.Text(o, k);

    private Dictionary<string, string>? Formular(JsonObject o, JsonObject? alt, out JsonObject extra)
    {
        var neu = o.Count == 0;
        var plan = Tagesplan.OhneAlte(o["plan"] as JsonArray);
        var soll = Tagesplan.SollAutomatisch(o);   // Soll aus dem Tagesplan: Felder leer (= automatisch); neues Objekt: 3 / 2 vorbelegt
        string D(string k) { try { return Tagesplan.Datum(J.Text(o, k)) is { } d ? d.ToString("dd.MM.yyyy") : ""; } catch (FormatException) { return J.Text(o, k); } }
        var felder = new List<EingabeFeld>
        {
            new("id", "ID (Identnummer)", J.Text(o, "id"), Breite: 160),
            new("name", "Name", J.Text(o, "name"), Breite: 420),
            new("adresse", "Adresse", J.Text(o, "adresse"), Breite: 420),
            new("email", "E-Mail Kunde", J.Text(o, "email"), Breite: 420),
            new("gruppe", "Gruppe", J.Text(o, "gruppe"), Breite: 200, Hinweis: "für Ein-Klick-Touren"),
            new("wachbuch", "Gemeinsames Wachbuch", J.Text(o, "wachbuch"), Breite: 140, Hinweis: "Objekt-Nr., z. B. 101 bei 101v/101a – leer = eigenes Wachbuch"),
            new("soll_nacht", "Soll je Nacht (Mo–So)", soll ? "" : Ziffer(o, "soll_nacht", "3"), Breite: 80, Hinweis: "leer = kein Soll (mit Tagesplan: automatisch)"),
            new("soll_tag", "Soll je Tag (Sa/So)", soll ? "" : Ziffer(o, "soll_tag", "2"), Breite: 80, Hinweis: "leer = kein Soll (mit Tagesplan: automatisch)"),
            new("gueltig_von", "Sonderobjekt gültig von", D("gueltig_von"), Breite: 120, Hinweis: "TT.MM.JJJJ, leer = immer"),
            new("gueltig_bis", "Sonderobjekt gültig bis", D("gueltig_bis"), Breite: 120, Hinweis: "TT.MM.JJJJ – danach verschwindet es aus der Planung"),
            new("max_minuten", "Maximale Dauer Rundgang (Min.)", J.Text(o, "max_minuten") is "0" ? "" : J.Text(o, "max_minuten"), Breite: 80, Hinweis: "leer = keine Grenze. Bleibt der Fahrer länger, merkt er nichts; die Kontrolle erscheint in der Leitstelle als wichtiges Vorkommnis „Längere Verweildauer“."),
            new("hinweis", "Hinweis für die Fahrer", J.Text(o, "hinweis"), EingabeArt.Mehrzeilig, Breite: 460, Zeilen: 2, Hinweis: "erscheint beim Öffnen des Objekts, bleibt bis zum Löschen"),
            new("info", "Objekt-Info / Kurzanleitung", J.Text(o, "info"), EingabeArt.Mehrzeilig, Breite: 460, Zeilen: 2, Hinweis: "z. B. PIN Alarmanlage, Bedienung, Schlüssel – in der App nur über „Objekt-Info“ sichtbar"),
            new("kps", "Kontrollpunkte", Auswertung.KpLines(J.ObjektListe(o["kontrollpunkte"])), EingabeArt.Liste, Editor: () => new KontrollpunkteEditor(), Hinweis: "Pflicht: „alle“ oder die Nummern der Kontrollen, z. B. 1,3 – sonst „keine“. Eine leere ID wird automatisch vergeben."),
            new("termine", "Feste Kontrollzeiten", Tagesplan.TermineZeilen(J.ObjektListe(o["termine"]).Select(t => (J.Text(t, "zeit"), J.Liste(t, "tage")))), EingabeArt.Liste, Editor: () => new KontrollzeitenEditor(), Hinweis: "Kein Tag angekreuzt = täglich."),
            new("plan", "Tagesplan", Tagesplan.PlanZeilen(plan), EingabeArt.Mehrzeilig, Breite: 460, Zeilen: 3, Hinweis: "z. B. 3x K Mo-So · zu Mo-Fr · auf Mo-Fr – leer = kein Tagesplan (auch per Klick: „Tagesplan bearbeiten …“)"),
            new("fenster", "Wachkraft vor Ort von–bis", Tagesplan.ZeitfensterZeilen(J.ObjektListe(o["zeitfenster"]).Select(f => (J.Text(f, "von"), J.Text(f, "bis"), J.Liste(f, "tage")))), EingabeArt.Liste, Editor: () => new ZeitfensterEditor(), Hinweis: "Wann ist z. B. ein Pförtner oder Werkschutz vor Ort? Kein Tag angekreuzt = täglich."),
            new("hausverbote", "Hausverbote führen", J.Haken(o, "hausverbote") ? "1" : "0", EingabeArt.Haken, Hinweis: "Fahrer können in der App Hausverbote mit Fotos eintragen und nachsehen"),
        };
        var karte = new Dictionary<string, string>
        {
            ["id"] = "Stammdaten", ["name"] = "Stammdaten", ["adresse"] = "Stammdaten", ["email"] = "Stammdaten", ["gruppe"] = "Stammdaten", ["wachbuch"] = "Stammdaten",
            ["soll_nacht"] = "Kontrolle", ["max_minuten"] = "Kontrolle", ["soll_tag"] = "Kontrolle", ["kps"] = "Kontrolle", ["termine"] = "Kontrolle", ["plan"] = "Kontrolle", ["fenster"] = "Kontrolle",
            ["hinweis"] = "Hinweise", ["info"] = "Hinweise", ["hausverbote"] = "Hinweise", ["gueltig_von"] = "Hinweise", ["gueltig_bis"] = "Hinweise",
        };
        felder = [.. felder.Select(f => f with { Karte = karte.GetValueOrDefault(f.Name, "Stammdaten"), Breite = Math.Min(f.Breite, 400) })];
        JsonObject? ergebnis = null;
        var r = EingabeDialog.Fragen(H.Fenster, o.Count == 0 ? "Neues Objekt" : $"Objekt {J.Text(o, "id")}", felder, pruefen: w =>
        {
            try { ergebnis = Extra(w, alt); return null; }
            catch (FormatException e) { return $"Bitte prüfen: {e.Message}"; }
            catch (ArgumentException e) { return $"Bitte prüfen: {e.Message}"; }
        });
        extra = ergebnis ?? [];
        return r;
    }

    /// <summary>Zusatzfelder prüfen (Termine, Zeitfenster, Plan, Soll, Datum). FormatException bei Fehlern.</summary>
    private static JsonObject Extra(IReadOnlyDictionary<string, string> r, JsonObject? alt)
    {
        var aus = new JsonObject
        {
            ["termine"] = new JsonArray(Tagesplan.ParseTermine(r["termine"]).Select(t => (JsonNode)new JsonObject { ["zeit"] = t.Zeit, ["tage"] = TageArray(t.Tage) }).ToArray()),
            ["zeitfenster"] = new JsonArray(Tagesplan.ParseZeitfenster(r["fenster"]).Select(f => (JsonNode)new JsonObject { ["von"] = f.Von, ["bis"] = f.Bis, ["tage"] = TageArray(f.Tage) }).ToArray()),
        };
        var plan = Tagesplan.ParsePlan(r["plan"]);
        aus["plan"] = J.AlsArray(plan);
        var auto = Tagesplan.Soll(new JsonObject { ["plan"] = J.AlsArray(plan.Select(e => (JsonObject)e.DeepClone())) });
        var eingabe = new[] { r["soll_nacht"].Trim(), r["soll_tag"].Trim() };
        // erstmals ein Tagesplan und die Soll-Felder nicht angefasst -> ebenfalls automatisch
        var unveraendert = alt is not null && Tagesplan.Soll(alt) is null && eingabe[0] == Ziffer(alt, "soll_nacht", "3") && eingabe[1] == Ziffer(alt, "soll_tag", "2");
        if (auto is not null && (eingabe.All(x => x.Length == 0) || unveraendert)) aus["soll_fest"] = false;
        else
        {
            aus["soll_fest"] = auto is not null;
            var keys = new[] { "soll_nacht", "soll_tag" };
            var a = auto is { } t ? new int?[] { t.Nacht, t.Tag } : new int?[] { null, null };
            for (var i = 0; i < 2; i++)
                aus[keys[i]] = eingabe[i].Length > 0 ? int.Parse(eingabe[i], CultureInfo.InvariantCulture) : a[i] ?? 0;   // leer = kein Soll (0)
        }
        foreach (var k in new[] { "gueltig_von", "gueltig_bis" })
            aus[k] = Tagesplan.Datum(r[k]) is { } d ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
        aus["wachbuch"] = r["wachbuch"].Trim().Length > 0 ? Auswertung.CleanId(r["wachbuch"]) : "";
        aus["hausverbote"] = r["hausverbote"] == "1";
        var max = r["max_minuten"].Trim();
        aus["max_minuten"] = max.Length == 0 ? 0 : uint.TryParse(max, out var minuten) ? (int)Math.Min(minuten, 1440)
            : throw new FormatException("Maximale Dauer: bitte ganze Minuten eingeben");
        return aus;
    }

    private static JsonArray TageArray(IEnumerable<string> tage) => new(tage.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());

    private static void Uebertragen(JsonObject ziel, JsonObject extra)
    {
        foreach (var p in extra.ToList()) { extra.Remove(p.Key); ziel[p.Key] = p.Value; }
    }

    private void Neu()
    {
        if (Formular([], null, out var x) is not { } r || r["id"].Trim().Length == 0) return;
        var id = Auswertung.CleanId(r["id"]);
        if (S.Daten.Objekte.Any(o => J.Text(o, "id") == id)) { Ui.Fehler(H.Fenster, "Objekt", "Diese ID gibt es schon."); return; }
        var o = new JsonObject
        {
            ["id"] = id, ["name"] = r["name"], ["adresse"] = r["adresse"], ["email"] = r["email"], ["gruppe"] = r["gruppe"], ["hinweis"] = r["hinweis"].Trim(), ["info"] = r["info"].Trim(),
            ["kontrollpunkte"] = J.AlsArray(Auswertung.ParseKpLines(id, r["kps"])), ["link"] = "",
        };
        Uebertragen(o, x);
        S.Daten.Objekte.Add(o);
        Geaendert();
    }

    private void Bearbeiten()
    {
        if (Markierte().FirstOrDefault() is not { } id || Aktuelles(id) is not { } alt) return;
        if (Formular(alt, alt, out var x) is not { } r) return;
        // während das Fenster offen war, kann der Abgleich die Objektliste erneuert haben: aktuelles Objekt verwenden
        if (Aktuelles(id) is not { } o) { Ui.Info(H.Fenster, "Objekt", "Dieses Objekt wurde inzwischen an einem anderen PC gelöscht."); return; }
        var neueId = Auswertung.CleanId(r["id"]);
        if (neueId.Length > 0 && neueId != id)
        {
            if (!Ui.Frage(H.Fenster, "Identnummer ändern", $"Objekt {id} wird zu {neueId}. Die Touren übernehmen das automatisch.\n\nBereits gedruckte QR-Aufkleber und frühere Einträge im Wachbuch behalten die alte Nummer. Fortfahren?")) return;
            try { Stammdaten.ObjektUmbenennen(S.Daten.Objekte, S.Daten.Touren, id, neueId); }
            catch (PlanerFehler e) { Ui.Fehler(H.Fenster, "Objekt", e.Message); return; }
            var alteId = id;
            id = neueId;
            BesonderheitenUmhaengen(alteId, neueId);
        }
        Uebertragen(o, x);
        foreach (var k in new[] { "name", "adresse", "email", "gruppe" }) o[k] = r[k];
        o["hinweis"] = r["hinweis"].Trim();
        o["info"] = r["info"].Trim();
        o["kontrollpunkte"] = J.AlsArray(Auswertung.ParseKpLines(id, r["kps"]));
        Geaendert();
    }

    /// <summary>Besonderheiten dieses Objekts (liegen einzeln in der Nextcloud) auf die neue ID umstellen.</summary>
    private void BesonderheitenUmhaengen(string alt, string neu)
    {
        var betroffen = (S.Besonderheiten ?? []).Where(b => J.Text(b, "objekt") == alt).ToList();
        if (betroffen.Count == 0) return;
        foreach (var b in betroffen) b["objekt"] = neu;
        if (H.Dav(true) is not { } dav) { H.Status("Besonderheiten lokal umgestellt – ohne Nextcloud-Zugang nicht hochgeladen"); return; }
        H.Hintergrund(() =>
        {
            try { foreach (var b in betroffen) Besonderheiten.Speichern(dav, b); return ""; }
            catch (PlanerFehler e) { return e.Message; }
        }).ContinueWith(t => H.Fenster.Dispatcher.Invoke(() =>
            H.Status(t.Result.Length == 0 ? $"{betroffen.Count} Besonderheit(en) auf die neue ID umgestellt" : $"Besonderheiten nicht umgestellt: {t.Result}")));
    }

    private void Loeschen()
    {
        var sel = Markierte();
        if (sel.Count == 0 || !Ui.Frage(H.Fenster, "Löschen", $"{sel.Count} Objekt(e) löschen?")) return;
        S.Daten.Objekte.RemoveAll(o => sel.Contains(J.Text(o, "id")));
        foreach (var t in S.Daten.Touren) Marken.AusTourEntfernen(t, sel);
        Geaendert();
    }

    private void Mehrere()
    {
        var sel = Markierte();
        var r = EingabeDialog.Fragen(H.Fenster, $"Mehrere Objekte ({sel.Count} markiert)",
        [
            new("soll_nacht", "Soll Kontrollen je Nacht", "", Breite: 80, Hinweis: "leer = nicht ändern"),
            new("soll_tag", "Soll Kontrollen je Tag Sa/So", "", Breite: 80, Hinweis: "leer = nicht ändern"),
            new("alle", "Bei ALLEN Objekten fehlende Sollwerte mit Standard füllen (3× Nacht, 2× Tag)", "1", EingabeArt.Haken),
        ], pruefen: w => (w["soll_nacht"].Trim().Length == 0 || int.TryParse(w["soll_nacht"], out _)) && (w["soll_tag"].Trim().Length == 0 || int.TryParse(w["soll_tag"], out _)) ? null : "Soll-Werte müssen Zahlen sein.");
        if (r is null) return;
        int? nN = int.TryParse(r["soll_nacht"], out var a) ? a : null, nT = int.TryParse(r["soll_tag"], out var b) ? b : null;
        if (r["alle"] == "1")
            foreach (var o in S.Daten.Objekte)
            {
                o["soll_nacht"] ??= 3;
                o["soll_tag"] ??= 2;
            }
        foreach (var o in S.Daten.Objekte.Where(o => sel.Contains(J.Text(o, "id"))))
        {
            if (nN is not null || nT is not null)
            {
                if (Tagesplan.SollAutomatisch(o) && Tagesplan.Soll(o) is { } s) { o["soll_nacht"] = s.Nacht; o["soll_tag"] = s.Tag; }   // bisher aus dem Tagesplan: anderen Wert übernehmen, dann fest
                o["soll_fest"] = Tagesplan.Soll(o) is not null;
            }
            if (nN is not null) o["soll_nacht"] = nN;
            if (nT is not null) o["soll_tag"] = nT;
        }
        Geaendert();
    }

    private void PlanBearbeiten()
    {
        if (Markierte().FirstOrDefault() is not { } id || Aktuelles(id) is not { } o) { Ui.Info(H.Fenster, "Tagesplan", "Bitte zuerst ein Objekt markieren."); return; }
        var dlg = new TagesplanDialog(H.Fenster, $"Tagesplan – {id} {J.Text(o, "name")}", Tagesplan.OhneAlte(o["plan"] as JsonArray));
        if (dlg.ShowDialog() != true || dlg.Ergebnis is not { } plan) return;
        o["plan"] = J.AlsArray(plan);
        if (Tagesplan.Soll(o) is not null && !J.Haken(o, "soll_fest")) { /* Soll wird automatisch aus dem Tagesplan berechnet */ }
        Geaendert();
    }

    private void Sonder()
    {
        var sel = Markierte();
        if (sel.Count == 0) { Ui.Info(H.Fenster, "Sonderauftrag", "Bitte zuerst das Objekt (oder mehrere) in der Liste markieren."); return; }
        var heute = DateTime.Today;
        var sa = heute.AddDays((5 - ((int)heute.DayOfWeek + 6) % 7 + 7) % 7);   // nächster Samstag (oder heute, wenn Samstag)
        var namen = string.Join(", ", sel.Take(6)) + (sel.Count > 6 ? " …" : "");
        JsonObject? eintrag = null;
        var r = EingabeDialog.Fragen(H.Fenster, $"Sonderauftrag ({sel.Count} Objekt(e))",
        [
            new("art", $"Was ist bei {namen} zu tun?", "zu", Breite: 120, Hinweis: "zu = verschließen, auf = aufschließen, K = zusätzliche Kontrolle (z. B. 2x K)"),
            new("datum", "Am (TT.MM.JJJJ)", sa.ToString("dd.MM.yyyy"), Breite: 120),
            new("zeit", "Uhrzeit (HH:MM)", "", Breite: 80, Hinweis: "leer = ohne feste Zeit"),
            new("text", "Hinweis für den Fahrer (optional)", "", Breite: 360),
        ], pruefen: w =>
        {
            try
            {
                var v = Tagesplan.ParsePlan($"{w["art"]} {w["datum"]} {w["zeit"]}" + (w["text"].Trim().Length > 0 ? $" - {w["text"]}" : ""));
                if (v.Count != 1 || J.Text(v[0], "datum").Length == 0) return "Bitte ein Datum eintragen (TT.MM.JJJJ).";
                if (string.CompareOrdinal(J.Text(v[0], "datum"), heute.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) < 0) return "Das Datum liegt in der Vergangenheit.";
                eintrag = v[0];
                return null;
            }
            catch (FormatException e) { return e.Message; }
            catch (ArgumentException e) { return e.Message; }
        });
        if (r is null || eintrag is null) return;
        var n = 0;
        foreach (var o in S.Daten.Objekte.Where(o => sel.Contains(J.Text(o, "id"))))
        {
            var liste = Tagesplan.OhneAlte(o["plan"] as JsonArray);
            if (!liste.Any(x => J.Gleich(x, eintrag))) { liste.Add((JsonObject)eintrag.DeepClone()); n++; }
            o["plan"] = J.AlsArray(liste);
        }
        var was = Tagesplan.Zeile(eintrag);
        Geaendert();
        H.Status($"Sonderauftrag eingetragen ({n} Objekt(e)): {was}");
        Ui.Info(H.Fenster, "Sonderauftrag", $"Eingetragen: {was}\n\nDie App zeigt den Auftrag am {Tagesplan.Datum(J.Text(eintrag, "datum")):dd.MM.yyyy} beim Objekt an. Das Objekt muss in der Tour sein, die an dem Tag gefahren wird.");
    }

    private void PlanImport()
    {
        var r = EingabeDialog.Fragen(H.Fenster, "Tagesplan-Liste einfügen",
            [new("text", "Tabelle", "", EingabeArt.Mehrzeilig, Breite: 760, Zeilen: 14)],
            "Markieren Sie in Word oder Excel die ganze Tabelle (Objekt, Zeit Vorgaben, Zeit im Obj., Anzahl, je, Tage, Was, Bemerkung, …, Fragen), kopieren Sie sie (Strg+C) und fügen Sie sie hier ein (Strg+V).\nÜbernommen werden: Anzahl, je (Tag/Woche), Tage, Was (K, zu/VS/V, auf, W), Bemerkung sowie Sommer-/Winterzeit und Monate (z. B. „März bis Oktober“). Uhrzeiten, Schlüssel und Schichtspalten werden ignoriert.\nDer Tagesplan der aufgeführten Objekte wird ersetzt (Sonderaufträge bleiben). Andere Objekte bleiben unverändert.",
            "Prüfen und übernehmen …");
        if (r is null) return;
        var (plaene, fehler) = Tagesplan.ListeImportieren(r["text"]);
        if (plaene.Count == 0) { Ui.Fehler(H.Fenster, "Tagesplan", "Keine Zeilen erkannt.\n\n" + string.Join("\n", fehler.Take(10))); return; }
        var bekannt = S.Daten.Objekte.Select(o => J.Text(o, "id")).ToHashSet();
        var unbekannt = plaene.Keys.Where(k => !bekannt.Contains(k)).ToList();
        var treffer = plaene.Keys.Where(bekannt.Contains).ToList();
        var msg = $"{treffer.Count} Objekt(e) mit {treffer.Sum(k => plaene[k].Count)} Zeilen erkannt.";
        if (unbekannt.Count > 0) msg += $"\n\nNicht in der Objektliste (werden übersprungen): {string.Join(", ", unbekannt.Take(15))}" + (unbekannt.Count > 15 ? " …" : "");
        if (fehler.Count > 0) msg += "\n\nNicht verstanden:\n" + string.Join("\n", fehler.Take(8)) + (fehler.Count > 8 ? " …" : "");
        if (treffer.Count > 0) msg += $"\n\nBeispiel {treffer[0]}:\n" + Tagesplan.PlanZeilen(plaene[treffer[0]]);
        if (treffer.Count == 0) { Ui.Fehler(H.Fenster, "Tagesplan", msg); return; }
        if (!Ui.Frage(H.Fenster, "Tagesplan", msg + "\n\nJetzt übernehmen?")) return;
        foreach (var o in S.Daten.Objekte.Where(o => plaene.ContainsKey(J.Text(o, "id"))))
        {
            var sonder = Tagesplan.OhneAlte(o["plan"] as JsonArray).Where(e => J.Text(e, "datum").Length > 0);
            o["plan"] = J.AlsArray([.. plaene[J.Text(o, "id")], .. sonder]);
            o["soll_fest"] = false;   // Soll für die Tourplanung ab jetzt aus dem Tagesplan
        }
        Geaendert();
        H.Status($"Tagesplan für {treffer.Count} Objekt(e) übernommen");
    }

    private void CsvImport()
    {
        var dlg = new OpenFileDialog { Title = "CSV mit Objekten", Filter = "CSV|*.csv|Alle Dateien|*.*" };
        if (dlg.ShowDialog(H.Fenster) != true) return;
        try
        {
            var (a, u) = Stammdaten.ImportObjekteCsv(dlg.FileName, S.Daten.Objekte);
            Ui.Info(H.Fenster, "Import", $"{a} neu, {u} aktualisiert.");
            Geaendert();
        }
        catch (Exception e) when (e is PlanerFehler or IOException or FormatException or UnauthorizedAccessException)
        {
            Ui.Fehler(H.Fenster, "Import", e.Message);
        }
    }

    private void Uebernehmen()
    {
        var neu = Auswertung.UnbekannteObjekte(S.Daten.Objekte, S.Ereignisse);
        if (neu.Count == 0) { Ui.Info(H.Fenster, "Neue IDs", "Keine neuen, von Fahrern eingegebenen IDs vorhanden."); return; }
        var txt = string.Join("\n", neu.Take(20).Select(o => $"{J.Text(o, "id")}  {J.Text(o, "name")}"));
        if (!Ui.Frage(H.Fenster, "Neue IDs", $"{neu.Count} neue ID(s) in die Objektliste übernehmen?\n\n{txt}")) return;
        foreach (var o in neu) o.Remove("neu");
        S.Daten.Objekte.AddRange(neu);
        Geaendert();
    }

    // ------------------------------------------------------------------ QR, Kunden-Link

    private List<JsonObject> QrZiele()
    {
        var sel = Markierte();
        return [.. S.Daten.Objekte.Where(o => sel.Count == 0 || sel.Contains(J.Text(o, "id")))];
    }

    // Merkt je Kontrollpunkt Name+Standort beim letzten Export (nur auf diesem PC, settings.json), damit nur Neues/Geändertes angeboten wird.
    private JsonObject QrStand() => (S.Daten.Einstellung("qr_stand") is { Length: > 0 } t ? JsonNode.Parse(t) : null) as JsonObject ?? [];

    private static string QrKey(JsonObject o, JsonObject kp) => $"{J.Text(o, "id")}|{J.Text(kp, "id")}";

    private static string QrWert(JsonObject kp) => $"{J.Text(kp, "name")}|{J.Text(kp, "standort")}";

    private IEnumerable<(JsonObject O, JsonObject Kp)> AlleKp() =>
        S.Daten.Objekte.SelectMany(o => J.ObjektListe(o["kontrollpunkte"]).Select(kp => (o, kp)));

    /// <summary>Erster Start mit dieser Funktion: der jetzige Stand gilt als gedruckt.</summary>
    private void QrStandAnlegen()
    {
        if (S.Daten.Einstellung("qr_stand").Length > 0) return;
        QrStandMerken(AlleKp().ToList());
    }

    private void QrStandMerken(IEnumerable<(JsonObject O, JsonObject Kp)> exportiert)
    {
        var stand = QrStand();
        foreach (var (o, kp) in exportiert) stand[QrKey(o, kp)] = QrWert(kp);
        S.Daten.EinstellungSetzen("qr_stand", stand.ToJsonString());
        S.Daten.EinstellungenSpeichern();
    }

    private List<(JsonObject O, JsonObject Kp)> QrOffen()
    {
        var stand = QrStand();
        return [.. AlleKp().Where(x => J.Text(stand, QrKey(x.O, x.Kp)) != QrWert(x.Kp))];
    }

    private string _qrGefragt = "";

    private void QrHinweis()
    {
        var offen = QrOffen();
        var sig = string.Join(";", offen.Select(x => QrKey(x.O, x.Kp) + QrWert(x.Kp)));
        if (offen.Count == 0 || sig == _qrGefragt) return;
        _qrGefragt = sig;
        if (Ui.Frage(H.Fenster, "QR-Aufkleber", $"{offen.Count} Kontrollpunkt(e) neu oder geändert. Aufkleber jetzt exportieren?")) QrPdf(true);
    }

    // Etikettenbogen 12 je A4 (2 × 6), 99,1 × 42,3 mm
    private const double EtikettB = 99.1, EtikettH = 42.3;

    /// <summary>nurOffen: nur neue/geänderte Punkte (aller Objekte); alle: wirklich alle, Markierung egal; sonst die markierten Objekte, ohne Markierung alle.</summary>
    private void QrPdf(bool nurOffen, bool alle = false)
    {
        var ziele = nurOffen ? QrOffen() : [.. (alle ? S.Daten.Objekte : QrZiele()).SelectMany(o => J.ObjektListe(o["kontrollpunkte"]).Select(kp => (o, kp)))];
        if (ziele.Count == 0) { Ui.Info(H.Fenster, "QR", nurOffen ? "Alle Kontrollpunkte sind schon exportiert." : "Keine Kontrollpunkte vorhanden."); return; }
        var keys = ziele.Select(x => QrKey(x.O, x.Kp)).ToHashSet();
        var logo = S.Daten.Datei("logo.png");
        var items = QrExport.Erzeugen(S.Daten.Objekte, J.Text(S.Daten.Config, "qrKey"), J.Text(S.Daten.Config, "firma"), File.Exists(logo) ? logo : null, quer: true, mmB: EtikettB, mmH: EtikettH,
            auswahl: (o, kp) => keys.Contains(QrKey(o, kp)));
        var frage = EingabeDialog.Fragen(H.Fenster, "Etikettenbogen", [new("pos", "Erstes freies Etikett (1–12)", "1", Breite: 60)],
            "Ist der Bogen schon angebrochen? Dann tragen Sie hier ein, das wievielte Etikett (zeilenweise von links oben, 2 pro Zeile) das erste freie ist – die benutzten Plätze bleiben leer.",
            "Weiter", w => int.TryParse(w["pos"], out var p) && p is >= 1 and <= 12 ? null : "Bitte eine Zahl von 1 bis 12 eingeben.");
        if (frage is null) return;
        var dlg = new SaveFileDialog { DefaultExt = ".pdf", Filter = "PDF|*.pdf", FileName = "Kontrollpunkte_QR_Etiketten_99x42.pdf" };
        if (dlg.ShowDialog(H.Fenster) != true) return;
        try { QrExport.Pdf(items, dlg.FileName, 2, 6, true, EtikettB, EtikettH, int.Parse(frage["pos"]) - 1); QrStandMerken(ziele); Oeffnen(dlg.FileName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlanerFehler) { Ui.Fehler(H.Fenster, "QR", e.Message); }
    }

    private async void KundenLink()
    {
        var sel = Markierte();
        if (sel.Count != 1 || H.Dav() is not { } dav) { if (sel.Count != 1) Ui.Info(H.Fenster, "Kunden-Link", "Bitte genau ein Objekt auswählen."); return; }
        var id = sel.First();
        try
        {
            var url = await H.Hintergrund(() => dav.FreigabeLink($"Wachbuecher/{KundenWachbuch.SafeName(id)}"));
            if (Aktuelles(id) is { } ziel && J.Text(ziel, "link") != url) { ziel["link"] = url; H.Veroeffentlichen(); }
            Clipboard.SetText(url);
            if (!Ui.Frage(H.Fenster, "Kunden-Link", $"Nur-Lese-Link zum Wachbuch (in Zwischenablage kopiert):\n\n{url}\n\nJeder mit diesem Link kann das Wachbuch lesen. Jetzt per Mail an den Kunden schicken?")) return;
            var obj = Aktuelles(id);
            var text = $"Guten Tag,\n\nunter diesem Link finden Sie das Wachbuch zu Ihrem Objekt {J.Text(obj, "name")}. Es wird laufend aktualisiert, je Monat gibt es eine PDF-Datei:\n\n{url}\n\n{S.Daten.Einstellung("signatur")}";
            var dlg = new MailFenster(H.Fenster, J.Text(obj, "email"), $"Wachbuch zu Ihrem Objekt {J.Text(obj, "name")} ({id})", 0, _ => text);
            if (dlg.ShowDialog() != true || dlg.An.Trim() is not { Length: > 0 } an) return;
            H.Status("Sende Mail …");
            try
            {
                await KundenMeldung.SendenAsync(S.Daten.Einstellungen, an, dlg.Betreff, dlg.Text, []);
                H.Status($"Wachbuch-Link an {an} gesendet");
            }
            catch (Exception ex)   // Mailserver-Fehler haben viele Typen; der Grund gehört immer angezeigt
            {
                H.Status($"Mail-Fehler: {ex.Message}");
                Ui.Fehler(H.Fenster, "Mail", $"Mail konnte nicht gesendet werden:\n{ex.Message}");
            }
        }
        catch (Exception e) when (e is PlanerFehler or IOException or HttpRequestException)
        {
            Ui.Fehler(H.Fenster, "Kunden-Link", e.Message);
        }
    }
}

/// <summary>Übersicht: was ist an einem Tag bei welchem Objekt zu tun (Sommer-/Winterzeit, Sonderaufträge).</summary>
public sealed class TagesUebersicht : DialogFenster
{
    private readonly IHaupt _h;
    private readonly DataGrid _tabelle;
    private readonly TextBlock _titel = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    private readonly TextBlock _info = Ui.Hinweis("", 960);
    private DateTime _tag = DateTime.Today;

    public TagesUebersicht(IHaupt h) : base("Tagesplan", 1040)
    {
        _h = h;
        Owner = h.Fenster;
        MinWidth = 1000;
        var kopf = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var links = new StackPanel { Orientation = Orientation.Horizontal };
        links.Children.Add(Ui.Knopf("◀", (_, _) => Blaettern(-1)));
        var heute = Ui.Knopf("Heute", (_, _) => { _tag = DateTime.Today; Zeigen(); });
        heute.Margin = new Thickness(4, 0, 4, 0);
        links.Children.Add(heute);
        links.Children.Add(Ui.Knopf("▶", (_, _) => Blaettern(1)));
        links.Children.Add(_titel);
        kopf.Children.Add(links);
        Inhalt.Children.Add(kopf);
        var (rahmen, tabelle) = Ui.Baum([("ID", 80), ("Name", 200), ("Heute zu tun", 0)], "Heute zu tun", mehrfachAuswahl: false);
        _tabelle = tabelle;
        rahmen.Height = Math.Min(460, SystemParameters.WorkArea.Height - 300);   // bei 768 px Höhe bleibt „Schließen“ sichtbar
        Inhalt.Children.Add(rahmen);
        _info.Margin = new Thickness(0, 6, 0, 0);
        Inhalt.Children.Add(_info);
        Inhalt.Children.Add(KnopfLeiste(Ui.Knopf("Schließen", (_, _) => Close())));
        Zeigen();
    }

    private void Blaettern(int n)
    {
        _tag = _tag.AddDays(n);
        Zeigen();
    }

    private static readonly string[] Wochentage = ["Sonntag", "Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag"];

    private void Zeigen()
    {
        var d = _tag;
        _titel.Text = $"{Wochentage[(int)d.DayOfWeek]}, {d:dd.MM.yyyy}  ·  " + (Tagesplan.IstSommerzeit(d) ? "Sommerzeit" : "Winterzeit");
        var zeilen = new List<Ui.Zeile>();
        int n = 0, ohne = 0, nw = 0;
        var warn = (System.Windows.Media.Brush)Application.Current.Resources["Wk.Warnung"];
        foreach (var o in _h.S.Daten.Objekte.OrderBy(o => Natuerlich(J.Text(o, "id")), StringComparer.Ordinal))
        {
            if (Tagesplan.Plan(o).Count == 0) { ohne++; continue; }
            var fehlt = Tagesplan.OhneTour(o, _h.S.Daten.Touren, d);
            var zusatz = fehlt.Count > 0 ? "   ⚠ in keiner Tour markiert: " + string.Join(" und ", fehlt.Select(a => a == "zu" ? "🔒" : "🔓")) : "";
            zeilen.Add(new Ui.Zeile([J.Text(o, "id"), J.Text(o, "name"), Tagesplan.TagText(o, d) + zusatz], fehlt.Count > 0 ? warn : null));
            n++;
            if (fehlt.Count > 0) nw++;
        }
        _tabelle.ItemsSource = zeilen;
        _info.Text = $"{n} Objekte mit Tagesplan" + (ohne > 0 ? $" · {ohne} ohne Tagesplan (nicht aufgeführt)" : "")
                     + (nw > 0 ? $" · ⚠ {nw}× Ver-/Aufschließen in keiner Tour markiert – Fahrer bekommt es nicht angezeigt" : "")
                     + " · Aufschließen am Morgen gehört zum Kalendertag des Morgens.";
    }

    /// <summary>Zahlen mit führenden Nullen, damit „2“ vor „10“ kommt.</summary>
    private static string Natuerlich(string id) => Regex.Replace(id, @"\d+", m => m.Value.PadLeft(12, '0'));
}
