using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace GZCrate.App;

/// <summary>
/// The values the selected songs have, listed under a tag they don't share (#606): one of them
/// chosen, every selected song gets it. Waits for Save, as typing does.
/// </summary>
public partial class MainWindow
{
    /// <summary>More than these say nothing at a glance: the titles of a whole collection, say.</summary>
    private const int MostValues = 40;

    private void SetUpValues()
    {
        TagFields.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Button { DataContext: TagField field } key && key.Classes.Contains("values") && key.FindAncestorOfType<TextBox>() is { } box)
            {
                e.Handled = true;
                ListValues(field, box);
            }
        });
        // As in any drop-down list.
        TagFields.AddHandler(KeyDownEvent, (_, e) =>
        {
            if ((e.Key == Key.Down && e.KeyModifiers == KeyModifiers.Alt || e.Key == Key.F4 && e.KeyModifiers == KeyModifiers.None)
                && e.Source is Visual at && (at as TextBox ?? at.FindAncestorOfType<TextBox>()) is { DataContext: TagField { HasValues: true } field } box)
            {
                e.Handled = true;
                ListValues(field, box);
            }
        }, RoutingStrategies.Tunnel);
    }

    /// <summary>A new menu each time, whole before it opens: its window keeps the size it opens with.</summary>
    private static void ListValues(TagField field, TextBox box)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        bool typing = box.IsKeyboardFocusWithin;
        Add(SongTools.Keep, "each song's own", !field.IsChanged, field.KeepEach);
        menu.Items.Add(new Separator());
        var values = field.Values();
        foreach (var (value, songs) in values.Take(MostValues))
            Add(value ?? "(empty)", songs == 1 ? "1 song" : $"{songs:N0} songs", field.IsChanged && field.Is(value), () => field.Text = value ?? "", value is null);
        if (values.Count > MostValues)
            menu.Items.Add(new MenuItem { Header = $"and {values.Count - MostValues:N0} more", IsEnabled = false });
        if (typing)
            menu.Closed += (_, _) => box.Focus();
        menu.ShowAt(box);

        void Add(string name, string about, bool chosen, Action choose, bool isNote = false)
        {
            var count = new TextBlock { Text = about, Classes = { "muted" }, Margin = new Thickness(24, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(count, Dock.Right);
            var text = new TextBlock
            {
                // A comment can have many lines.
                Text = name.ReplaceLineEndings(" "), MaxWidth = 340, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
                FontStyle = isNote || name == SongTools.Keep ? FontStyle.Italic : FontStyle.Normal,
            };
            var item = new MenuItem { Header = new DockPanel { Children = { count, text } }, ToggleType = MenuItemToggleType.Radio, IsChecked = chosen };
            AutomationProperties.SetName(item, $"{name}, {about}");
            item.Click += (_, _) => choose();
            menu.Items.Add(item);
        }
    }
}
