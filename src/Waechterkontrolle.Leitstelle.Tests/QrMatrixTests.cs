using Waechterkontrolle.Leitstelle.Core;

namespace Waechterkontrolle.Leitstelle.Tests;

public sealed class QrMatrixTests
{
    [Theory]
    [InlineData("kurz")]
    [InlineData("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8gISIjJCUmJygpKissLS4vMDEyMzQ1Njc4OTo7PD0-P0")]
    public void MatrixIstQuadratischMitGueltigerQrGroesse(string inhalt)
    {
        var m = QrMatrix.Erzeugen(inhalt);
        Assert.Equal(1, m.Length % 4);   // QR-Version v hat 4·v + 17 Module
        Assert.True(m.Length >= 21);
        Assert.All(m, z => Assert.Equal(m.Length, z.Length));
    }
}
