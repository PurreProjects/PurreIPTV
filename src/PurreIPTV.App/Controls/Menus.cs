using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace PurreIPTV.App.Controls;

/// <summary>Short ways to build the small menus that open from a button. Their look is in Theme.xaml.</summary>
public static class Menus
{
    public static ContextMenu At(UIElement button, PlacementMode placement = PlacementMode.Bottom) => new() { PlacementTarget = button, Placement = placement };

    /// <param name="icon">A symbol from Segoe MDL2 Assets, shown on the left.</param>
    /// <param name="detail">Grey text on the right, such as a number.</param>
    public static MenuItem Add(this ContextMenu menu, string text, Action choose, bool isOn = false, string? icon = null, string? detail = null)
    {
        var item = Item(text, isOn, choose);
        if (icon is not null) item.Icon = Symbol(icon);
        if (detail is not null) item.InputGestureText = detail;
        menu.Items.Add(item);
        return item;
    }

    public static MenuItem Item(string text, bool isOn, Action choose)
    {
        // A plain text block, because an underscore in a name would otherwise become a shortcut key.
        var item = new MenuItem { Header = new TextBlock { Text = text }, IsChecked = isOn };
        System.Windows.Automation.AutomationProperties.SetName(item, text);
        item.Click += (_, _) => choose();
        return item;
    }

    public static MenuItem Heading(string text) => new() { Header = text, Style = (Style)Application.Current.FindResource("MenuHeading") };

    public static void AddHeading(this ContextMenu menu, string text) => menu.Items.Add(Heading(text));

    public static void AddSeparator(this ContextMenu menu) => menu.Items.Add(new Separator());

    public static TextBlock Symbol(string glyph) => new()
    {
        Text = glyph, FontFamily = (FontFamily)Application.Current.FindResource("Icons"), FontSize = 16,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };
}
