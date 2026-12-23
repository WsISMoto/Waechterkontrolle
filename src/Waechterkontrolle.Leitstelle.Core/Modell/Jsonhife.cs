using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>
/// Liest und schreibt die JSON-Dateien: beschädigte Dateien werden gesichert statt still verworfen,
/// geschrieben wird atomar, Umlaute bleiben lesbar.
/// </summary>
public static class Jsonhife
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public static readonly JsonSerializerOptions Schreib = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Inhalt der Datei als Text, wie er geschrieben wird (Einrückung 2, Umlaute unverändert).</summary>
    public static string Serialisieren(JsonNode? inhalt) => inhalt?.ToJsonString(Schreib) ?? "null";

    /// <summary>JSON laden; null, wenn die Datei fehlt, leer oder beschädigt ist (vorher gesichert).</summary>
    public static JsonNode? Laden(string pfad)
    {
        for (var versuch = 0; versuch < 2; versuch++)
        {
            try
            {
                if (!File.Exists(pfad)) return null;
                var text = File.ReadAllText(pfad, Utf8);
                if (string.IsNullOrWhiteSpace(text)) return null;
                return JsonNode.Parse(text);
            }
            catch (JsonException)
            {
                DefektSichern(pfad);
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (versuch == 0) { Thread.Sleep(400); continue; }   // kurz gesperrt (Virenscanner)
                return null;
            }
        }
        return null;
    }

    private static void DefektSichern(string pfad)
    {
        try
        {
            var sicherung = pfad + $".defekt-{DateTime.Now:yyyyMMdd-HHmmss}.bak";
            if (File.Exists(pfad) && !File.Exists(sicherung)) File.Copy(pfad, sicherung);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Sicherung nicht möglich – Datei bleibt unverändert liegen
        }
    }

    /// <summary>Atomar speichern (temporäre Datei, dann ersetzen).</summary>
    public static void Speichern(string pfad, JsonNode? inhalt)
    {
        var voll = Path.GetFullPath(pfad);
        var ordner = Path.GetDirectoryName(voll)!;
        Directory.CreateDirectory(ordner);
        var tmp = Path.Combine(ordner, Path.GetFileName(voll) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        try
        {
            var bytes = Utf8.GetBytes(Serialisieren(inhalt));
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                f.Write(bytes);
                f.Flush(flushToDisk: true);
            }
            File.Move(tmp, voll, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { }
        }
    }
}

/// <summary>Zugriff auf die JSON-Werte.</summary>
public static class J
{
    public static string Text(JsonObject? o, string name)
    {
        if (o is null || !o.TryGetPropertyValue(name, out var v) || v is null) return "";
        if (v is JsonValue w)
        {
            if (w.TryGetValue<string>(out var s)) return s;
            if (w.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (w.TryGetValue<long>(out var n)) return n.ToString(CultureInfo.InvariantCulture);
            if (w.TryGetValue<double>(out var d))
                return d == Math.Floor(d) && Math.Abs(d) < 1e15
                    ? ((long)d).ToString(CultureInfo.InvariantCulture)
                    : d.ToString(CultureInfo.InvariantCulture);
        }
        return v.ToJsonString();
    }

    public static int Zahl(JsonObject? o, string name, int standard = 0)
    {
        if (o is null || !o.TryGetPropertyValue(name, out var v) || v is null) return standard;
        if (v is JsonValue w)
        {
            if (w.TryGetValue<int>(out var i)) return i;
            if (w.TryGetValue<long>(out var l)) return (int)Math.Clamp(l, int.MinValue, int.MaxValue);
            if (w.TryGetValue<double>(out var d)) return (int)Math.Truncate(d);
            if (w.TryGetValue<string>(out var s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p)) return p;
        }
        return standard;
    }

    public static bool Haken(JsonObject? o, string name)
    {
        if (o is null || !o.TryGetPropertyValue(name, out var v) || v is null) return false;
        if (v is JsonValue w)
        {
            if (w.TryGetValue<bool>(out var b)) return b;
            if (w.TryGetValue<int>(out var i)) return i != 0;
            if (w.TryGetValue<string>(out var s)) return s is "True" or "true" or "1";
        }
        return false;
    }

    public static JsonArray? Array(JsonObject? o, string name) =>
        o is not null && o.TryGetPropertyValue(name, out var v) ? v as JsonArray : null;

    public static List<string> Liste(JsonObject? o, string name)
    {
        var arr = Array(o, name);
        var liste = new List<string>();
        if (arr is null) return liste;
        foreach (var x in arr)
        {
            if (x is JsonValue w && w.TryGetValue<string>(out var s)) liste.Add(s);
            else if (x is null) liste.Add("");
        }
        return liste;
    }

    public static List<int> Zahlen(JsonObject? o, string name)
    {
        var arr = Array(o, name);
        var liste = new List<int>();
        if (arr is null) return liste;
        foreach (var x in arr)
        {
            if (x is JsonValue w)
            {
                if (w.TryGetValue<int>(out var i)) { liste.Add(i); continue; }
                if (w.TryGetValue<long>(out var l)) { liste.Add((int)l); continue; }
                if (w.TryGetValue<string>(out var s) && int.TryParse(s, out var p)) liste.Add(p);
            }
        }
        return liste;
    }

    public static void Setzen(JsonObject o, string name, string wert) => o[name] = JsonValue.Create(wert);
    public static void Setzen(JsonObject o, string name, int wert) => o[name] = JsonValue.Create(wert);
    public static void Setzen(JsonObject o, string name, bool wert) => o[name] = JsonValue.Create(wert);

    public static void Entfernen(JsonObject o, string name) => o.Remove(name);

    /// <summary>Leer: null, "", [], {} (Zahlen und false gelten als Inhalt).</summary>
    public static bool IstLeer(JsonNode? v)
    {
        switch (v)
        {
            case null: return true;
            case JsonArray a: return a.Count == 0;
            case JsonObject o: return o.Count == 0;
            case JsonValue w:
                return w.GetValueKind() switch
                {
                    JsonValueKind.Null => true,
                    JsonValueKind.String => w.TryGetValue<string>(out var s) && s.Length == 0,
                    _ => false,
                };
            default: return false;
        }
    }

    /// <summary>Vergleichbarer Text eines Werts (Schlüssel sortiert) – für inhaltliche Gleichheit.</summary>
    public static string Kanonisch(JsonNode? v) => v switch
    {
        null => "null",
        JsonObject o => "{" + string.Join(",", o.OrderBy(k => k.Key, StringComparer.Ordinal)
            .Select(k => JsonSerializer.Serialize(k.Key) + ":" + Kanonisch(k.Value))) + "}",
        JsonArray a => "[" + string.Join(",", a.Select(Kanonisch)) + "]",
        JsonValue w => w.ToJsonString(),
        _ => v.ToJsonString(),
    };

    public static bool Gleich(JsonNode? a, JsonNode? b) =>
        ReferenceEquals(a, b) || Kanonisch(a) == Kanonisch(b);

    public static bool GleichFolge(IEnumerable<JsonObject> a, IEnumerable<JsonObject> b)
    {
        var x = a.ToList();
        var y = b.ToList();
        if (x.Count != y.Count) return false;
        for (var i = 0; i < x.Count; i++) if (!Gleich(x[i], y[i])) return false;
        return true;
    }

    /// <summary>Liste von Objekten aus einem JSON-Array (Nicht-Objekte werden übersprungen).</summary>
    public static List<JsonObject> ObjektListe(JsonNode? knoten)
    {
        var liste = new List<JsonObject>();
        if (knoten is JsonArray arr)
            foreach (var x in arr)
                if (x is JsonObject o) liste.Add(o);
        return liste;
    }

    public static JsonArray AlsArray(IEnumerable<JsonObject> objekte)
    {
        var arr = new JsonArray();
        foreach (var o in objekte) arr.Add(o.DeepClone());
        return arr;
    }
}
