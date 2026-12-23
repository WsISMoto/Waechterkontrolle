using Waechterkontrolle.Leitstelle.Core.Nextcloud;
using Waechterkontrolle.Leitstelle.Core.Wachbuch;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>
/// PDF-Unterlagen je Objekt (Bedienung Alarmanlage, Schlüsselplan …): Nextcloud <c>Objektdokumente/&lt;Objekt-ID&gt;/&lt;Name&gt;.pdf</c>.
/// Die Handy-App lädt sie bei Bedarf und zeigt sie am Objekt an.
/// </summary>
public static class Objektdokumente
{
    public const string Ordner = "Objektdokumente";
    public const long MaxBytes = 25L * 1024 * 1024;

    public static string ObjektOrdner(string oid) => $"{Ordner}/{KundenWachbuch.SafeName(oid)}";

    public static List<string> Liste(Dav dav, string oid) =>
        [.. dav.Dateien(ObjektOrdner(oid)).Where(n => n.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Prüft Größe und PDF-Kennung. null = in Ordnung, sonst die Meldung für den Benutzer.</summary>
    public static string? Pruefen(string dateiname, byte[] inhalt)
    {
        if (!dateiname.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return $"{dateiname}: nur PDF-Dateien sind erlaubt.";
        if (inhalt.Length == 0) return $"{dateiname}: die Datei ist leer.";
        if (inhalt.Length > MaxBytes) return $"{dateiname}: größer als {MaxBytes / 1024 / 1024} MB.";
        if (inhalt.Length < 5 || inhalt[0] != '%' || inhalt[1] != 'P' || inhalt[2] != 'D' || inhalt[3] != 'F') return $"{dateiname}: das ist keine gültige PDF-Datei.";
        return null;
    }

    /// <summary>Lädt die PDF hoch; ein vorhandener Name wird nie überschrieben („Name (2).pdf“). → gespeicherter Name.</summary>
    public static string Hinzufuegen(Dav dav, string oid, string dateiname, byte[] inhalt)
    {
        var name = KundenWachbuch.SafeName(Path.GetFileName(dateiname));
        if (Pruefen(name, inhalt) is { } fehler) throw new ArgumentException(fehler);
        var vorhanden = Liste(dav, oid).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var basis = name[..^4];
        for (var i = 2; vorhanden.Contains(name); i++) name = $"{basis} ({i}).pdf";
        dav.Schreiben($"{ObjektOrdner(oid)}/{name}", inhalt, "application/pdf", nurWennNeu: true);
        return name;
    }

    public static byte[]? Laden(Dav dav, string oid, string name) => dav.Get($"{ObjektOrdner(oid)}/{KundenWachbuch.SafeName(name)}");

    public static void Loeschen(Dav dav, string oid, string name) => dav.Loeschen($"{ObjektOrdner(oid)}/{KundenWachbuch.SafeName(name)}");
}
