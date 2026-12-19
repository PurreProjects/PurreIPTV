using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using PurreIPTV.App.Controls;
using PurreIPTV.App.ViewModels;
using PurreIPTV.Core;

namespace PurreIPTV.App.Dialogs;

/// <summary>Finds one channel by name.</summary>
public sealed class ChannelWindow : Dialog
{
    public Channel? Chosen { get; private set; }

    public ChannelWindow(MainModel model) : base("Add a channel", 520)
    {
        var search = new TextBox { Margin = new Thickness(0, 16, 0, 12) };
        Ui.SetHint(search, "Search channels");
        System.Windows.Automation.AutomationProperties.SetName(search, "Find a channel");
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(Channel.Name)));
        text.SetValue(MarginProperty, new Thickness(6, 9, 6, 9));
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        var list = new ListBox
        {
            Height = 420, ItemTemplate = new DataTemplate { VisualTree = text }, Foreground = System.Windows.Media.Brushes.White,
            Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = Cursors.Hand,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        var named = new Style(typeof(ListBoxItem));
        named.Setters.Add(new Setter(System.Windows.Automation.AutomationProperties.NameProperty, new Binding(nameof(Channel.Name))));
        list.ItemContainerStyle = named;
        void Show() => list.ItemsSource = model.Shown.Channels.Where(c => c.Name.Contains(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
        search.TextChanged += (_, _) => Show();
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not Channel channel) return;
            Chosen = channel;
            DialogResult = true;
        };
        Show();
        var page = new StackPanel { Margin = new Thickness(28, 22, 28, 24) };
        page.Children.Add(MakeText("Add a channel", 30, bold: true));
        page.Children.Add(search);
        page.Children.Add(list);
        Content = page;
        Loaded += (_, _) => search.Focus();
    }
}
