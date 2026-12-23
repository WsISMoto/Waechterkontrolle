using System.IO.Compression;
using System.Security;
using System.Text;

namespace Waechterkontrolle.Leitstelle.Core.Excel;

/// <summary>Ein Tabellenblatt: erste Zeile = Kopf (fett, fixiert); Zahlen als <see cref="long"/>/<see cref="double"/>, leer = null.</summary>
public sealed record Blatt(string Name, IReadOnlyList<object?[]> Zeilen, double[] Breiten, int[]? Umbruchspalten = null);

/// <summary>Kleiner XLSX-Schreiber ohne Fremdbibliothek (Text, Zahlen, fette Kopfzeile, Spaltenbreiten, fixierte Kopfzeile).</summary>
public static class Xlsx
{
    private const string Kopf = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""";

    public static void Schreiben(string pfad, IReadOnlyList<Blatt> blaetter)
    {
        var teile = new List<(string Name, string Inhalt)>
        {
            ("[Content_Types].xml", Kopf + """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>"""
                + string.Concat(blaetter.Select((_, i) => $"""<Override PartName="/xl/worksheets/sheet{i + 1}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>""")) + "</Types>"),
            ("_rels/.rels", Kopf + """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>"""),
            ("xl/workbook.xml", Kopf + """<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets>"""
                + string.Concat(blaetter.Select((b, i) => $"""<sheet name="{SecurityElement.Escape(b.Name)}" sheetId="{i + 1}" r:id="rId{i + 1}"/>""")) + "</sheets></workbook>"),
            ("xl/_rels/workbook.xml.rels", Kopf + """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">"""
                + string.Concat(blaetter.Select((_, i) => $"""<Relationship Id="rId{i + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{i + 1}.xml"/>"""))
                + $"""<Relationship Id="rId{blaetter.Count + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>"""),
            ("xl/styles.xml", Kopf + """<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="3"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>"""),
        };
        for (var i = 0; i < blaetter.Count; i++) teile.Add(($"xl/worksheets/sheet{i + 1}.xml", BlattXml(blaetter[i])));
        using var datei = new FileStream(pfad, FileMode.Create);
        using var zip = new ZipArchive(datei, ZipArchiveMode.Create);
        foreach (var (name, inhalt) in teile)
        {
            using var s = zip.CreateEntry(name).Open();
            s.Write(new UTF8Encoding(false).GetBytes(inhalt));
        }
    }

    private static string BlattXml(Blatt b)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var x = new StringBuilder(Kopf + """<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews><cols>""");
        for (var c = 0; c < b.Breiten.Length; c++)
            x.Append(inv, $"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{b.Breiten[c]}\" customWidth=\"1\"/>");
        x.Append("</cols><sheetData>");
        for (var r = 0; r < b.Zeilen.Count; r++)
        {
            x.Append($"<row r=\"{r + 1}\">");
            for (var c = 0; c < b.Zeilen[r].Length; c++)
            {
                var w = b.Zeilen[r][c];
                if (w is null) continue;
                var bezug = Spalte(c) + (r + 1);
                var stil = r == 0 ? 1 : b.Umbruchspalten?.Contains(c) == true ? 2 : 0;
                if (w is long or int) x.Append(inv, $"<c r=\"{bezug}\" s=\"{stil}\"><v>{w}</v></c>");
                else if (w is double d) x.Append(inv, $"<c r=\"{bezug}\" s=\"{stil}\"><v>{d:R}</v></c>");
                else x.Append($"<c r=\"{bezug}\" s=\"{stil}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{SecurityElement.Escape(w.ToString())}</t></is></c>");
            }
            x.Append("</row>");
        }
        return x.Append("</sheetData></worksheet>").ToString();
    }

    /// <summary>0 → A, 25 → Z, 26 → AA …</summary>
    public static string Spalte(int i)
    {
        var s = "";
        for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s;
        return s;
    }
}
