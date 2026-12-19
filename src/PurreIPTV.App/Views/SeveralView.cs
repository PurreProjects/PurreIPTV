using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using PurreIPTV.App.Controls;
using PurreIPTV.App.Dialogs;
using PurreIPTV.App.Services;
using PurreIPTV.App.ViewModels;
using PurreIPTV.Core;

namespace PurreIPTV.App.Views;

/// <summary>Up to four channels at the same time. One of them has the sound.</summary>
public sealed class SeveralView : UserControl
{
    private const int Most = 4;
    private readonly Grid page = new() { Margin = new Thickness(40, 18, 40, 24) };
    private readonly Grid tiles = new();
    private readonly TextBlock note = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly List<Tile> open = [];
    private bool running;

    /// <param name="Root">What is on the screen for this channel.</param>
    private sealed record Tile(Channel Channel, Player Player, VideoHost Host, Grid Root, Button Sound);

    public SeveralView()
    {
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition());
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var back = MakeButton("Back to Live TV", () => Model.Screen = Screen.Live);
        back.Margin = new Thickness(0, 0, 18, 0);
        top.Children.Add(back);
        top.Children.Add(note);
        page.Children.Add(top);
        Grid.SetRow(tiles, 1);
        page.Children.Add(tiles);
        Content = page;
    }

    private MainModel Model => (MainModel)DataContext;

    /// <summary>The subscription decides how many streams may run at once.</summary>
    private int Allowed => Model.Library.MaxStreams is > 0 and var n ? Math.Min(n, Most) : Most;

    public void Start()
    {
        running = true;
        if (open.Count == 0 && Model.Live.Current is { } channel) Open(channel);
        Arrange();
    }

    public void Stop()
    {
        if (!running) return;
        running = false;
        foreach (var tile in open) _ = tile.Player.CloseAsync();
        open.Clear();
        tiles.Children.Clear();
    }

    private void Open(Channel channel)
    {
        var player = new Player { Volume = Model.Player.Volume, PictureOnly = open.Count > 0 };
        var host = new VideoHost { Visibility = Visibility.Hidden };
        var root = new Grid { Margin = new Thickness(0, 0, 12, 12) };
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var picture = new Grid { Background = (Brush)FindResource("TealDeep") };
        var message = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
        message.SetBinding(TextBlock.TextProperty, new Binding(nameof(Player.Message)) { Source = player });
        picture.Children.Add(message);
        picture.Children.Add(host);
        root.Children.Add(picture);

        Tile tile = null!;
        var sound = MakeButton("Sound", () => GiveSound(tile), "Sound for " + channel.Name);
        var remove = MakeButton("Remove", () => Close(tile), "Remove " + channel.Name);
        remove.Margin = new Thickness(8, 0, 0, 0);
        var bar = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(remove, Dock.Right);
        DockPanel.SetDock(sound, Dock.Right);
        bar.Children.Add(remove);
        bar.Children.Add(sound);
        bar.Children.Add(new TextBlock { Text = channel.Name, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetRow(bar, 1);
        root.Children.Add(bar);

        tile = new Tile(channel, player, host, root, sound);
        player.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Player.ShowPicture)) host.Visibility = player.ShowPicture ? Visibility.Visible : Visibility.Hidden; };
        host.DoubleClicked += () => { Model.Live.Choose(channel); Model.Screen = Screen.Live; };
        open.Add(tile);
        Arrange();
        player.Play(channel, live: true, host);
    }

    private void Close(Tile tile)
    {
        open.Remove(tile);
        _ = tile.Player.CloseAsync();
        if (!tile.Player.PictureOnly && open.Count > 0) GiveSound(open[0]);
        Arrange();
    }

    private void GiveSound(Tile tile)
    {
        foreach (var other in open) other.Player.PictureOnly = other != tile;
        Arrange();
    }

    private void Arrange()
    {
        if (!running) return;
        var canAdd = open.Count < Allowed;
        var count = open.Count + (canAdd ? 1 : 0);
        var (columns, rows) = count switch { <= 1 => (1, 1), 2 => (2, 1), _ => (2, 2) };
        tiles.ColumnDefinitions.Clear();
        tiles.RowDefinitions.Clear();
        for (var i = 0; i < columns; i++) tiles.ColumnDefinitions.Add(new ColumnDefinition());
        for (var i = 0; i < rows; i++) tiles.RowDefinitions.Add(new RowDefinition());

        // Tiles stay where they are in the tree: moving a picture to another parent would stop it.
        foreach (var old in tiles.Children.OfType<UIElement>().Where(c => open.All(t => t.Root != c)).ToList()) tiles.Children.Remove(old);
        for (var i = 0; i < open.Count; i++)
        {
            if (!tiles.Children.Contains(open[i].Root)) tiles.Children.Add(open[i].Root);
            Place(open[i].Root, i);
            var hasSound = !open[i].Player.PictureOnly;
            open[i].Sound.Content = hasSound ? "Has the sound" : "Sound";
            open[i].Sound.IsEnabled = !hasSound;
        }
        if (canAdd)
        {
            var add = MakeButton("Add a channel", () =>
            {
                var dialog = new ChannelWindow(Model) { Owner = Window.GetWindow(this) };
                if (dialog.ShowDialog() == true && dialog.Chosen is { } channel) Open(channel);
            });
            add.HorizontalAlignment = HorizontalAlignment.Center;
            var empty = new Border { CornerRadius = new CornerRadius(12), Background = (Brush)FindResource("TealRaised"), Margin = new Thickness(0, 0, 12, 12), Child = add };
            tiles.Children.Add(empty);
            Place(empty, open.Count);
        }
        note.Text = Model.Library.MaxStreams switch
        {
            1 => "Your subscription allows one stream at a time, so only one channel can play here.",
            > 1 and < Most => $"Your subscription allows {Model.Library.MaxStreams} streams at a time. Double-click a picture to open it on its own.",
            _ => "Each channel counts as one stream in your subscription. Double-click a picture to open it on its own.",
        };

        void Place(UIElement element, int index)
        {
            Grid.SetColumn(element, index % columns);
            Grid.SetRow(element, index / columns);
        }
    }

    private Button MakeButton(string text, Action click, string? spoken = null)
    {
        var button = new Button { Content = text, Style = (Style)Application.Current.FindResource("Flat"), Background = (Brush)Application.Current.FindResource("TealButton") };
        System.Windows.Automation.AutomationProperties.SetName(button, spoken ?? text);
        button.Click += (_, _) => click();
        return button;
    }
}
