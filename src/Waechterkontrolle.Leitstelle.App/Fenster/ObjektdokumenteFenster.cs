using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Waechterkontrolle.Leitstelle.Core;
using Waechterkontrolle.Leitstelle.Core.Wachbuch;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

/// <summary>PDF-Unterlagen eines Objekts (Bedienung Alarmanlage …): hochladen, ansehen, löschen. Die Handys laden sie bei Bedarf.</summary>
public sealed class ObjektdokumenteFenster : DialogFenster
{
    private readonly IHaupt _h;
    private readonly string _oid;
    private readonly ListBox _liste = new() { Height = 220, Width = 560 };

    public ObjektdokumenteFenster(IHaupt h, string oid, string objektName) : base($"PDF-Unterlagen – Objekt {oid} {objektName}".TrimEnd())
    {
        _h = h;
        _oid = oid;
        Owner = h.Fenster;
        Inhalt.Children.Add(_liste);
        Inhalt.Children.Add(Ui.Hinweis("Die Fahrer sehen diese PDFs in der App beim Objekt („📄 PDF-Unterlagen“). Ein vorhandener Name wird nie überschrieben.", 560));
        var leiste = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var k in new[] { Ui.Knopf("＋ PDF hinzufügen …", (_, _) => Hinzufuegen(), primaer: true), Ui.Knopf("Öffnen", (_, _) => Oeffnen()),
                     Ui.Knopf("Löschen", (_, _) => Loeschen()), Ui.Knopf("Schließen", (_, _) => Close()) })
        {
            k.Margin = new Thickness(0, 0, 6, 6);
            leiste.Children.Add(k);
        }
        Inhalt.Children.Add(leiste);
        _liste.MouseDoubleClick += (_, _) => Oeffnen();
        Loaded += (_, _) => Laden();
    }

    private async void Laden()
    {
        if (_h.Dav() is not { } dav) return;
        await Ausfuehren(() => Objektdokumente.Liste(dav, _oid), liste => _liste.ItemsSource = liste);
    }

    private async void Hinzufuegen()
    {
        if (_h.Dav() is not { } dav) return;
        var dlg = new OpenFileDialog { Multiselect = true, Title = "PDF-Unterlagen auswählen", Filter = "PDF-Dateien|*.pdf" };
        if (dlg.ShowDialog(this) != true) return;
        var dateien = new List<(string Name, byte[] Inhalt)>();
        foreach (var f in dlg.FileNames)
        {
            try
            {
                var bytes = File.ReadAllBytes(f);
                if (Objektdokumente.Pruefen(Path.GetFileName(f), bytes) is { } fehler) { Ui.Warnung(this, "PDF", fehler); continue; }
                dateien.Add((Path.GetFileName(f), bytes));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Ui.Warnung(this, "PDF", $"{Path.GetFileName(f)} konnte nicht gelesen werden:\n{e.Message}");
            }
        }

        if (dateien.Count == 0) return;
        await Ausfuehren(() =>
        {
            foreach (var (name, inhalt) in dateien) Objektdokumente.Hinzufuegen(dav, _oid, name, inhalt);
            return Objektdokumente.Liste(dav, _oid);
        }, liste => { _liste.ItemsSource = liste; _h.Status($"{dateien.Count} PDF(s) für Objekt {_oid} hochgeladen"); });
    }

    private async void Oeffnen()
    {
        if (_liste.SelectedItem is not string name) { Ui.Info(this, "PDF", "Bitte zuerst eine PDF in der Liste markieren."); return; }
        if (_h.Dav() is not { } dav) return;
        await Ausfuehren(() => Objektdokumente.Laden(dav, _oid, name), bytes =>
        {
            if (bytes is null) { Ui.Warnung(this, "PDF", "Die Datei gibt es in der Nextcloud nicht mehr."); return; }
            var ziel = Path.Combine(Directory.CreateTempSubdirectory("wk-pdf").FullName, KundenWachbuch.SafeName(name));
            File.WriteAllBytes(ziel, bytes);
            Process.Start(new ProcessStartInfo(ziel) { UseShellExecute = true });
        });
    }

    private async void Loeschen()
    {
        if (_liste.SelectedItem is not string name) { Ui.Info(this, "PDF", "Bitte zuerst eine PDF in der Liste markieren."); return; }
        if (!Ui.Frage(this, "PDF löschen", $"„{name}“ endgültig löschen?\n\nDie Fahrer sehen sie danach nicht mehr in der App (auf Handys, die sie schon geladen haben, bleibt sie bis zum nächsten Abgleich).")) return;
        if (_h.Dav() is not { } dav) return;
        await Ausfuehren(() => { Objektdokumente.Loeschen(dav, _oid, name); return Objektdokumente.Liste(dav, _oid); },
            liste => { _liste.ItemsSource = liste; _h.Status($"PDF „{name}“ gelöscht"); });
    }

    private async Task Ausfuehren<T>(Func<T> arbeit, Action<T> fertig)
    {
        try
        {
            fertig(await _h.Hintergrund(arbeit));
        }
        catch (Exception e) when (e is PlanerFehler or IOException or HttpRequestException or ArgumentException)
        {
            Ui.Warnung(this, "PDF-Unterlagen", e.Message);
        }
    }
}
