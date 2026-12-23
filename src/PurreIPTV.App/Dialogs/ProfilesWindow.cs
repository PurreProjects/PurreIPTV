using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using PurreIPTV.App.Controls;
using PurreIPTV.Core;

namespace PurreIPTV.App.Dialogs;

/// <summary>Who's watching? Picks, adds and edits profiles.</summary>
public sealed class ProfilesWindow : Dialog
{
    private readonly Profiles profiles;
    private readonly Profile? current;
    private readonly WrapPanel tiles = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 46, 0, 0) };
    private readonly TextBlock title = MakeText("Who's watching?", 54, bold: true);
    private readonly TextBlock about = MakeText("", 18, soft: true);
    private readonly Button manage;
    private bool editing;

    /// <summary>The profile to open. Null when the window was closed.</summary>
    public Profile? Chosen { get; private set; }

    /// <param name="current">The profile in use, or null when the app is starting.</param>
    public ProfilesWindow(Profiles profiles, Profile? current) : base("PurreIPTV", 1100)
    {
        this.profiles = profiles;
        this.current = current;
        SizeToContent = SizeToContent.Manual;
        Height = 720;
        MinWidth = 760;
        MinHeight = 560;
        ResizeMode = ResizeMode.CanResize;
        if (current is null)
        {
            // The first window of the app.
            Width = 1440;
            Height = 900;
            ShowInTaskbar = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/app.ico"));
        }
        Background = new RadialGradientBrush(Color.FromRgb(0x4A, 0x1D, 0x3E), Color.FromRgb(0x2A, 0x14, 0x22)) { Center = new Point(0.5, 0.42), GradientOrigin = new Point(0.5, 0.42), RadiusX = 0.7, RadiusY = 0.75 };

        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.FontWeight = FontWeights.ExtraBold;
        about.HorizontalAlignment = HorizontalAlignment.Center;
        about.Margin = new Thickness(0, 10, 0, 0);
        manage = MakeButton("Manage profiles", ToggleEditing);
        manage.HorizontalAlignment = HorizontalAlignment.Center;
        manage.Margin = new Thickness(0, 46, 0, 0);
        manage.Padding = new Thickness(26, 0, 26, 0);
        manage.Height = 48;
        manage.Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));

        var page = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(40) };
        page.Children.Add(title);
        page.Children.Add(about);
        page.Children.Add(tiles);
        page.Children.Add(manage);
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        Fill();
        Loaded += (_, _) => (tiles.Children.OfType<Button>().FirstOrDefault(b => (b.Tag as Profile)?.Id == (current ?? profiles.Last)?.Id) ?? tiles.Children.OfType<Button>().FirstOrDefault())?.Focus();
    }

    private void Fill()
    {
        title.Text = editing ? "Manage profiles" : "Who's watching?";
        about.Text = editing ? "Choose a profile to change its name or colour." : "Each profile has its own playlist, list and history.";
        ((TextBlock)manage.Content).Text = editing ? "Done" : "Manage profiles";
        System.Windows.Automation.AutomationProperties.SetName(manage, editing ? "Done" : "Manage profiles");
        tiles.Children.Clear();
        foreach (var profile in profiles.All) tiles.Children.Add(Tile(profile));
        tiles.Children.Add(AddTile());
    }

    private void ToggleEditing()
    {
        editing = !editing;
        Fill();
    }

    private Button Tile(Profile profile)
    {
        var face = new CatFace { Colour = profile.Colour, Width = 124, Height = 124 };
        var frame = new Border
        {
            Width = 176, Height = 176, CornerRadius = new CornerRadius(34), BorderThickness = new Thickness(3), BorderBrush = Brushes.Transparent,
            Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)), Child = face,
        };
        var picture = new Grid();
        picture.Children.Add(frame);
        if (editing)
            picture.Children.Add(new Border
            {
                Width = 50, Height = 50, CornerRadius = new CornerRadius(25), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -6, -6),
                Child = new TextBlock { Text = "\uE70F", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 20, Foreground = (Brush)FindResource("Plum"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });
        var words = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        var name = MakeText(profile.Name, 21, bold: true);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.TextWrapping = TextWrapping.NoWrap;
        words.Children.Add(name);
        if (profile.Id == current?.Id)
        {
            var now = MakeText("Watching now", 14, soft: true);
            now.HorizontalAlignment = HorizontalAlignment.Center;
            words.Children.Add(now);
        }
        var content = new StackPanel();
        content.Children.Add(picture);
        content.Children.Add(words);
        var button = Make(content, editing ? $"Edit {profile.Name}" : profile.Name, frame);
        button.Tag = profile;
        button.Click += (_, _) =>
        {
            if (editing) Edit(profile);
            else Choose(profile);
        };
        return button;
    }

    private Button AddTile()
    {
        var dashes = new Rectangle { RadiusX = 34, RadiusY = 34, StrokeThickness = 3, StrokeDashArray = [3, 2.5], Stroke = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)) };
        var plus = new TextBlock { Text = "\uE710", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 44, Foreground = (Brush)FindResource("PeachText"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var frame = new Border { Width = 176, Height = 176, CornerRadius = new CornerRadius(34), BorderThickness = new Thickness(3), BorderBrush = Brushes.Transparent };
        var inside = new Grid();
        inside.Children.Add(dashes);
        inside.Children.Add(plus);
        frame.Child = inside;
        var label = MakeText("Add profile", 21, bold: true);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.Margin = new Thickness(0, 16, 0, 0);
        label.Foreground = (Brush)FindResource("PeachText");
        var content = new StackPanel();
        content.Children.Add(frame);
        content.Children.Add(label);
        var button = Make(content, "Add profile", frame);
        button.Click += (_, _) => Add();
        return button;
    }

    /// <summary>A tile grows a little and gets a white edge under the pointer or the keyboard.</summary>
    private Button Make(UIElement content, string name, Border frame)
    {
        var scale = new ScaleTransform(1, 1);
        var button = new Button
        {
            Style = (Style)FindResource("Bare"), Content = content, Width = 196, Margin = new Thickness(16, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top,
            RenderTransformOrigin = new Point(0.5, 0.4), RenderTransform = scale, Cursor = Cursors.Hand,
        };
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        void Lift(bool up)
        {
            var to = up ? 1.05 : 1;
            var grow = new DoubleAnimation(to, TimeSpan.FromMilliseconds(140)) { EasingFunction = new QuadraticEase() };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            frame.BorderBrush = up ? Brushes.White : Brushes.Transparent;
        }
        button.MouseEnter += (_, _) => Lift(true);
        button.MouseLeave += (_, _) => Lift(button.IsKeyboardFocused);
        button.GotKeyboardFocus += (_, _) => Lift(true);
        button.LostKeyboardFocus += (_, _) => Lift(button.IsMouseOver);
        return button;
    }

    private void Choose(Profile profile)
    {
        Chosen = profile;
        Close();
    }

    private void Edit(Profile profile)
    {
        var dialog = new ProfileDialog(profiles, profile, profile.Id == current?.Id) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if (!dialog.Deleted) profiles.Change(profile.Id, dialog.ProfileName, dialog.Colour);
        Fill();
    }

    private void Add()
    {
        var dialog = new ProfileDialog(profiles, null, false) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var from = current ?? profiles.Last;
        var settings = from is null ? null : new UserStateStore(System.IO.Path.Combine(profiles.FolderOf(from), "state.json")).Load();
        var made = profiles.Add(dialog.ProfileName, settings);
        made = profiles.Change(made.Id, made.Name, dialog.Colour);
        // A new profile is for using straight away.
        Choose(made);
    }
}
