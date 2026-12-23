using System.Security.Cryptography;
using System.Text;

namespace Waechterkontrolle.Leitstelle.Core.Qr;

/// <summary>
/// Verschlüsselter QR-Inhalt der Kontrollpunkte – dasselbe Format liest die
/// Streife-App (App.kt, qrDecode): Base64URL( nonce[9] + Chiffre + MAC[8] ), Stromchiffre aus HMAC-SHA256.
/// </summary>
public static class QrInhalt
{
    public static string NeuerSchluessel() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public static string ReineId(string s) => s.Trim().Replace('|', '-').Replace('/', '-');

    public static string Verschluesseln(string schluesselB64, string objektId, string kpId, string standort, byte[]? nonce = null)
    {
        var (enc, mac) = Schluessel(schluesselB64);
        nonce ??= RandomNumberGenerator.GetBytes(9);
        var klar = Encoding.UTF8.GetBytes(string.Join('\x1f', ReineId(objektId), ReineId(kpId), standort.Replace('\x1f', ' ')));
        var chiffre = Xor(klar, Strom(enc, nonce, klar.Length));
        var tag = HMACSHA256.HashData(mac, (byte[])[.. nonce, .. chiffre])[..8];
        return Convert.ToBase64String([.. nonce, .. chiffre, .. tag]).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    public static (string ObjektId, string KpId, string Standort)? Entschluesseln(string schluesselB64, string token)
    {
        try
        {
            var t = token.Trim().Replace('-', '+').Replace('_', '/');
            var roh = Convert.FromBase64String(t + new string('=', (4 - t.Length % 4) % 4));
            if (roh.Length < 18) return null;
            var (enc, mac) = Schluessel(schluesselB64);
            var nonce = roh[..9];
            var chiffre = roh[9..^8];
            var soll = HMACSHA256.HashData(mac, (byte[])[.. nonce, .. chiffre])[..8];
            if (!CryptographicOperations.FixedTimeEquals(soll, roh[^8..])) return null;
            var teile = new UTF8Encoding(false, true).GetString(Xor(chiffre, Strom(enc, nonce, chiffre.Length))).Split('\x1f');
            return teile.Length == 3 ? (teile[0], teile[1], teile[2]) : null;
        }
        catch (Exception e) when (e is FormatException or DecoderFallbackException)
        {
            return null;   // kein gültiger Code
        }
    }

    private static (byte[] Enc, byte[] Mac) Schluessel(string b64)
    {
        var key = Convert.FromBase64String(b64);
        return (HMACSHA256.HashData(key, "enc"u8.ToArray()), HMACSHA256.HashData(key, "mac"u8.ToArray()));
    }

    private static byte[] Strom(byte[] enc, byte[] nonce, int laenge)
    {
        var aus = new List<byte>(laenge + 32);
        for (var i = 0; aus.Count < laenge; i++)
        {
            byte[] zaehler = [(byte)(i >> 24), (byte)(i >> 16), (byte)(i >> 8), (byte)i];
            aus.AddRange(HMACSHA256.HashData(enc, (byte[])[.. nonce, .. zaehler]));
        }
        return [.. aus.Take(laenge)];
    }

    private static byte[] Xor(byte[] a, byte[] b) => [.. a.Select((x, i) => (byte)(x ^ b[i]))];
}
