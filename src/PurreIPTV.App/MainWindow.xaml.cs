using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using PurreIPTV.App.Controls;
using PurreIPTV.App.Dialogs;
using PurreIPTV.App.ViewModels;

namespace PurreIPTV.App;

public partial class MainWindow : Window
{
    private readonly MainModel model;
    private bool closing, fullScreen, mini, previewMuted;
    private Core.Profile? switchTo;
    private Rect place;
    private WindowState before;

    public MainWindow(MainModel model)
    {
        this.model = model;
        InitializeComponent();
        DataContext = model;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainModel.Screen)) ShowScreen();
            if (e.PropertyName is nameof(MainModel.Screen) or nameof(MainModel.Notice) or nameof(MainModel.Update)) ShowNotice();
        };
        model.Player.Finished += () => model.Watch.Finished(Film.Host);
        SourceInitialized += (_, _) => PaintTitleBar();
        ShowScreen();
        ShowNotice();
        // Not at once, so looking for updates never slows down the start.
        Loaded += async (_, _) => { await Task.Delay(4000); await model.CheckForUpdateAsync(asked: false); };
    }

    public bool IsFullScreen
    {
        get => fullScreen;
        set
        {
            if (fullScreen == value) return;
            if (value) IsMini = false;
            fullScreen = value;
            if (model.IsLive)
            {
                // Full screen is for watching, so it has sound. Back beside the list it is as quiet as before.
                if (value) (previewMuted, model.Player.IsMuted) = (model.Player.IsMuted, false);
                else model.Player.IsMuted |= previewMuted;
            }
            if (value)
            {
                before = WindowState;
                // Windows only covers the taskbar when the window is maximised after its frame is gone.
                WindowState = WindowState.Normal;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Maximized;
            }
            else
            {
                WindowStyle = WindowStyle.SingleBorderWindow;
                ResizeMode = ResizeMode.CanResize;
                WindowState = before;
            }
            HideHeader(value);
            ShowNotice();
            Live.IsFullScreen = value;
            Film.IsFullScreen = value;
        }
    }

    /// <summary>A small window that stays on top of everything else and shows only the picture.</summary>
    public bool IsMini
    {
        get => mini;
        set
        {
            if (mini == value) return;
            if (value) IsFullScreen = false;
            mini = value;
            if (value)
            {
                before = WindowState;
                WindowState = WindowState.Normal;
                place = new Rect(Left, Top, Width, Height);
                (MinWidth, MinHeight) = (320, 228);
                WindowStyle = WindowStyle.None;
                Topmost = true;
                (Width, Height) = (480, 318);
                var area = SystemParameters.WorkArea;
                (Left, Top) = (area.Right - Width - 20, area.Bottom - Height - 20);
                if (model.IsLive) model.Player.IsMuted = false;
            }
            else
            {
                Topmost = false;
                WindowStyle = WindowStyle.SingleBorderWindow;
                (Left, Top, Width, Height) = (place.X, place.Y, place.Width, place.Height);
                (MinWidth, MinHeight) = (1000, 640);
                WindowState = before;
            }
            HideHeader(value);
            MiniBar.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            ShowNotice();
            Live.IsMini = value;
            Film.IsMini = value;
        }
    }

    private void HideHeader(bool hide)
    {
        Header.Margin = hide ? new Thickness(0) : new Thickness(40, 14, 40, 14);
        Header.MaxHeight = hide ? 0 : double.PositiveInfinity;
    }

    private void ShowScreen()
    {
        var live = model.IsLive || model.IsSeveral;
        Background = (Brush)FindResource(model.IsPlayer ? "Plum" : live ? "Teal" : "Plum");
        Switch.Background = (Brush)FindResource(live ? "TealButton" : "PlumRaised");
        WatchSide.IsChecked = model.IsWatch;
        LiveSide.IsChecked = live;
        if (!model.IsLive && !model.IsPlayer) IsFullScreen = IsMini = false;
        if (model.IsLive) Live.Start();
        if (model.IsSeveral) Several.Start(); else Several.Stop();
        PaintTitleBar();
    }

    private void ShowNotice() =>
        NoticeBar.Visibility = (model.Notice.Length > 0 || model.Update is not null) && model.ShowHeader && !fullScreen && !mini ? Visibility.Visible : Visibility.Collapsed;

    private void OnWatchSide(object sender, RoutedEventArgs e)
    {
        model.Player.Stop();
        model.Screen = Screen.Watch;
    }

    private void OnLiveSide(object sender, RoutedEventArgs e) => model.Screen = Screen.Live;

    private void OnLiveTab(object sender, RoutedEventArgs e) => model.Live.IsGuide = GuideTab.IsChecked == true;

    private void OnMenu(object sender, RoutedEventArgs e)
    {
        var menu = Menus.At(MenuButton);
        menu.HorizontalOffset = -200;
        menu.Add("Update playlist now", async () => { if (!model.IsBusy) await model.RefreshAsync(); }, icon: "\uE72C");
        menu.Add("Change playlist", () => { model.Player.Stop(); model.Screen = Screen.Setup; }, icon: "\uE8AB");
        menu.Add("Edit groups", () => EditGroups(model.IsLive ? "live:" : model.Watch.IsSeries ? "series:" : "film:"), icon: "\uE8FD");
        menu.AddSeparator();
        menu.Add("Settings", () => new SettingsWindow(model) { Owner = this }.ShowDialog(), icon: "\uE713");
        menu.IsOpen = true;
    }

    public void EditGroups(string kind) => new GroupsWindow(model, kind) { Owner = this }.ShowDialog();

    private void OnMiniPause(object sender, RoutedEventArgs e) => model.Player.TogglePause();
    private void OnMiniMute(object sender, RoutedEventArgs e) => model.Player.IsMuted = !model.Player.IsMuted;
    private void OnMiniBack(object sender, RoutedEventArgs e) => IsMini = false;

    private void OnUpdateLater(object sender, RoutedEventArgs e) => model.DismissUpdate();

    private async void OnUpdate(object sender, RoutedEventArgs e)
    {
        if (model.Update is not { } update) return;
        UpdateNow.IsEnabled = UpdateLater.IsEnabled = false;
        try
        {
            var program = await model.Updater.PrepareAsync(update, new Progress<int>(p => UpdateText.Text = $"Downloading the update, {p}%"));
            Services.Updater.Start(program);
            Close();
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException or Win32Exception or TaskCanceledException)
        {
            UpdateText.Text = "The update couldn't be installed. Check your internet connection and try again.";
            UpdateNow.IsEnabled = UpdateLater.IsEnabled = true;
        }
    }

    private void OnLanguages(object sender, RoutedEventArgs e)
    {
        var menu = Menus.At(LanguageButton);
        Add("All languages", null, "");
        menu.AddSeparator();
        foreach (var (language, count) in model.LanguageCounts()) Add(language.Length > 0 ? language : "Not marked", language, $"{count:N0}");
        Tick();
        menu.IsOpen = true;

        void Add(string text, string? language, string count)
        {
            // The menu stays open, so you can pick several.
            var item = menu.Add(text, () => { model.ToggleLanguage(language); Tick(); }, detail: count);
            item.Tag = language;
            item.StaysOpenOnClick = true;
        }
        void Tick()
        {
            foreach (var item in menu.Items.OfType<MenuItem>())
                item.IsChecked = item.Tag is string language ? model.State.Languages.Contains(language) : model.State.Languages.Count == 0;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        HandleKey(e);
    }

    /// <summary>Also called by the controls that float over a film, which are a window of their own.</summary>
    public void HandleKey(KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox || Keyboard.Modifiers != ModifierKeys.None) return;
        var player = model.Player;
        var watching = model.IsPlayer || model.IsLive;
        // Space and the arrows keep their normal meaning on buttons and in lists until you are in the player.
        // The same goes for the row of episodes.
        var film = model.IsPlayer && !model.Watch.IsTrayOpen;
        var free = film || fullScreen && !model.IsPlayer;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Escape or Key.E when model.Watch.IsTrayOpen: model.Watch.CloseTray(); break;
            case Key.E when film: model.Watch.OpenTray(); break;
            case Key.Tab when film && IsActive: Film.FocusControls(); break;
            case Key.Escape when fullScreen: IsFullScreen = false; break;
            case Key.Escape when mini: IsMini = false; break;
            case Key.Escape when model.IsSeveral: model.Screen = Screen.Live; break;
            case Key.Escape when model.IsPlayer: model.Watch.Leave(); break;
            case Key.Escape when model.Watch.Detail is not null: model.Watch.CloseDetail(); break;
            case Key.F or Key.F11 when watching: IsFullScreen = !IsFullScreen; break;
            case Key.M when watching: player.IsMuted = !player.IsMuted; break;
            case Key.Space when film: player.TogglePause(); break;
            case Key.Home when film: player.Seek(0); break;
            case Key.OemComma when film: player.Speed -= 0.25; break;
            case Key.OemPeriod when film: player.Speed += 0.25; break;
            case Key.I when film: Film.ToggleInfo(); break;
            case Key.Left when film: player.Seek(player.Position - 10); break;
            case Key.Right when film: player.Seek(player.Position + 10); break;
            case Key.Up when free: player.Volume += 5; break;
            case Key.Down when free: player.Volume -= 5; break;
            case Key.PageUp when model.IsLive: Live.Step(-1); break;
            case Key.PageDown when model.IsLive: Live.Step(1); break;
            default: e.Handled = false; break;
        }
        if (e.Handled) { Film.Wake(); Live.Wake(); }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (closing) return;
        // VLC has to stop before its window disappears.
        e.Cancel = true;
        closing = true;
        Hide();
        Several.Stop();
        await model.CloseAsync();
        if (switchTo is { } profile) StartAgain(profile);
        Close();
    }

    // ---- profiles

    private void OnProfile(object sender, RoutedEventArgs e)
    {
        var menu = Menus.At(ProfileButton);
        menu.HorizontalOffset = -170;
        menu.AddHeading("Profiles");
        foreach (var profile in model.Profiles.All)
        {
            var item = menu.Add(profile.Name, () => SwitchTo(profile), profile.Id == model.Profile.Id);
            item.Icon = new CatFace { Colour = profile.Colour, Width = 24, Height = 24 };
        }
        menu.AddSeparator();
        menu.Add("Add profile", AddProfile, icon: "\uE710");
        menu.Add("Manage profiles", ManageProfiles, icon: "\uE70F");
        menu.IsOpen = true;
    }

    private void AddProfile()
    {
        var dialog = new ProfileDialog(model.Profiles, null, false) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        model.Save();
        var made = model.Profiles.Add(dialog.ProfileName, model.State);
        SwitchTo(model.Profiles.Change(made.Id, made.Name, dialog.Colour));
    }

    public void ManageProfiles()
    {
        var picker = new ProfilesWindow(model.Profiles, model.Profile) { Owner = this };
        picker.ShowDialog();
        model.ProfilesChanged();
        if (picker.Chosen is { } chosen) SwitchTo(chosen);
    }

    /// <summary>Each profile is opened by a fresh start of the app, so nothing of the one before is left behind.</summary>
    private void SwitchTo(Core.Profile profile)
    {
        if (profile.Id == model.Profile.Id) return;
        model.Profiles.Remember(profile);
        switchTo = profile;
        Close();
    }

    private void StartAgain(Core.Profile profile)
    {
        var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { ArgumentList = { "--profile", profile.Id } };
        if (WindowState == WindowState.Maximized && !fullScreen) start.ArgumentList.Add("--maximized");
        try { System.Diagnostics.Process.Start(start); }
        catch (Win32Exception) { /* It opens in that profile next time anyway. */ }
    }

    /// <summary>Colours the Windows title bar to match. Windows 10 ignores this and keeps its own colour.</summary>
    private void PaintTitleBar()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        var dark = 1;
        _ = DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
        var colour = model.IsLive || model.IsSeveral ? 0x27230A : 0x190E1F; // Windows wants blue, green, red.
        _ = DwmSetWindowAttribute(handle, 35, ref colour, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
