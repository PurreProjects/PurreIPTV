using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PurreIPTV.App.Services;
using PurreIPTV.App.ViewModels;
using PurreIPTV.Core;

namespace PurreIPTV.App.Views;

public partial class LiveView : UserControl
{
    private readonly DispatcherTimer idle = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool fullScreen, syncing;

    public LiveView()
    {
        InitializeComponent();
        idle.Tick += (_, _) => Rest();
        Host.PointerMoved += Wake;
        Host.DoubleClicked += ToggleFullScreen;
        MouseMove += (_, _) => Wake();
        DataContextChanged += (_, _) =>
        {
            Model.Live.PropertyChanged += OnLiveChanged;
            Model.Player.PropertyChanged += OnPlayerChanged;
            ShowPicture();
        };
    }

    private MainModel Model => (MainModel)DataContext;

    public bool IsFullScreen
    {
        get => fullScreen;
        set
        {
            fullScreen = value;
            GroupColumn.Width = new GridLength(value ? 0 : 210);
            ChannelColumn.Width = new GridLength(value ? 0 : 350);
            Root.Margin = value ? new Thickness(0) : new Thickness(40, 4, 40, 28);
            Bar.Margin = value ? new Thickness(30, 14, 30, 14) : new Thickness(0, 16, 0, 0);
            Wake();
        }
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
        Bar.ClearValue(MaxHeightProperty);
        if (fullScreen) idle.Start();
    }

    private void Rest()
    {
        idle.Stop();
        if (!fullScreen || Bar.IsMouseOver) return;
        Bar.MaxHeight = 0;
        Host.HidePointer = true;
    }

    private void OnLiveChanged(object? sender, PropertyChangedEventArgs e)
    {
        // A filtered list is a new list, so the channel that is playing has to be marked again.
        if (e.PropertyName is nameof(LiveModel.Channels) && Model.Live.Current is { } channel)
            Dispatcher.BeginInvoke(() => Select(channel));
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Player.ShowPicture)) ShowPicture();
    }

    private void ShowPicture() => Host.Visibility = Model.Player.ShowPicture && Model.Player.IsLive ? Visibility.Visible : Visibility.Hidden;

    private void Select(Channel channel)
    {
        syncing = true;
        Channels.SelectedItem = Model.Live.Channels.FirstOrDefault(c => c.Id == channel.Id);
        if (Channels.SelectedItem is { } item) Channels.ScrollIntoView(item);
        syncing = false;
    }

    private void OnChannel(object sender, SelectionChangedEventArgs e)
    {
        if (!syncing && Channels.SelectedItem is Channel channel) Model.Live.Play(channel, Host);
    }

    private void ToggleFullScreen()
    {
        var window = (MainWindow)Window.GetWindow(this);
        window.IsFullScreen = !window.IsFullScreen;
    }

    private void OnFullScreen(object sender, RoutedEventArgs e) => ToggleFullScreen();
    private void OnMute(object sender, RoutedEventArgs e) => Model.Player.IsMuted = !Model.Player.IsMuted;
    private void OnRetry(object sender, RoutedEventArgs e) => Model.Player.Retry();
    private void OnFavourite(object sender, RoutedEventArgs e) => Model.Live.ToggleFavourite();
}
