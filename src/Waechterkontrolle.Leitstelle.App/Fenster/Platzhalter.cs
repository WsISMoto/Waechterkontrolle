using Waechterkontrolle.Leitstelle.Core.Ereignisse;
using Waechterkontrolle.Leitstelle.Core;

namespace Waechterkontrolle.Leitstelle.App.Fenster;

// Vorläufige Seiten – werden Reiter für Reiter durch die echten ersetzt.
public abstract class PlatzhalterSeite : Seite
{
    protected PlatzhalterSeite(IHaupt h, string titel) : base(h)
    {
        var p = new System.Windows.Controls.StackPanel();
        p.Children.Add(Ui.Titel(titel));
        p.Children.Add(Ui.Hinweis("Diese Seite wird gerade nach C# übertragen.", 500));
        Content = p;
    }
}



