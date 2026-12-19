using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using PurreIPTV.App.Services;
using PurreIPTV.App.ViewModels;

namespace PurreIPTV.App.Views;

public partial class PlayerView : UserControl
{
    private readonly DispatcherTimer idle = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer keep = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer click = new();
    private readonly DispatcherTimer facts = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool fullScreen, dragging, following;

    public PlayerView()
    {
        InitializeComponent();
        idle.Tick += (_, _) => Rest();
        // Remember the position now and then, in case the computer is switched off.
        keep.Tick += (_, _) => { Model.Watch.KeepPosition(); Model.Save(); };
        IsVisibleChanged += (_, _) => { keep.IsEnabled = IsVisible; if (!IsVisible) HideInfo(); };
        Host.PointerMoved += Wake;
        // One click pauses, two clicks change to full screen, so a click waits to see if another follows.
        click.Interval = TimeSpan.FromMilliseconds(GetDoubleClickTime());
        click.Tick += (_, _) => { click.Stop(); Model.Player.TogglePause(); };
        Host.Clicked += () => { if (!mini) click.Start(); };
        Host.DoubleClicked += () => { click.Stop(); ToggleFullScreen(); };
        Host.Wheel += step => { Model.Player.Volume += step * 5; Wake(); };
        facts.Tick += (_, _) => InfoText.Text = Model.Player.Describe();
        MouseMove += (_, _) => Wake();
        DataContextChanged += (_, _) => { Model.Player.PropertyChanged += OnPlayerChanged; ShowPicture(); };
    }

    private MainModel Model => (MainModel)DataContext;

    public bool IsFullScreen
    {
        get => fullScreen;
        set { fullScreen = value; Wake(); }
    }

    /// <summary>In the small window only the picture is left.</summary>
    public bool IsMini { get => mini; set { mini = value; Host.DragsWindow = value; Wake(); } }
    private bool mini;

    public void Wake()
    {
        idle.Stop();
        Host.HidePointer = false;
        Bar.Visibility = mini ? Visibility.Collapsed : Visibility.Visible;
        if (fullScreen) idle.Start();
    }

    private void Rest()
    {
        idle.Stop();
        if (!fullScreen || Bar.IsMouseOver || dragging || facts.IsEnabled || menuOpen || UpNext.IsVisible || !Model.Player.IsPlaying) return;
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
            ShowUpNext();
        }
    }

    private void ShowUpNext()
    {
        var left = Model.Watch.Countdown;
        if (left is { } seconds) UpNextText.Text = seconds > 0 ? $"Next episode in {seconds} s" : "Next episode";
        var show = left is not null ? Visibility.Visible : Visibility.Collapsed;
        if (UpNext.Visibility == show) return;
        UpNext.Visibility = show;
        Wake();
    }

    private void OnCredits(object sender, RoutedEventArgs e)
    {
        Model.Watch.CancelNext();
        ShowUpNext();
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

    private void OnSeekHover(object sender, MouseEventArgs e)
    {
        var width = Seek.ActualWidth - 16;
        if (Model.Player.Duration <= 0 || width <= 0) return;
        var x = e.GetPosition(Seek).X;
        TimeTipText.Text = Player.Clock(Math.Clamp((x - 8) / width, 0, 1) * Model.Player.Duration);
        TimeTip.HorizontalOffset = x - 24;
        TimeTip.IsOpen = true;
    }

    private void OnSeekLeave(object sender, MouseEventArgs e) => TimeTip.IsOpen = false;

    public void ToggleInfo()
    {
        if (facts.IsEnabled) { HideInfo(); return; }
        InfoText.Text = Model.Player.Describe();
        Info.Visibility = Visibility.Visible;
        facts.Start();
        Wake();
    }

    private void HideInfo()
    {
        facts.Stop();
        Info.Visibility = Visibility.Collapsed;
    }

    private void OnInfoClose(object sender, RoutedEventArgs e) => HideInfo();

    private bool menuOpen;

    private ContextMenu Menu(UIElement button)
    {
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Top };
        menu.Opened += (_, _) => menuOpen = true;
        menu.Closed += (_, _) => { menuOpen = false; Wake(); };
        return menu;
    }

    private static MenuItem Choice(string text, bool on, Action choose)
    {
        var item = new MenuItem { Header = text, IsChecked = on };
        item.Click += (_, _) => choose();
        return item;
    }

    private static MenuItem Heading(string text) => new() { Header = text, IsEnabled = false };

    private void OnSpeed(object sender, RoutedEventArgs e)
    {
        var menu = Menu(Speed);
        foreach (var speed in new[] { 2, 1.75, 1.5, 1.25, 1, 0.75, 0.5 })
            menu.Items.Add(Choice(speed == 1 ? "Normal" : FormattableString.Invariant($"{speed:0.##}x"), Model.Player.Speed == speed, () => Model.Player.Speed = speed));
        menu.IsOpen = true;
    }

    private void OnEpisodes(object sender, RoutedEventArgs e)
    {
        var menu = Menu(Episodes);
        foreach (var episode in Model.Watch.Season)
            menu.Items.Add(Choice(new EpisodeRow(episode, 0).Label, episode.Id == Model.Player.Current?.Id, () => Model.Watch.PlayEpisode(episode, Host)));
        menu.IsOpen = true;
    }

    private void OnMore(object sender, RoutedEventArgs e)
    {
        var player = Model.Player;
        var menu = Menu(More);
        menu.Items.Add(Heading("Picture"));
        foreach (var (text, size) in new[] { ("Whole picture", PictureSize.Fit), ("Fill the window", PictureSize.Fill), ("16:9", PictureSize.Wide), ("4:3", PictureSize.Classic) })
            menu.Items.Add(Choice(text, player.Picture == size, () => player.Picture = size));
        AddTiming("Subtitles", () => player.SubtitleDelay, v => player.SubtitleDelay = v, 0.5);
        AddTiming("Sound", () => player.AudioDelay, v => player.AudioDelay = v, 0.1);
        menu.Items.Add(Heading("Window"));
        menu.Items.Add(Choice("Small window on top", false, () => ((MainWindow)Window.GetWindow(this)).IsMini = true));
        menu.Items.Add(Heading("Help"));
        menu.Items.Add(Choice("Stream info", facts.IsEnabled, ToggleInfo));
        menu.IsOpen = true;

        void AddTiming(string name, Func<double> get, Action<double> set, double step)
        {
            var heading = Heading("");
            void Show() => heading.Header = get() == 0 ? $"{name}: in time" : $"{name}: {Math.Abs(get()):0.0} s {(get() > 0 ? "later" : "earlier")}";
            Show();
            menu.Items.Add(heading);
            foreach (var (text, change) in new[] { ("Earlier", -step), ("Later", step) })
            {
                // Stays open, because timing takes a few tries.
                var item = Choice($"{text} by {step:0.0} s", false, () => { set(get() + change); Show(); });
                item.StaysOpenOnClick = true;
                menu.Items.Add(item);
            }
        }
    }

    private void OnTracks(object sender, RoutedEventArgs e)
    {
        var menu = Menu(Tracks);
        Add("Audio", Model.Player.AudioTracks(), Model.Player.SetAudioTrack);
        Add("Subtitles", Model.Player.Subtitles(), Model.Player.SetSubtitle);
        menu.Items.Add(Choice("Open a subtitle file", false, () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Open subtitles", Filter = "Subtitles|*.srt;*.ass;*.ssa;*.sub;*.vtt|All files|*.*" };
            if (dialog.ShowDialog() == true) Model.Player.AddSubtitleFile(dialog.FileName);
        }));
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
        if (mini) window.IsMini = false;
        else window.IsFullScreen = !window.IsFullScreen;
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        ((MainWindow)Window.GetWindow(this)).IsFullScreen = false;
        ((MainWindow)Window.GetWindow(this)).IsMini = false;
        Model.Watch.Leave();
    }

    private void OnFullScreen(object sender, RoutedEventArgs e) => ToggleFullScreen();
    private void OnPause(object sender, RoutedEventArgs e) => Model.Player.TogglePause();
    private void OnRewind(object sender, RoutedEventArgs e) => Model.Player.Seek(Model.Player.Position - 10);
    private void OnForward(object sender, RoutedEventArgs e) => Model.Player.Seek(Model.Player.Position + 10);
    private void OnNext(object sender, RoutedEventArgs e) => Model.Watch.PlayNext(Host);
    private void OnMute(object sender, RoutedEventArgs e) => Model.Player.IsMuted = !Model.Player.IsMuted;
    private void OnRetry(object sender, RoutedEventArgs e) => Model.Player.Retry();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();
}
