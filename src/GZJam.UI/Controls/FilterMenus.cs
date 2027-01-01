using Avalonia.Controls;
using GZJam.Library;

namespace GZJam.UI.Controls;

/// <summary>
/// The filter menus beside a search box (#241), the same in GZJam and GZCrate (#597): each choice
/// writes its filter into the search's text, in place of one on the same thing, and is ticked while
/// it's there. <c>search</c> is the text now, and <c>set</c> puts the text with the choice in it in the box.
/// </summary>
public static class FilterMenus
{
    /// <summary>Energy, hearts, when a song was played, and the year, a submenu each.</summary>
    /// <param name="noVenue">In place of "Played at", while the DJ has chosen no venue; null: nothing.</param>
    public static void AddGroups(ItemCollection into, string search, Action<string> set, string? venue, IEnumerable<ValueCount> decades, string? noVenue = null)
    {
        foreach (var group in SearchFilters.Groups(venue, decades))
        {
            if (group.Field == "year" && venue is null && noVenue is not null)
                into.Add(new MenuItem { Header = noVenue, IsEnabled = false });
            var menu = new MenuItem { Header = group.Name };
            string? current = SearchFilters.OnField(search, group.Field);
            foreach (var (name, filter) in group.Choices)
                menu.Items.Add(Choice(name, $"filter-{group.Field}", filter == current, () => set(SearchFilters.SetField(search, group.Field, filter))));
            if (group.Choices.Count == 0)
                menu.Items.Add(new MenuItem { Header = "No years in the songs' tags", IsEnabled = false });
            menu.Items.Add(new Separator());
            menu.Items.Add(Any(group.Any, current is not null, () => set(SearchFilters.SetField(search, group.Field, null))));
            into.Add(menu);
        }
    }

    /// <summary>"Search only in": which field the typed words are searched in.</summary>
    public static MenuItem SearchOnlyIn(string search, Action<string> set)
    {
        var menu = new MenuItem { Header = "Search only in" };
        string? current = SearchFilters.SearchedIn(search);
        bool hasWords = SearchFilters.HasWords(search);
        menu.Items.Add(Place("Everywhere", null, current == ""));
        menu.Items.Add(new Separator());
        foreach (var (field, name) in SearchFilters.TextFields)
            menu.Items.Add(Place(name, field, current == field));
        if (!hasWords)
            menu.Items.Add(new MenuItem { Header = "Type some words first", IsEnabled = false });
        return menu;

        MenuItem Place(string name, string? field, bool isChecked) =>
            Choice(name, "filter-search-in", isChecked, () => set(SearchFilters.MoveWordsInto(search, field)), hasWords);
    }

    /// <summary>Each label, with how many songs have it, and songs without one.</summary>
    public static void AddLabels(ItemCollection into, string search, Action<string> set, IEnumerable<(string Name, int Count)> labels)
    {
        string? current = SearchFilters.Label(search);
        bool any = false;
        foreach (var (name, count) in labels)
        {
            into.Add(Choice(new TextBlock { Text = $"{name}  ({count})" }, name));   // as it's written, a _ in it too
            any = true;
        }
        if (any)
            into.Add(new Separator());
        into.Add(Choice("Songs without a label", "none"));
        into.Add(Any("Any label", current is not null, () => set(SearchFilters.SetLabel(search, null))));

        MenuItem Choice(object header, string label) =>
            FilterMenus.Choice(header, "label-filter", label.Equals(current, StringComparison.OrdinalIgnoreCase), () => set(SearchFilters.SetLabel(search, label)));
    }

    /// <summary>The BPM ranges, and any.</summary>
    /// <param name="near">Tempos to be near, by name; a null BPM can't be chosen now.</param>
    public static void AddBpm(ItemCollection into, string search, Action<string> set, IEnumerable<(string Name, double? Bpm)> near)
    {
        string? current = SearchFilters.Bpm(search);
        int before = into.Count;
        foreach (var (name, bpm) in near)
        {
            string? filter = bpm is { } at ? $"~bpm:{(int)Math.Round(at)}" : null;
            into.Add(Choice(bpm is null ? name : $"{name} ({(int)Math.Round(bpm.Value)} BPM)", "bpm-filter", filter is not null && filter == current,
                () => set(SearchFilters.SetBpm(search, filter)), filter is not null));
        }
        if (into.Count > before)
            into.Add(new Separator());
        foreach (var (range, name) in BpmRange.Named)
        {
            string filter = $"bpm:{range.Min}-{range.Max}";
            into.Add(Choice(name, "bpm-filter", filter == current, () => set(SearchFilters.SetBpm(search, filter))));
        }
        into.Add(new Separator());
        into.Add(Any("Any BPM", current is not null, () => set(SearchFilters.SetBpm(search, null))));
    }

    private static MenuItem Choice(object header, string group, bool isChecked, Action choose, bool enabled = true)
    {
        var item = new MenuItem { Header = header, ToggleType = MenuItemToggleType.Radio, GroupName = group, IsChecked = isChecked, IsEnabled = enabled };
        item.Click += (_, _) => choose();
        return item;
    }

    private static MenuItem Any(string header, bool enabled, Action choose)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        item.Click += (_, _) => choose();
        return item;
    }
}
