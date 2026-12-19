using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using PurreIPTV.App.Services;
using PurreIPTV.App.ViewModels;

namespace PurreIPTV.App.Views;

public partial class PlayerView : UserControl
{
    private readonly DispatcherTimer idle = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer keep = new() { Interval = TimeSpan.FromSeconds(15) };
    private bool fullScreen, dragging, following;

    public PlayerView()
    {
        InitializeComponent();
        idle.Tick += (_, _) => Rest();
        // Remember the position now and then, in case the computer is switched off.
        keep.Tick += (_, _) => { Model.Watch.KeepPosition(); Model.Save(); };
        IsVisibleChanged += (_, _) => keep.IsEnabled = IsVisible;
        Host.PointerMoved += Wake;
        Host.DoubleClicked += ToggleFullScreen;
        MouseMove += (_, _) => Wake();
        DataContextChanged += (_, _) => { Model.Player.PropertyChanged += OnPlayerChanged; ShowPicture(); };
    }

    private MainModel Model => (MainModel)DataContext;

    public bool IsFullScreen
    {
        get => fullScreen;
        set { fullScreen = value; Wake(); }
    }

    public void Wake()
    {
        idle.Stop();
        Host.HidePointer = false;
        Bar.Visibility = Visibility.Visible;
        if (fullScreen) idle.Start();
    }

    private void Rest()
    {
        idle.Stop();
        if (!fullScreen || Bar.IsMouseOver || dragging || !Model.Player.IsPlaying) return;
        Bar.Visibility = Visibility.Collapsed;
        Host.HidePointer = true;
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Player.ShowPicture)) ShowPicture();
        if (e.PropertyName is nameof(Player.Position) or nameof(Player.Duration) && !dragging)
        {
            following = true;
            Seek.Value = Model.Player.Position;
            following = false;
        }
    }

    private void ShowPicture() => Host.Visibility = Model.Player.ShowPicture && !Model.Player.IsLive ? Visibility.Visible : Visibility.Hidden;

    private void OnDragStart(object sender, DragStartedEventArgs e) => dragging = true;

    private void OnDragEnd(object sender, DragCompletedEventArgs e)
    {
        dragging = false;
        Model.Player.Seek(Seek.Value);
    }

    private void OnSeek(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!following && !dragging) Model.Player.Seek(e.NewValue);
    }

    private void OnTracks(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = Tracks, Placement = PlacementMode.Top };
        Add("Audio", Model.Player.AudioTracks(), Model.Player.SetAudioTrack);
        Add("Subtitles", Model.Player.Subtitles(), Model.Player.SetSubtitle);
        menu.IsOpen = true;

        void Add(string heading, IReadOnlyList<MediaTrack> tracks, Action<int> choose)
        {
            menu.Items.Add(new MenuItem { Header = tracks.Count > 0 ? heading : $"{heading}: none", IsEnabled = false });
            foreach (var track in tracks)
            {
                var item = new MenuItem { Header = new TextBlock { Text = track.Name }, IsChecked = track.IsActive };
                item.Click += (_, _) => choose(track.Id);
                menu.Items.Add(item);
            }
        }
    }

    private void ToggleFullScreen()
    {
        var window = (MainWindow)Window.GetWindow(this);
        window.IsFullScreen = !window.IsFullScreen;
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        ((MainWindow)Window.GetWindow(this)).IsFullScreen = false;
        Model.Watch.Leave();
    }

    private void OnFullScreen(object sender, RoutedEventArgs e) => ToggleFullScreen();
    private void OnPause(object sender, RoutedEventArgs e) => Model.Player.TogglePause();
    private void OnRewind(object sender, RoutedEventArgs e) => Model.Player.Seek(Model.Player.Position - 10);
    private void OnForward(object sender, RoutedEventArgs e) => Model.Player.Seek(Model.Player.Position + 10);
    private void OnNext(object sender, RoutedEventArgs e) => Model.Watch.PlayNext(Host);
    private void OnMute(object sender, RoutedEventArgs e) => Model.Player.IsMuted = !Model.Player.IsMuted;
    private void OnRetry(object sender, RoutedEventArgs e) => Model.Player.Retry();
}
