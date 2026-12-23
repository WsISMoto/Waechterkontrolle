using QRCoder;

namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>QR-Code als Modul-Matrix (Fehlerkorrektur M, kleinste passende Version) – gezeichnet wird in der Oberfläche.</summary>
public static class QrMatrix
{
    /// <summary>true = dunkles Modul. Ohne Ruhezone; die Oberfläche lässt 4 Module Rand.</summary>
    public static bool[][] Erzeugen(string inhalt)
    {
        using var gen = new QRCodeGenerator();
        using var daten = gen.CreateQrCode(inhalt, QRCodeGenerator.ECCLevel.M, forceUtf8: false);
        var m = daten.ModuleMatrix;   // enthält die Ruhezone (4 Module)
        var n = m.Count - 8;
        var aus = new bool[n][];
        for (var y = 0; y < n; y++) { aus[y] = new bool[n]; for (var x = 0; x < n; x++) aus[y][x] = m[y + 4][x + 4]; }
        return aus;
    }
}
