namespace Waechterkontrolle.Leitstelle.Core;

/// <summary>Name und Version des Programms (Version aus Directory.Build.props).</summary>
public static class Programm
{
    public const string Name = "Wächterkontrolle Leitstelle";

    /// <summary>Name des Datenordners in %APPDATA% und des Standardordners in der Nextcloud.</summary>
    public const string DatenName = "Waechterkontrolle";

    public static string Version =>
        typeof(Programm).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";
}
