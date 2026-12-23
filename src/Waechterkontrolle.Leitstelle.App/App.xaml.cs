using System.IO;
using System.Windows;
using Waechterkontrolle.Common.Wpf;
using Waechterkontrolle.Leitstelle.App.Fenster;
using Waechterkontrolle.Leitstelle.Core;

namespace Waechterkontrolle.Leitstelle.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--auto"))
        {
            Automatik.Headless(DatenOrdner, DateTime.Now);   // Aufgabenplanung: ohne Fenster
            Shutdown();
            return;
        }
        Design.Anwenden(this, Farbschema.Hell);
        // Mehrzeilige Textfelder: Text oben links beginnen lassen (nicht mittig)
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.TextBox), FrameworkElement.LoadedEvent, new RoutedEventHandler((o, _) =>
        {
            if (o is System.Windows.Controls.TextBox t && (t.AcceptsReturn || t.TextWrapping != TextWrapping.NoWrap)) { t.VerticalContentAlignment = VerticalAlignment.Top; t.Padding = new Thickness(6, 6, 6, 6); Fenster.Textpruefung.Aktivieren(t); }
        }));

        DispatcherUnhandledException += (_, a) =>
        {
            Protokolliere(a.Exception);
            MessageBox.Show($"Unerwarteter Fehler:\n{a.Exception.Message}\n\nDetails stehen in {FehlerDatei}",
                "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
            a.Handled = true;
        };

        var haupt = new HauptFenster();
        MainWindow = haupt;
        haupt.Show();
    }

    /// <summary>
    /// Ordner der lokalen Daten (%APPDATA%\Waechterkontrolle).
    /// „--datenordner &lt;Pfad&gt;“ nimmt einen anderen Ordner (gefahrlos ausprobieren).
    /// </summary>
    public static string DatenOrdner { get; } = AngegebenerOrdner() ?? LeitstelleDaten.StandardOrdner();

    private static string? AngegebenerOrdner()
    {
        var args = Environment.GetCommandLineArgs();
        var i = Array.IndexOf(args, "--datenordner");
        return i > 0 && i + 1 < args.Length ? Path.GetFullPath(args[i + 1]) : null;
    }

    public static string FehlerDatei { get; } = Path.Combine(DatenOrdner, "fehler.log");

    /// <summary>Unerwarteten Fehler mit Zeitstempel in fehler.log schreiben.</summary>
    public static void Protokolliere(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(DatenOrdner);
            File.AppendAllText(FehlerDatei, $"--- {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n{ex}\n\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Protokoll nicht schreibbar – Fehlermeldung erscheint trotzdem
        }
    }
}
