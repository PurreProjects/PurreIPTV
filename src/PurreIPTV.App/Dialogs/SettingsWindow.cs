using System.Windows;
using System.Windows.Controls;
using PurreIPTV.App.Controls;
using PurreIPTV.App.Services;
using PurreIPTV.App.ViewModels;
using PurreIPTV.Core;

namespace PurreIPTV.App.Dialogs;

public sealed class SettingsWindow : Dialog
{
    private readonly StackPanel list = new() { Margin = new Thickness(32, 24, 32, 32) };

    public SettingsWindow(MainModel model) : base("Settings", 640)
    {
        Content = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var state = model.State;

        list.Children.Add(MakeText("Settings", 34, bold: true));
        AddChoice("Subtitles", "Chosen by itself when the film has them.", () => Name(state.SubtitleLanguage),
            Options(v => state.SubtitleLanguage = v));
        AddChoice("Sound", "Chosen by itself when the film or channel has several.", () => Name(state.SoundLanguage),
            Options(v => state.SoundLanguage = v));
        AddChoice("Next episode", "", () => state.PlayNextEpisode ? "Starts by itself" : "Waits for you",
            [("Starts by itself", () => state.PlayNextEpisode = true), ("Waits for you", () => state.PlayNextEpisode = false)]);

        AddText("Film database key", "Finds missing posters, descriptions and trailers. Get a free key at themoviedb.org, under Settings and API.", model.FilmKey, v => model.FilmKey = v, secret: true);
        var credit = MakeText("This product uses the TMDB API but is not endorsed or certified by TMDB.", 13, soft: true);
        credit.Margin = new Thickness(0, 8, 0, 0);
        list.Children.Add(credit);
        AddText("TV guide link", "Only needed when your provider's own guide is missing or poor. Use an XMLTV link.", model.GuideLink, v => model.GuideLink = v, secret: false);

        var version = MakeText($"Version {Updater.Current}", soft: true);
        version.VerticalAlignment = VerticalAlignment.Center;
        version.Margin = new Thickness(16, 0, 0, 0);
        var check = MakeButton("Check for updates", async () =>
        {
            version.Text = "Looking for updates";
            version.Text = await model.CheckForUpdateAsync(asked: true) is { Length: > 0 } answer ? answer : $"{model.UpdateLabel}. Close this window to install it.";
        });
        var row = new DockPanel { Margin = new Thickness(0, 28, 0, 0) };
        DockPanel.SetDock(check, Dock.Left);
        row.Children.Add(check);
        row.Children.Add(version);
        list.Children.Add(row);

        Closed += (_, _) => { model.ApplySettings(); model.Save(); };

        static string Name(string language) => language.Length > 0 ? language : "As the film decides";
        static (string, Action)[] Options(Action<string> set) =>
            [("As the film decides", () => set("")), .. Languages.All.Select(l => (l, (Action)(() => set(l))))];
    }

    private void AddChoice(string name, string about, Func<string> current, (string Text, Action Choose)[] options)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(MakeText(name, 18, bold: true));
        if (about.Length > 0) words.Children.Add(MakeText(about, 14, soft: true));
        Button button = null!;
        var label = new TextBlock { Text = current() };
        button = MakeButton("", () =>
        {
            var menu = Menus.At(button);
            foreach (var (text, choose) in options) menu.Add(text, () => { choose(); label.Text = current(); }, text == current());
            menu.IsOpen = true;
        }, spoken: name);
        button.Content = label;
        var row = new DockPanel { Margin = new Thickness(0, 22, 0, 0) };
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        row.Children.Add(words);
        list.Children.Add(row);
    }

    private void AddText(string name, string about, string value, Action<string> save, bool secret)
    {
        var heading = MakeText(name, 18, bold: true);
        heading.Margin = new Thickness(0, 24, 0, 2);
        list.Children.Add(heading);
        list.Children.Add(MakeText(about, 14, soft: true));
        var box = new TextBox { Text = value, Margin = new Thickness(0, 10, 10, 0) };
        Ui.SetHint(box, secret ? "Paste your key" : "https://");
        System.Windows.Automation.AutomationProperties.SetName(box, name);
        Button button = null!;
        button = MakeButton("Save", () => { save(box.Text); button.Content = "Saved"; }, spoken: "Save " + name);
        box.TextChanged += (_, _) => button.Content = "Save";
        button.Margin = new Thickness(0, 10, 0, 0);
        var row = new DockPanel();
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        row.Children.Add(box);
        list.Children.Add(row);
    }
}
