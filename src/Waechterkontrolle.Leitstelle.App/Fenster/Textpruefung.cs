using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>
/// Rechtschreibprüfung (Deutsch) für mehrzeilige Textfelder: rote Wellenlinie, Vorschläge per Rechtsklick und
/// „Zum Wörterbuch hinzufügen“ (eigenes Wörterbuch woerterbuch.lex im Datenordner).
/// </summary>
public static class Textpruefung
{
    private static readonly Uri Lex = new(Path.Combine(App.DatenOrdner, "woerterbuch.lex"));
    private static readonly object Sperre = new();

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextBox, object> Fertig = [];

    public static void Aktivieren(TextBox t)
    {
        if (!Fertig.TryAdd(t, Sperre)) return;   // Loaded kann mehrfach feuern
        t.Language = XmlLanguage.GetLanguage("de-DE");
        t.SpellCheck.IsEnabled = true;
        lock (Sperre)
            if (File.Exists(Lex.LocalPath) && !t.SpellCheck.CustomDictionaries.Contains(Lex)) t.SpellCheck.CustomDictionaries.Add(Lex);
        t.ContextMenuOpening += Menue;
    }

    private static void Menue(object sender, ContextMenuEventArgs e)
    {
        if (sender is not TextBox t) return;
        // Rechtsklick: Wort unter der Maus; per Tastatur (Menütaste) das Wort am Cursor
        var idx = e.CursorLeft >= 0 && t.GetCharacterIndexFromPoint(new Point(e.CursorLeft, e.CursorTop), true) is var i and >= 0 ? i : t.CaretIndex;
        var fehler = t.GetSpellingError(idx);
        var menue = new ContextMenu();
        if (fehler is not null)
        {
            var wort = WortBei(t, idx);
            foreach (var v in fehler.Suggestions.Take(6))
            {
                var mi = new MenuItem { Header = v, FontWeight = FontWeights.Bold };
                mi.Click += (_, _) => fehler.Correct(v);
                menue.Items.Add(mi);
            }
            if (menue.Items.Count == 0) menue.Items.Add(new MenuItem { Header = "(keine Vorschläge)", IsEnabled = false });
            menue.Items.Add(new Separator());
            var ign = new MenuItem { Header = "Alle ignorieren" };
            ign.Click += (_, _) => fehler.IgnoreAll();
            menue.Items.Add(ign);
            var neu = new MenuItem { Header = $"„{wort}“ zum Wörterbuch hinzufügen" };
            neu.Click += (_, _) => Hinzufuegen(t, wort);
            menue.Items.Add(neu);
            menue.Items.Add(new Separator());
        }
        foreach (var (kopf, cmd) in new[] { ("Ausschneiden", ApplicationCommands.Cut), ("Kopieren", ApplicationCommands.Copy), ("Einfügen", ApplicationCommands.Paste) })
            menue.Items.Add(new MenuItem { Header = kopf, Command = cmd, CommandTarget = t });
        t.ContextMenu = menue;
    }

    private static string WortBei(TextBox t, int idx)
    {
        var start = t.GetSpellingErrorStart(idx);
        var laenge = t.GetSpellingErrorLength(idx);
        return start >= 0 && laenge > 0 && start + laenge <= t.Text.Length ? t.Text.Substring(start, laenge) : "";
    }

    private static void Hinzufuegen(TextBox quelle, string wort)
    {
        if (wort.Length == 0) return;
        try
        {
            lock (Sperre)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Lex.LocalPath)!);
                var zeilen = File.Exists(Lex.LocalPath) ? File.ReadAllLines(Lex.LocalPath, Encoding.UTF8).ToList() : ["#LID 1031"];
                if (!zeilen.Contains(wort, StringComparer.OrdinalIgnoreCase)) zeilen.Add(wort);
                File.WriteAllLines(Lex.LocalPath, zeilen, new UTF8Encoding(false));
            }
            // Neu laden: raus und wieder rein, sonst liest WPF die Datei nicht erneut
            if (quelle.SpellCheck.CustomDictionaries.Contains(Lex)) quelle.SpellCheck.CustomDictionaries.Remove(Lex);
            quelle.SpellCheck.CustomDictionaries.Add(Lex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"Das Wörterbuch konnte nicht gespeichert werden:\n{ex.Message}", "Rechtschreibung", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
