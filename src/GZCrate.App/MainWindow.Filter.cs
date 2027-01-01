using Avalonia.Controls;
using GZJam.Library;
using GZJam.UI.Controls;

namespace GZCrate.App;

/// <summary>
/// The Filter key beside Library's search box (#597): GZJam's BPM, Label and Filter menus in one. Each
/// choice writes its filter into the box, where it can be seen, changed and taken out.
/// </summary>
public partial class MainWindow
{
    private void SetUpFilter()
    {
        FillAsWanted(FilterKey, FillFilter);
        FilterKey.Click += (_, _) => ShowFiltered();   // lit by what's in the box, not by the press
        SongSearchBox.TextChanged += ShowFiltered;
        SongSearchBox.SizeChanged += (_, _) => FitSearchRow();
    }

    /// <summary>The narrowest the search box gets before the count gives it its room.</summary>
    private const double MinSearchBox = 180;

    /// <summary>In a narrow list the count goes, so there's room to type: the status bar has it too.</summary>
    private void FitSearchRow()
    {
        double box = SongSearchBox.Bounds.Width;
        if (FoundText.IsVisible && box < MinSearchBox)
            (_foundWidth, FoundText.IsVisible) = (FoundText.Bounds.Width + FoundText.Margin.Left + FoundText.Margin.Right, false);
        else if (!FoundText.IsVisible && box - _foundWidth >= MinSearchBox)
            FoundText.IsVisible = true;
    }

    private double _foundWidth;

    private void ShowFiltered()
    {
        string search = SongSearchBox.Text;
        FilterKey.IsChecked = SearchFilters.HasGroupOrField(search) || SearchFilters.Bpm(search) is not null || SearchFilters.Label(search) is not null;
    }

    private void FillFilter(ItemCollection into)
    {
        into.Clear();
        string search = SongSearchBox.Text;
        void Set(string text) => SongSearchBox.Text = text;

        var bpm = new MenuItem { Header = "BPM" };
        FilterMenus.AddBpm(bpm.Items, search, Set, [("Near the song you hear", HeardRow?.Track.Bpm)]);
        into.Add(bpm);
        var label = new MenuItem { Header = "Label" };
        FilterMenus.AddLabels(label.Items, search, Set, Read(l => l.GetLabels(), []).Select(l => (l.Name, l.Count)));
        into.Add(label);
        FilterMenus.AddGroups(into, search, Set, SongSearch.From(SettingsFile).Venue, Read(l => l.GetDecades(), []));
        into.Add(new Separator());
        into.Add(FilterMenus.SearchOnlyIn(search, Set));
        into.Add(new Separator());
        var save = new MenuItem { Header = "Save as smart playlist…", IsEnabled = search.Trim().Length > 0 && _at.Playlist is null or { IsSmart: true } && !_isGZJamOpen() };
        ToolTip.SetTip(save, "Keep this search by name under Playlists: its songs are found again each time you open it");
        save.Click += async (_, _) => await NewSmartAsync(null);
        into.Add(save);
    }
}
