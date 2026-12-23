using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PurreIPTV.App.Controls;
using PurreIPTV.App.Services;
using PurreIPTV.App.ViewModels;
using PurreIPTV.Core;

namespace PurreIPTV.App.Views;

public partial class LiveView : UserControl
{
    private readonly DispatcherTimer idle = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer minute = new() { Interval = TimeSpan.FromSeconds(30) };
    private bool fullScreen, mini, syncing;

    public LiveView()
    {
        InitializeComponent();
        idle.Tick += (_, _) => Rest();
        minute.Tick += (_, _) => Model.Live.Refresh();
        IsVisibleChanged += (_, _) => { minute.IsEnabled = IsVisible; if (IsVisible) Model.Live.Refresh(); };
        Host.PointerMoved += Wake;
        Host.DoubleClicked += ToggleFullScreen;
        Host.Wheel += step => Model.Player.Volume += step * 5;
        MouseMove += (_, _) => Wake();
        DataContextChanged += (_, _) =>
        {
            Model.Live.PropertyChanged += OnLiveChanged;
            Model.Player.PropertyChanged += OnPlayerChanged;
            ShowPicture();
        };
    }

    private MainModel Model => (MainModel)DataContext;
    private MainWindow Window => (MainWindow)System.Windows.Window.GetWindow(this);

    public bool IsFullScreen { get => fullScreen; set { fullScreen = value; Arrange(); Wake(); } }
    /// <summary>In the small window only the picture is left.</summary>
    public bool IsMini { get => mini; set { mini = value; Host.DragsWindow = value; Arrange(); Wake(); } }

    /// <summary>Puts the parts in place for the list, the guide, full screen or the small window.</summary>
    private void Arrange()
    {
        var alone = fullScreen || mini;
        var guide = Model.Live.IsGuide && !alone;
        GroupColumn.Width = new GridLength(alone ? 0 : 210);
        ChannelColumn.Width = new GridLength(alone || guide ? 0 : 370);
        ChannelPanel.Visibility = guide ? Visibility.Collapsed : Visibility.Visible;
        Root.Margin = alone ? new Thickness(0) : new Thickness(40, 4, 40, 28);

        TopRow.Height = guide ? new GridLength(230) : new GridLength(1, GridUnitType.Star);
        GuideRow.Height = guide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        GuidePanel.Visibility = guide ? Visibility.Visible : Visibility.Collapsed;

        PictureColumn.Width = guide ? new GridLength(408) : new GridLength(1, GridUnitType.Star);
        FactsColumn.Width = guide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetRowSpan(Picture, guide ? 2 : 1);
        Grid.SetRow(Facts, guide ? 0 : 1);
        Grid.SetRowSpan(Facts, guide ? 2 : 1);
        Grid.SetColumn(Facts, guide ? 1 : 0);
        Facts.Margin = mini ? new Thickness(0) : guide ? new Thickness(24, 0, 0, 0) : alone ? new Thickness(30, 14, 30, 14) : new Thickness(0, 14, 0, 0);
        About.MaxHeight = guide ? 88 : 44;
        LaterPanel.Opacity = guide ? 0 : 1;
        LaterPanel.MaxHeight = guide ? 0 : double.PositiveInfinity;
        Extra.Visibility = alone ? Visibility.Collapsed : Visibility.Visible;
        Facts.MaxHeight = mini ? 0 : double.PositiveInfinity;
    }

    /// <summary>Starts the last channel when the live side opens.</summary>
    public void Start()
    {
        if (Model.Live.Current is not { } channel) return;
        Select(channel);
        Model.Live.Play(channel, Host);
    }

    public void Step(int step)
    {
        if (Model.Live.Neighbour(step) is not { } channel) return;
        Model.Live.Play(channel, Host);
        Select(channel);
    }

    /// <summary>Shows the controls again, and lets them hide after a moment in full screen.</summary>
    public void Wake()
    {
        idle.Stop();
        Host.HidePointer = false;
        if (mini) return;
        Facts.MaxHeight = double.PositiveInfinity;
        Facts.Margin = fullScreen ? new Thickness(30, 14, 30, 14) : Facts.Margin;
        if (fullScreen) idle.Start();
    }

    private void Rest()
    {
        idle.Stop();
        if (!fullScreen || Facts.IsMouseOver) return;
        Facts.MaxHeight = 0;
        Facts.Margin = new Thickness(0);
        Host.HidePointer = true;
    }

    private void OnLiveChanged(object? sender, PropertyChangedEventArgs e)
    {
        // A filtered list is a new list, so the channel that is playing has to be marked again.
        if (e.PropertyName is nameof(LiveModel.Channels) && Model.Live.Current is { } channel)
            Dispatcher.BeginInvoke(() => Select(channel));
        if (e.PropertyName is nameof(LiveModel.IsGuide)) Arrange();
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Player.ShowPicture)) ShowPicture();
    }

    private void ShowPicture() => Host.Visibility = Model.Player.ShowPicture && Model.Player.IsLive ? Visibility.Visible : Visibility.Hidden;

    private void Select(Channel channel)
    {
        syncing = true;
        Channels.SelectedItem = Model.Live.Channels.FirstOrDefault(c => c.Channel.Id == channel.Id);
        if (Channels.SelectedItem is { } item) Channels.ScrollIntoView(item);
        syncing = false;
    }

    private void OnChannel(object sender, SelectionChangedEventArgs e)
    {
        if (!syncing && Channels.SelectedItem is ChannelRow row) Model.Live.Play(row.Channel, Host);
    }

    private void ToggleFullScreen()
    {
        if (mini) Window.IsMini = false;
        else Window.IsFullScreen = !Window.IsFullScreen;
    }

    private static T Item<T>(object sender) => (T)((FrameworkElement)sender).DataContext;

    private void OnBlock(object sender, RoutedEventArgs e) => Model.Live.Picked = Item<GuideBlock>(sender);

    private void OnBlockTwice(object sender, MouseButtonEventArgs e)
    {
        var block = Item<GuideBlock>(sender);
        if (block.IsOn) Watch(block.Row.Channel);
    }

    private void OnGuideChannel(object sender, RoutedEventArgs e) => Watch(Item<ChannelRow>(sender).Channel);
    private void OnSwitch(object sender, RoutedEventArgs e) { if (Model.Live.Picked is { } block) Watch(block.Row.Channel); }

    private void Watch(Channel channel)
    {
        Model.Live.Play(channel, Host);
        Select(channel);
    }

    private void OnStartOver(object sender, RoutedEventArgs e) { if (Model.Live.StartOver() is { } recording) Model.Watch.Play(recording, Window.Film.Host); }

    private void OnEarlier(object sender, RoutedEventArgs e)
    {
        var menu = Menus.At(EarlierButton, System.Windows.Controls.Primitives.PlacementMode.Top);
        foreach (var programme in Model.Live.Earlier())
            menu.Add($"{programme.Start.LocalDateTime:ddd HH:mm}  {programme.Title}", () => { if (Model.Live.Find(programme) is { } recording) Model.Watch.Play(recording, Window.Film.Host); });
        menu.IsOpen = true;
    }

    private void OnQuality(object sender, RoutedEventArgs e)
    {
        if (Model.Live.Current is not { } channel) return;
        var menu = Menus.At(QualityButton, System.Windows.Controls.Primitives.PlacementMode.Top);
        foreach (var variant in channel.Variants)
            menu.Add(LiveModel.Label(variant), () => Model.Live.PickQuality(variant, Host), variant.Id == Model.Player.Current?.Id);
        menu.IsOpen = true;
    }

    private void OnMore(object sender, RoutedEventArgs e)
    {
        var menu = Menus.At(MoreButton, System.Windows.Controls.Primitives.PlacementMode.Top);
        menu.Add("Small window on top", () => Window.IsMini = true, icon: "\uE8A7");
        menu.Add("Several channels at once", () => Model.Screen = Screen.Several, icon: "\uE80A");
        menu.Add("Edit groups", () => Window.EditGroups("live:"), icon: "\uE8FD");
        menu.IsOpen = true;
    }

    private void OnGroupMenu(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not ChannelGroup { IsAll: false, IsFavourites: false } group) return;
        var menu = Menus.At(Groups, System.Windows.Controls.Primitives.PlacementMode.MousePoint);
        menu.Add("Move to the top", () => Model.MoveGroupFirst("live:" + group.Name), icon: "\uE74A");
        menu.Add("Hide this group", () => Model.HideGroup("live:" + group.Name), icon: "\uED1A");
        menu.Add("Edit groups", () => Window.EditGroups("live:"), icon: "\uE8FD");
        menu.IsOpen = true;
    }

    private void OnEarlierHours(object sender, RoutedEventArgs e) => Model.Live.MoveGuide(-2);
    private void OnLaterHours(object sender, RoutedEventArgs e) => Model.Live.MoveGuide(2);
    private void OnNowHours(object sender, RoutedEventArgs e) => Model.Live.GoToNow();
    private void OnFullScreen(object sender, RoutedEventArgs e) => ToggleFullScreen();
    private void OnMute(object sender, RoutedEventArgs e) => Model.Player.IsMuted = !Model.Player.IsMuted;
    private void OnRetry(object sender, RoutedEventArgs e) => Model.Player.Retry();
    private void OnFavourite(object sender, RoutedEventArgs e) => Model.Live.ToggleFavourite();
}
