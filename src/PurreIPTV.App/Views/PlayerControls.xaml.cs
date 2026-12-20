using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using PurreIPTV.App.Services;
using PurreIPTV.App.ViewModels;

namespace PurreIPTV.App.Views;

/// <summary>
/// The controls that float over a film. VLC draws in a window of its own that WPF cannot paint on,
/// so these live in a see-through window that follows the picture. Clicks go straight through its
/// empty parts to the picture.
/// </summary>
public partial class PlayerControls : Window
{
    private readonly PlayerView view;
    private readonly DispatcherTimer idle = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer facts = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer correcting = new() { Interval = TimeSpan.FromSeconds(20) };
    private bool dragging, following, menuOpen, isUp, wasClicked, wasDouble;
    private Place pointer, place;

    public PlayerControls(PlayerView view)
    {
        this.view = view;
        DataContext = view.DataContext;
        InitializeComponent();
        idle.Tick += (_, _) => Rest();
        facts.Tick += (_, _) => InfoText.Text = Model.Player.Describe();
        correcting.Tick += (_, _) => FinishSkip(remember: false);
        Model.Player.PropertyChanged += OnPlayerChanged;
        Model.Watch.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(WatchModel.SkippedText) or nameof(WatchModel.HasNext)) ShowOffers(); };
        MouseMove += (_, _) => PointerMoved();
        MouseWheel += (_, e) => Wheel(Math.Sign(e.Delta));
        // The shaded parts count as the picture.
        MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { wasDouble = true; view.ToggleFullScreen(); } };
        MouseLeftButtonUp += (_, _) => { if (!wasDouble) Clicked(); wasDouble = false; };
        // Moving through the buttons with Tab brings them up.
        GotKeyboardFocus += (_, _) => Wake();
        DpiChanged += (_, _) => { place = default; Dispatcher.BeginInvoke(view.PlaceControls); };
        IsVisibleChanged += (_, _) => { if (IsVisible) { ShowCentre(); Wake(); ShowOffers(); } else { idle.Stop(); HideInfo(); } };
        SourceInitialized += (_, _) =>
        {
            // Keeps it out of the Alt+Tab list.
            var handle = new WindowInteropHelper(this).Handle;
            SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x80);
        };
    }

    private MainModel Model => (MainModel)DataContext;

    /// <summary>Puts the controls exactly over the picture. In pixels of the screen.</summary>
    public void MoveTo(Point corner, Size size)
    {
        var next = new Place((int)corner.X, (int)corner.Y, (int)size.Width, (int)size.Height);
        if (next == place) return;
        place = next;
        const int keepOrderAndFocus = 0x0004 | 0x0010 | 0x0200;
        SetWindowPos(new WindowInteropHelper(this).EnsureHandle(), 0, next.X, next.Y, next.Width, next.Height, keepOrderAndFocus);
    }

    // ---- coming and going

    /// <summary>Windows also reports a move when only the window under the pointer changed, so the place decides.</summary>
    public void PointerMoved()
    {
        GetCursorPos(out var now);
        if (now.X == pointer.X && now.Y == pointer.Y) return;
        pointer = now with { Width = 0, Height = 0 };
        Wake();
    }

    /// <summary>A click on the picture brings up the controls, and another one hides them. It never pauses.</summary>
    public void Clicked()
    {
        if (isUp && wasClicked) { Hide(true); return; }
        Wake();
        wasClicked = true;
    }

    public void Wheel(int step)
    {
        Model.Player.Volume += step * 5;
        Wake();
    }

    public void Wake()
    {
        idle.Stop();
        idle.Start();
        Hide(false);
    }

    private void Rest()
    {
        if (dragging || menuOpen || facts.IsEnabled || !Model.Player.IsPlaying || IsOverButton()) return;
        Hide(true);
    }

    /// <summary>The play button in the middle doesn't count, because the pointer often stays there after a click.</summary>
    private bool IsOverButton() => Buttons.IsMouseOver || Seek.IsMouseOver || BackButton.IsMouseOver;

    private void Hide(bool hide)
    {
        if (hide)
        {
            idle.Stop();
            wasClicked = false;
            // Otherwise the outline of the chosen button stays on the picture.
            if (IsActive) { Keyboard.ClearFocus(); Owner.Activate(); }
        }
        isUp = !hide;
        Controls.Opacity = hide ? 0 : 1;
        Controls.IsHitTestVisible = !hide;
        view.Host.HidePointer = hide;
        ShowOffers();
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Player.ShowPicture)) ShowCentre();
        if (e.PropertyName == nameof(Player.IsPlaying) && IsVisible) Wake();
        if (e.PropertyName is nameof(Player.Position) or nameof(Player.Duration) && !dragging)
        {
            following = true;
            Seek.Value = Model.Player.Position;
            following = false;
            if (IsVisible) ShowOffers();
        }
    }

    /// <summary>Without a picture there is a message in the middle instead.</summary>
    private void ShowCentre() => Centre.Visibility = Model.Player.ShowPicture ? Visibility.Visible : Visibility.Collapsed;

    // ---- skip intro and next episode

    private void ShowOffers()
    {
        var watch = Model.Watch;
        var correct = watch.SkippedText.Length > 0;
        var next = Model.Player.ShowPicture && watch.OffersNext;
        Show(Skipped, correct);
        Show(UpNext, next && !correct);
        // A guess is only offered together with the controls. A known intro brings the button up by itself.
        Show(SkipIntro, !correct && !next && Model.Player.ShowPicture && watch.Intro is { } intro && (intro.IsSure || isUp));
        UpNextText.Text = watch.Countdown is { } seconds ? $"Next episode in {seconds} s" : "Next episode";
        Offers.Margin = new Thickness(0, 0, 38, isUp ? 150 : 44);

        static void Show(UIElement element, bool on) => element.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SkipTheIntro()
    {
        Model.Watch.SkipIntro();
        correcting.Stop();
        if (Model.Watch.SkippedText.Length > 0) correcting.Start();
        ShowOffers();
    }

    private void AdjustSkip(double seconds)
    {
        correcting.Stop();
        correcting.Start();
        Model.Watch.AdjustSkip(seconds);
    }

    private void FinishSkip(bool remember)
    {
        correcting.Stop();
        Model.Watch.FinishSkip(remember);
    }

    private void OnSkipIntro(object sender, RoutedEventArgs e) => SkipTheIntro();
    private void OnSkipLess(object sender, RoutedEventArgs e) => AdjustSkip(-10);
    private void OnSkipMore(object sender, RoutedEventArgs e) => AdjustSkip(10);
    private void OnSkipRemember(object sender, RoutedEventArgs e) => FinishSkip(remember: true);
    private void OnSkipDone(object sender, RoutedEventArgs e) => FinishSkip(remember: false);
    private void OnNext(object sender, RoutedEventArgs e) => Model.Watch.PlayNext(view.Host);

    private void OnCredits(object sender, RoutedEventArgs e)
    {
        Model.Watch.CancelNext();
        ShowOffers();
    }

    // ---- the line with the position

    private void OnDragStart(object sender, DragStartedEventArgs e) => dragging = true;

    private void OnDragEnd(object sender, DragCompletedEventArgs e)
    {
        dragging = false;
        Model.Player.Seek(Seek.Value);
        Wake();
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

    // ---- stream info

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
        if (IsVisible) Wake();
    }

    private void OnInfoClose(object sender, RoutedEventArgs e) => HideInfo();

    // ---- menus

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

    private void OnMore(object sender, RoutedEventArgs e)
    {
        var player = Model.Player;
        var menu = Menu(More);
        menu.Items.Add(Heading("Picture"));
        foreach (var (text, size) in new[] { ("Whole picture", PictureSize.Fit), ("Fill the window", PictureSize.Fill), ("16:9", PictureSize.Wide), ("4:3", PictureSize.Classic) })
            menu.Items.Add(Choice(text, player.Picture == size, () => player.Picture = size));
        AddTiming("Subtitles", () => player.SubtitleDelay, v => player.SubtitleDelay = v, 0.5);
        AddTiming("Sound", () => player.AudioDelay, v => player.AudioDelay = v, 0.1);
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

    // ---- the rest of the buttons

    private void OnBack(object sender, RoutedEventArgs e) => view.GoBack();
    private void OnEpisodes(object sender, RoutedEventArgs e) => Model.Watch.OpenTray();
    private void OnFullScreen(object sender, RoutedEventArgs e) => view.ToggleFullScreen();
    private void OnMini(object sender, RoutedEventArgs e) => ((MainWindow)Owner).IsMini = true;
    private void OnPause(object sender, RoutedEventArgs e) => Model.Player.TogglePause();
    private void OnRewind(object sender, RoutedEventArgs e) => Model.Player.Seek(Model.Player.Position - 10);
    private void OnForward(object sender, RoutedEventArgs e) => Model.Player.Seek(Model.Player.Position + 10);
    private void OnMute(object sender, RoutedEventArgs e) => Model.Player.IsMuted = !Model.Player.IsMuted;

    /// <summary>A click here takes the keyboard away from the app's main window, so its keys are handed back.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        ((MainWindow)Owner).HandleKey(e);
    }

    /// <summary>Alt+F4 here means the whole app.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        e.Cancel = true;
        Dispatcher.BeginInvoke(() => Owner?.Close());
    }

    [StructLayout(LayoutKind.Sequential)]
    private record struct Place(int X, int Y, int Width, int Height);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Place point);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, int flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr window, int index, int value);
}
