using Avalonia.Controls;
using GZJam.App.ViewModels;
using GZJam.Library;

namespace GZJam.App.Views;

/// <summary>
/// A song's versions (#9), on a deck's or a queued song's versions chip, and in the deck's menu:
/// each with its album, year, length, BPM, plays and heart, the one there ticked. Picking another
/// swaps it in.
/// </summary>
internal static class VersionsMenu
{
    /// <summary>Opens the list under <paramref name="chip"/>.</summary>
    public static void Show(Control chip, MainWindowViewModel vm, Track current, Action<Track> pick)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        Fill(menu.Items, vm, current, pick, withTitle: true);
        menu.ShowAt(chip);
    }

    /// <summary>Replaces <paramref name="items"/> with <paramref name="current"/>'s versions.</summary>
    public static void Fill(ItemCollection items, MainWindowViewModel vm, Track current, Action<Track> pick, bool withTitle = false)
    {
        items.Clear();
        if (withTitle)
            items.Add(new MenuItem { Header = "Swap in another version", IsEnabled = false });
        foreach (Track version in vm.VersionsOf(current))
        {
            var item = new MenuItem
            {
                // A TextBlock, not a string: an underscore in an album name isn't an access key.
                Header = new TextBlock { Text = MainWindowViewModel.DescribeVersion(version, current) },
                ToggleType = MenuItemToggleType.Radio,
                GroupName = "versions",
                IsChecked = version.Path == current.Path,
            };
            item.Click += (_, _) =>
            {
                if (version.Path != current.Path)
                    pick(version);
            };
            items.Add(item);
        }
    }
}
