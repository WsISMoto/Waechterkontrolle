namespace Waechterkontrolle.Leitstelle.Core;

public static class Spalten
{
    /// <summary>
    /// Spaltenbreiten aus den natürlichen Inhaltsbreiten: passt alles, bekommt <paramref name="dehnen"/> den Rest;
    /// sonst werden die breitesten Spalten auf eine gemeinsame Obergrenze gekürzt (Text bricht dort um).
    /// Unter <paramref name="min"/> wird nicht gekürzt – dann entsteht ein Laufbalken.
    /// </summary>
    public static double[] Breiten(IReadOnlyList<double> natur, double verfuegbar, int dehnen, double min = 110)
    {
        var w = natur.ToArray();
        var summe = w.Sum();
        if (summe <= verfuegbar)
        {
            if (dehnen >= 0) w[dehnen] += verfuegbar - summe;
            return w;
        }
        double unten = min, oben = Math.Max(min, w.Max());
        for (var i = 0; i < 40; i++)
        {
            var c = (unten + oben) / 2;
            if (natur.Sum(x => Math.Min(x, c)) > verfuegbar) oben = c; else unten = c;
        }
        return [.. natur.Select(x => Math.Min(x, unten))];
    }
}
