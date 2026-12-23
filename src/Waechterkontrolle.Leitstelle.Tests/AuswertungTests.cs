using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Ereignisse;

namespace Waechterkontrolle.Leitstelle.Tests;

public class AuswertungTests
{
    private static readonly JsonNode A = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures.json")))!["mails"]!["auswertung"]!;
    private static readonly List<Ereignis> Ev = A["events"]!.AsArray().Select(e => Ereignis.Aus((JsonObject)e!.DeepClone(), "", "1")).ToList();
    private static readonly List<JsonObject> Obj = A["objekte"]!.AsArray().Select(o => (JsonObject)o!.DeepClone()).ToList();
    private static readonly JsonObject Status = (JsonObject)A["status"]!.DeepClone();

    private static string[] S(JsonNode? n) => n!.AsArray().Select(x => x?.ToString() ?? "").ToArray();
    private static string Ids(IEnumerable<Ereignis> l) => string.Join(",", l.Select(e => e["id"]));

    [Fact]
    public void EinsaetzeUndBesatzung()
    {
        var ist = Auswertung.Einsaetze(Ev);
        var soll = A["einsaetze"]!.AsArray();
        Assert.Equal(soll.Count, ist.Count);
        for (var i = 0; i < ist.Count; i++)
        {
            var (r, s) = (ist[i], S(soll[i]));
            Assert.Equal([s[0], s[1], s[2], s[3], s[4], s[5], s[6], s[7]], [r.Id, r.Revier, r.Tour, r.Fahrer, r.Beifahrer, r.Fahrzeug, r.Funk, r.Bodycam]);
            Assert.Equal(DateTimeOffset.Parse(s[8]), r.Start);
            Assert.Equal(soll[i]![9] is null ? null : DateTimeOffset.Parse(s[9]), r.Ende);
            Assert.Equal(int.Parse(s[10]), r.Objekte);
        }
        Assert.Equal(A["crew"]!.AsObject().ToDictionary(p => p.Key, p => (string)p.Value!), Auswertung.CrewMap(Ev));
    }

    [Fact]
    public void Wochenauswertung()
    {
        var w = Auswertung.Woche(Obj, Ev, new DateOnly(2026, 11, 23));
        var s = A["woche"]!;
        string Z(IEnumerable<ITuple> l) => string.Join("#", l.Select(t => string.Join("|", Enumerable.Range(0, t.Length).Select(i => t[i]))));
        string P(string k) => string.Join("#", s[k]!.AsArray().Select(r => string.Join("|", r!.AsArray().Select(x => x!.ToString()))));
        Assert.Equal(P("verpasst"), Z(w.Verpasst.Select(x => (ITuple)x)));
        Assert.Equal(P("nicht_durchgefuehrt"), Z(w.NichtDurchgefuehrt.Select(x => (ITuple)x)));
        Assert.Equal(P("kp_fehlt"), Z(w.KpFehlt.Select(x => (ITuple)x)));
        Assert.Equal(P("alarmfahrten"), Z(w.Alarmfahrten.Select(x => (ITuple)x)));
        Assert.Equal(P("termine"), Z(w.Termine.Select(x => (ITuple)x)));
        foreach (var (name, z) in s["mitarbeiter"]!.AsObject())
        {
            var m = w.Mitarbeiter[name];
            Assert.Equal([(int)z!["einsaetze"]!, (int)z["geplant"]!, (int)z["erledigt"]!, (int)z["nicht"]!, (int)z["verpasst"]!, (int)z["scans"]!, (int)z["kp_fehlt"]!, (int)z["alarm"]!],
                [m.Einsaetze, m.Geplant, m.Erledigt, m.Nicht, m.Verpasst, m.Scans, m.KpFehlt, m.Alarm]);
        }
        Assert.Equal(s["mitarbeiter"]!.AsObject().Count, w.Mitarbeiter.Count);
    }

    [Fact]
    public void ScansJeKontrolle()
    {
        var obj = (JsonObject)JsonNode.Parse("""{"id":"1","name":"Schule","kontrollpunkte":[{"id":"a","pflicht":"alle"},{"id":"b","pflicht":"alle"},{"id":"c","pflicht":"alle"}]}""")!;
        var n = 0;
        Ereignis E(string typ, string zeit, string extra = "") => Ereignis.Aus((JsonObject)JsonNode.Parse(
            $$"""{"id":"{{++n}}","einsatz":"e","typ":"{{typ}}","zeit":"2026-11-23T{{zeit}}:00+01:00"{{extra}}}""")!, "", "1");
        Ereignis Scan(string kp, int besuch, string zeit) => E("kontrollpunkt", zeit, $$""","objekt":"1","kp":"{{kp}}","besuch":"{{besuch}}" """);
        var w = Auswertung.Woche([obj], [E("start", "20:00", ""","geplant":["1","1","1","1"]"""),
            Scan("a", 1, "21:00"), Scan("b", 1, "21:01"), Scan("c", 1, "21:02"), Scan("a", 2, "22:00"), Scan("b", 2, "22:01"),
            E("kontrolle", "23:00", ""","objekt":"1","besuch":"3" """), E("ende", "23:30")], new DateOnly(2026, 11, 23));

        Assert.Equal(["alle gescannt", "1 nicht gescannt", "3 nicht gescannt", "Kontrolle nicht durchgeführt"], w.Kontrollen.Select(x => x.Stand).Distinct());
        Assert.Equal(12, w.Kontrollen.Count);
        Assert.Equal(4, w.KpFehlt.Count);
    }

    [Fact]
    public void SpaltenPassenOderBrechenUm()
    {
        Assert.Equal([100.0, 500.0], Spalten.Breiten([100, 200], 600, 1));
        var eng = Spalten.Breiten([80, 400, 900], 600, 2);
        Assert.Equal(80, eng[0]);
        Assert.Equal(600, eng.Sum(), 1);
        Assert.Equal([80.0, 110.0, 110.0], Spalten.Breiten([80, 400, 900], 100, 2));
    }

    [Fact]
    public void KontrollpunkteUndTexte()
    {
        var kpo = Auswertung.KpUebersicht(Obj, Ev, 100000);
        Assert.Equal(A["kpo"]!.AsArray().Select(r => string.Join("|", S(r))),
            kpo.Select(r => string.Join("|", r.Objekt, r.ObjektName, r.KpId, r.KpName, r.Standort, r.Letzter?["id"] ?? "", r.Anzahl)));
        Assert.Equal(S(A["texte"]), Ev.Select(Auswertung.Text));
        var gr = Auswertung.KontrollGruppen(Ev.OrderBy(e => e.Zeit));
        Assert.Equal(A["gruppen"]!.AsArray().Select(g => string.Join("¦", string.Join(",", S(g![0])), g[1]!.ToString(), g[2]!.ToString())),
            gr.Select(g => string.Join("¦", Ids(g), Auswertung.GruppenText(g), Auswertung.GruppenArt(g))));
        Assert.Equal(A["fotos"]!.AsArray().Select(f => string.Join("|", S(f))), Auswertung.FotoListe(null, Ev).Select(f => $"{f.Nr}|{f.Ereignis["id"]}|{f.Datei}"));
        Assert.Equal(S(A["hinweise"]), new[] { Array.Empty<int>(), [3], [2, 3, 4], [1, 3] }.Select(Auswertung.FotoHinweis));
        Assert.Equal(S(A["bezug"]), Ev.Take(6).Select(Auswertung.FotoBezug));
    }

    [Fact]
    public void SichtungKorrekturKundenansicht()
    {
        Assert.Equal(string.Join(",", S(A["unges"])), Ids(Auswertung.UngesichtetWichtig(Ev, new JsonObject())));
        Assert.Equal(string.Join(",", S(A["unges2"])), Ids(Auswertung.UngesichtetWichtig(Ev, Status)));
        Assert.Equal(string.Join(",", S(A["kunden"])), Ids(Auswertung.KundenEreignisse(Ev, "100", 2026, 11, Status, Auswertung.WachbuchTeile(Obj, "100"))));
        Assert.Equal(S(A["teile"]), Auswertung.WachbuchTeile(Obj, "100"));
        Assert.Equal(A["korr"]!.AsArray().Select(r => string.Join("|", S(r))),
            Ev.Take(6).Select(x => Auswertung.Korr(x, Status)).Select(e => $"{e["id"]}|{e.Objekt}|{e["text"]}|{(e.Korrigiert ? "true" : "false")}"));
        Assert.Equal(A["unbek"]!.AsArray().Select(o => o!["id"] + "/" + o["name"]), Auswertung.UnbekannteObjekte(Obj, Ev).Select(o => $"{o["id"]}/{o["name"]}"));
    }

    [Fact]
    public void KontrollpunktZeilenUndPflicht()
    {
        Assert.Equal(A["kpl"]!.ToJsonString(), new JsonArray(Auswertung.ParseKpLines("100", "Tor\nK-2; Name; Ort; 1,3\n\nK/3|x").Select(k => (JsonNode)k).ToArray()).ToJsonString());
        Assert.Equal((string)A["kpl_text"]!, Auswertung.KpLines(Auswertung.ParseKpLines("100", "Tor\nK-2; Name; Ort; 1,3")));
        var soll = A["pflicht"]!.AsArray().Select(x => (bool)x!).ToList();
        var i = 0;
        foreach (var kp in new[] { """{"pflicht":"alle"}""", """{"pflicht":"1,3"}""", """{"pflicht":"nein"}""", "{}" })
            foreach (var b in new[] { 1, 2, 3 }) Assert.Equal(soll[i++], Auswertung.KpPflicht((JsonObject)JsonNode.Parse(kp)!, b));
    }

    [Fact]
    public void BerichteWerdenErzeugt()
    {
        var ordner = Directory.CreateTempSubdirectory("bericht").FullName;
        try
        {
            var w = Auswertung.Woche(Obj, Ev, new DateOnly(2026, 11, 23));
            var pdf = Path.Combine(ordner, "woche.pdf");
            Berichte.WochePdf(w, new DateOnly(2026, 11, 23), pdf);
            Assert.StartsWith("%PDF-1.4", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(pdf)));

            var csv = Berichte.EreignisCsv(Ev);
            Assert.StartsWith("\uFEFFDatum;Zeit;Revier;Objekt;Objektname;Art;Eintrag", csv);
            Assert.Equal(Ev.Count + 2, csv.Split("\r\n").Length);   // Kopf + Zeilen + leeres Ende
            Assert.Contains("\"Vorkommnis: Alarm", csv.Replace("Am Objekt angekommen: 00:20 Uhr\nVorkommnis", "\"Vorkommnis"));   // Zeilenumbruch im Feld wird gequotet

            var xlsx = Path.Combine(ordner, "zeiten.xlsx");
            Berichte.ZeitenXlsx(Zeiten.Berechnen(Ev), xlsx);
            using var zip = System.IO.Compression.ZipFile.OpenRead(xlsx);
            Assert.NotNull(zip.GetEntry("xl/worksheets/sheet2.xml"));
        }
        finally { Directory.Delete(ordner, true); }
    }

    [Fact]
    public void KontrollpunktTage_FiltertNachWochentag()
    {
        var kps = Auswertung.ParseKpLines("1001", "K-1; Tor; Tor; ; Mo,Mi\nK-2; Dach; Dach; alle\nK-3; Hof; Hof");
        Assert.Equal("Mo,Mi", J.Text(kps[0], "tage"));
        Assert.True(Auswertung.KpTagOk(kps[0], new DateTime(2026, 12, 14)));    // Montag
        Assert.False(Auswertung.KpTagOk(kps[0], new DateTime(2026, 12, 15)));   // Dienstag
        Assert.True(Auswertung.KpTagOk(kps[2], new DateTime(2026, 12, 15)));    // ohne Angabe täglich
        Assert.Equal("K-1; Tor; Tor; ; Mo,Mi\nK-2; Dach; Dach; alle\nK-3; Hof; Hof", Auswertung.KpLines(kps));
    }

    [Fact]
    public void KontrollpunktOhneId_BekommtAutomatischeId()
    {
        var kps = Auswertung.ParseKpLines("1001", "K-1; Tor; Eingang; alle\n; Dach; ; 1,3");
        Assert.Equal("K-1", J.Text(kps[0], "id"));
        Assert.Equal("1001-02", J.Text(kps[1], "id"));
        Assert.Equal("1,3", J.Text(kps[1], "pflicht"));
        // Zeile 1 gelöscht, neue ohne ID unten: darf die vorhandene 1001-03 nicht noch einmal vergeben
        var neu = Auswertung.ParseKpLines("1001", "1001-02; B; B\n1001-03; C; C\n; Neu; Neu");
        Assert.Equal(["1001-02", "1001-03", "1001-04"], neu.Select(k => J.Text(k, "id")).ToArray());
    }
}
