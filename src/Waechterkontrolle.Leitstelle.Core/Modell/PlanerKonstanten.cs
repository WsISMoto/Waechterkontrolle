namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>Feste Werte der Tourenplanung.</summary>
public static class PlanerKonstanten
{
    public const string Alle = "Alle Reviere";
    public const string Ohne = "ohne Revier";
    public const string AlleTage = "Alle";

    public static readonly string[] Tage = ["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"];

    public static readonly string[] Monate =
        ["Jan", "Feb", "Mär", "Apr", "Mai", "Jun", "Jul", "Aug", "Sep", "Okt", "Nov", "Dez"];

    public static readonly string[] WochentageLang =
        ["Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag", "Sonntag"];

    public static readonly string[] Dienste = ["Nachtrevier", "Verschluss", "Spätdienst", "Tagesrevier"];

    public static readonly string[] TourArten = ["Nacht", "Tag (Sa/So)"];

    public static readonly string[] DefaultReviere = ["1", "2", "3", "4"];

    /// <summary>Wochentag mit Montag = 0.</summary>
    public static int Wochentag(DateTime d) => ((int)d.DayOfWeek + 6) % 7;
}
