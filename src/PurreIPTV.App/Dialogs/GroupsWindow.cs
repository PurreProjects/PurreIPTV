using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PurreIPTV.App.ViewModels;

namespace PurreIPTV.App.Dialogs;

/// <summary>Choose which groups to show, and in which order.</summary>
public sealed class GroupsWindow : Dialog
{
    private sealed class Row(string name, bool isShown) : Observable
    {
        private bool isShown = isShown;
        public string Name { get; } = name;
        public bool IsShown { get => isShown; set => Set(ref isShown, value); }
    }

    private readonly ObservableCollection<Row> rows;
    private readonly ListBox box;

    public GroupsWindow(MainModel model, string kind) : base("Edit groups", 620)
    {
        rows = new(model.GroupsOf(kind).Select(g => new Row(g.Name, g.IsShown)));
        var check = new FrameworkElementFactory(typeof(CheckBox));
        check.SetBinding(ContentControl.ContentProperty, new Binding(nameof(Row.Name)));
        check.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(Row.IsShown)));
        check.SetValue(ForegroundProperty, System.Windows.Media.Brushes.White);
        check.SetValue(MarginProperty, new Thickness(6, 8, 6, 8));
        check.SetValue(VerticalContentAlignmentProperty, VerticalAlignment.Center);
        box = new ListBox
        {
            ItemsSource = rows, ItemTemplate = new DataTemplate { VisualTree = check }, Height = 430, Margin = new Thickness(0, 18, 14, 0),
            Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(box, ScrollBarVisibility.Disabled);
        System.Windows.Automation.AutomationProperties.SetName(box, "Groups");

        var tools = new StackPanel { Width = 170, Margin = new Thickness(0, 18, 0, 0) };
        foreach (var (text, act) in new (string, Action)[]
        {
            ("Move to the top", () => Move(_ => 0)), ("Move up", () => Move(i => i - 1)), ("Move down", () => Move(i => i + 1)),
            ("Show all", () => { foreach (var row in rows) row.IsShown = true; }), ("Hide all", () => { foreach (var row in rows) row.IsShown = false; }),
        })
        {
            var button = MakeButton(text, act);
            button.Margin = new Thickness(0, 0, 0, 8);
            tools.Children.Add(button);
        }

        var save = MakeButton("Save", () => { model.SetGroups(kind, rows.Select(r => (r.Name, r.IsShown)).ToList()); Close(); }, primary: true, spoken: "Save groups");
        var cancel = MakeButton("Cancel", Close);
        cancel.Margin = new Thickness(10, 0, 0, 0);
        var end = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
        end.Children.Add(save);
        end.Children.Add(cancel);

        var middle = new DockPanel();
        DockPanel.SetDock(tools, Dock.Right);
        middle.Children.Add(tools);
        middle.Children.Add(box);
        var page = new StackPanel { Margin = new Thickness(32, 24, 32, 28) };
        page.Children.Add(MakeText(kind switch { "live:" => "Channel groups", "film:" => "Film groups", _ => "Series groups" }, 34, bold: true));
        page.Children.Add(MakeText("Untick a group to hide it. Select one to move it.", soft: true));
        page.Children.Add(middle);
        page.Children.Add(end);
        Content = page;
    }

    private void Move(Func<int, int> to)
    {
        var from = box.SelectedIndex;
        if (from < 0) return;
        rows.Move(from, Math.Clamp(to(from), 0, rows.Count - 1));
        box.ScrollIntoView(box.SelectedItem);
    }
}
