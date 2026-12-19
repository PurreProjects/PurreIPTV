using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace PurreIPTV.App.Controls;

/// <summary>Short ways to build the small menus that open from a button.</summary>
public static class Menus
{
    public static ContextMenu At(UIElement button, PlacementMode placement = PlacementMode.Bottom) => new() { PlacementTarget = button, Placement = placement };

    public static MenuItem Add(this ContextMenu menu, string text, Action choose, bool isOn = false)
    {
        // A plain text block, because an underscore in a name would otherwise become a shortcut key.
        var item = new MenuItem { Header = new TextBlock { Text = text }, IsChecked = isOn };
        System.Windows.Automation.AutomationProperties.SetName(item, text);
        item.Click += (_, _) => choose();
        menu.Items.Add(item);
        return item;
    }

    public static void AddHeading(this ContextMenu menu, string text) => menu.Items.Add(new MenuItem { Header = new TextBlock { Text = text }, IsEnabled = false });
}
