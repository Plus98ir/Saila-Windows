using System.Windows.Controls;
using System.Windows.Media;

namespace v2rayN.Views;

public enum SailaPage
{
    Home,
    Servers,
    Add,
    Settings,
    Edit
}

public static class SailaTemplate
{
    // Named elements inside a ControlTemplate get no code-behind field; look them up on the templated control.
    public static T Part<T>(Control owner, string name) where T : class
    {
        owner.ApplyTemplate();
        return (T)owner.Template.FindName(name, owner);
    }
}

// The two edit pages shown inside the main window instead of v2rayN's server windows.
public interface ISailaEditPage
{
    event Action? Cancelled;
    void SetWide(bool wide);
}

public static class SailaEditTheme
{
    public static void Apply(FrameworkElement page)
    {
        var ui = AppManager.Instance.Config.UiItem;
        var look = ui.SailaLook ?? "Nexus";
        Brush text = look == "White" ? new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A)) : Brushes.White;
        Brush muted = new SolidColorBrush(look switch
        {
            "White" => Color.FromRgb(0x47, 0x55, 0x69),
            "Glass" => Color.FromRgb(0xCB, 0xD5, 0xE1),
            _ => Color.FromRgb(0x94, 0xA3, 0xB8),
        });
        Brush card = look switch
        {
            "White" => new SolidColorBrush(Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF)),
            "Glass" => new SolidColorBrush(Color.FromArgb(0xC4, 0x12, 0x12, 0x1A)),
            "Black" => new SolidColorBrush(Color.FromRgb(0x10, 0x11, 0x15)),
            _ => new LinearGradientBrush(Color.FromArgb(0xD6, 0x14, 0x15, 0x21), Color.FromArgb(0xD6, 0x0C, 0x0D, 0x16), new Point(0, 0), new Point(0, 1)),
        };
        Brush border = new SolidColorBrush(look switch
        {
            "White" => Color.FromRgb(0xE2, 0xE7, 0xF0),
            "Glass" => Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF),
            "Black" => Color.FromRgb(0x22, 0x24, 0x2C),
            _ => Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF),
        });
        page.Resources["SailaEditText"] = text;
        page.Resources["SailaEditMuted"] = muted;
        page.Resources["SailaEditCardBg"] = card;
        page.Resources["SailaEditCardBorder"] = border;
        page.Resources["SailaEditAccent"] = new SolidColorBrush(SailaHomeView.ParseColor(ui.SailaAccent ?? "#7AB0FF"));
    }
}
