using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PurreIPTV.App.Controls;
using PurreIPTV.Core;

namespace PurreIPTV.App.Dialogs;

/// <summary>Makes a new profile, or changes the name and colour of one.</summary>
public sealed class ProfileDialog : Dialog
{
    private readonly TextBox name = new() { MaxLength = Profiles.LongestName, Height = 52 };
    private readonly CatFace preview = new() { Width = 120, Height = 120, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly WrapPanel colours = new() { Margin = new Thickness(0, 10, 0, 0) };

    public string ProfileName => name.Text;
    public int Colour => preview.Colour;
    /// <summary>The profile was deleted, and has to be gone from the screen.</summary>
    public bool Deleted { get; private set; }

    /// <param name="editing">Null for a new profile.</param>
    /// <param name="isCurrent">The profile in use, which can't be deleted from inside itself.</param>
    public ProfileDialog(Profiles profiles, Profile? editing, bool isCurrent) : base(editing is null ? "New profile" : "Edit profile", 520)
    {
        var used = profiles.All.Where(p => p.Id != editing?.Id).Select(p => p.Colour).ToHashSet();
        preview.Colour = editing?.Colour ?? Enumerable.Range(0, Profiles.ColourCount).FirstOrDefault(c => !used.Contains(c), 0);
        name.Text = editing?.Name ?? "";
        System.Windows.Automation.AutomationProperties.SetName(name, "Profile name");
        Ui.SetHint(name, "Name");

        var list = new StackPanel { Margin = new Thickness(36, 30, 36, 32) };
        list.Children.Add(preview);
        var title = MakeText(editing is null ? "New profile" : "Edit profile", 30, bold: true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Margin = new Thickness(0, 16, 0, 4);
        list.Children.Add(title);
        var about = MakeText(editing is null ? "With its own playlist, list and history. It starts with your settings." : "Each profile keeps its own playlist, list and history.", 15, soft: true);
        about.TextAlignment = TextAlignment.Center;
        about.Margin = new Thickness(0, 0, 0, 24);
        list.Children.Add(about);
        list.Children.Add(Label("Name"));
        list.Children.Add(name);
        list.Children.Add(Label("Colour"));
        for (var i = 0; i < CatFace.Palette.Length; i++) colours.Children.Add(Swatch(i));
        list.Children.Add(colours);
        Mark();

        var buttons = new DockPanel { Margin = new Thickness(0, 30, 0, 0), LastChildFill = false };
        var save = MakeButton(editing is null ? "Create profile" : "Save", () => { DialogResult = true; }, primary: true);
        save.IsDefault = true;
        buttons.Children.Add(save);
        var cancel = MakeButton("Cancel", Close);
        cancel.Margin = new Thickness(10, 0, 0, 0);
        buttons.Children.Add(cancel);
        if (editing is not null && profiles.All.Count > 1)
        {
            Button delete = null!;
            var asked = false;
            delete = MakeButton("Delete profile", () =>
            {
                // Asked on the button itself, because everything in the profile goes with it.
                if (!asked) { asked = true; ((TextBlock)delete.Content).Text = $"Delete {editing.Name} and all of it?"; return; }
                Deleted = profiles.Remove(editing.Id);
                DialogResult = true;
            });
            delete.Background = Brushes.Transparent;
            delete.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB9, 0xA8));
            delete.IsEnabled = !isCurrent;
            if (isCurrent) delete.ToolTip = "Switch to another profile to delete this one.";
            DockPanel.SetDock(delete, Dock.Right);
            buttons.Children.Add(delete);
        }
        list.Children.Add(buttons);
        Content = list;
        Loaded += (_, _) => { name.Focus(); name.SelectAll(); };
    }

    private static TextBlock Label(string text)
    {
        var label = MakeText(text, 15, bold: true);
        label.Margin = new Thickness(2, 18, 0, 8);
        return label;
    }

    private Button Swatch(int colour)
    {
        var button = new Button
        {
            Style = (Style)Application.Current.FindResource("Bare"), Width = 48, Height = 48, Margin = new Thickness(0, 0, 12, 0), Tag = colour,
            Content = new Border { CornerRadius = new CornerRadius(24), BorderThickness = new Thickness(3), Padding = new Thickness(4), Child = new Border { CornerRadius = new CornerRadius(17), Background = CatFace.ColourOf(colour) } },
        };
        System.Windows.Automation.AutomationProperties.SetName(button, CatFace.Palette[colour].Name);
        button.Click += (_, _) => { preview.Colour = colour; Mark(); };
        return button;
    }

    private void Mark()
    {
        foreach (Button swatch in colours.Children)
            ((Border)swatch.Content).BorderBrush = (int)swatch.Tag == preview.Colour ? Brushes.White : Brushes.Transparent;
    }
}
