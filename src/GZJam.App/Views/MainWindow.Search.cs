using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using GZJam.App.ViewModels;
using GZJam.Library;
using GZJam.UI.Controls;

namespace GZJam.App.Views;

/// <summary>
/// The buttons by the search box (BPM, Label, Filter) and its cheat sheet: tap-friendly ways to
/// write filters into the search text, which always shows the whole search.
/// </summary>
public partial class MainWindow
{
    private MenuFlyout BpmFilterMenu => (MenuFlyout)BpmFilterButton.Flyout!;

    private MenuFlyout LabelFilterMenu => (MenuFlyout)LabelFilterButton.Flyout!;

    private MenuFlyout FilterMenu => (MenuFlyout)FilterButton.Flyout!;

    /// <summary>The cheat sheet, under the search box (not the "?", at its right end, which would put it over the folders).</summary>
    internal Flyout SearchHelp { get; } = new() { Placement = PlacementMode.BottomEdgeAlignedLeft, FlyoutPresenterClasses = { "panel" } };

    private void OnSearchHelpClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => SearchHelp.ShowAt(SearchBox);

    /// <summary>The narrowest the search box gets before the result count gives it its room.</summary>
    private const double MinSearchBoxWidth = 200;

    private void InitializeSearch()
    {
        FlyoutMenus.FillBeforeOpening(BpmFilterButton, BpmFilterMenu, FillBpmFilterMenu);
        FlyoutMenus.FillBeforeOpening(LabelFilterButton, LabelFilterMenu, FillLabelFilterMenu);
        FlyoutMenus.FillBeforeOpening(FilterButton, FilterMenu, FillFilterMenu);
        SearchHelp.Content = CheatSheet();
        // Made again as it opens: its tag example is whichever tag the songs have most now (#119).
        SearchHelp.Opening += (_, _) => SearchHelp.Content = CheatSheet();
        SearchHeader.SizeChanged += (_, _) => FitSearchHeader();
        InitializeSuggestions();
    }

    /// <summary>
    /// A narrow song list: the result count goes first, so the search box keeps room to type in
    /// (and comes back once there's room for both again).
    /// </summary>
    private void FitSearchHeader()
    {
        double box = SearchBox.Bounds.Width;
        if (ResultSummaryText.IsVisible && box < MinSearchBoxWidth)
            ResultSummaryText.IsVisible = false;
        else if (!ResultSummaryText.IsVisible && box - ResultSummaryText.DesiredSize.Width - SearchHeader.ColumnSpacing >= MinSearchBoxWidth)
            ResultSummaryText.IsVisible = true;
    }

    /// <summary>
    /// The Filter button: energy, hearts, when played, the year, and which field the words are
    /// searched in. Each choice writes its filter into the search text, in place of one there.
    /// </summary>
    private void FillFilterMenu()
    {
        var library = Vm.Library;
        var items = FilterMenu.Items;
        items.Clear();
        void Set(string search) => library.SearchText = search;

        // At the DJ's venue alone too (#457). With none chosen there's no "here": the menu says where to choose it.
        FilterMenus.AddGroups(items, library.SearchText, Set, library.Venue, library.Decades(), "Played here: choose your venue in the room EQ");
        items.Add(new Separator());
        items.Add(FilterMenus.SearchOnlyIn(library.SearchText, Set));
        items.Add(new Separator());
        var save = new MenuItem { Header = "Save as smart playlist…", IsEnabled = library.SearchToSave is not null };
        ToolTip.SetTip(save, "Keep this search by name under Playlists: its songs are found again each time you open it");
        save.Click += (_, _) => _ = Vm.SaveSmartPlaylistAsync();
        items.Add(save);
        var help = new MenuItem { Header = "How to search…" };
        help.Click += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => SearchHelp.ShowAt(SearchBox));   // once the menu has closed
        items.Add(help);
    }

    /// <summary>
    /// The cheat sheet behind the "?" in the empty search box (and Filter › How to search): how to
    /// type words, and the filters. Tapping a filter puts that example in the search.
    /// </summary>
    private StackPanel CheatSheet()
    {
        var sheet = new StackPanel { Spacing = 2, Width = 410 };   // inside the flyout's widest, with its padding
        sheet.Children.Add(Heading("TYPE WORDS"));
        sheet.Children.Add(Line("basie jump", "both words, anywhere; best matches first", tap: false));
        sheet.Children.Add(Line("\"duke ellington\"", "the words together", tap: false));
        sheet.Children.Add(Line("-live", "leave out a word, or a filter", tap: false));
        sheet.Children.Add(Line("basie OR webb", "either one, words or filters (OR in capitals)", tap: false));
        sheet.Children.Add(Heading("OR FILTER"));
        sheet.Children.Add(Line("bpm:130-150", "a BPM range; ~bpm:140 near 140, bpm:>200"));
        sheet.Children.Add(Line("artist:basie", "one field: also title, album, genre, comment, grouping, folder, file"));
        sheet.Children.Add(Line("label:lindy", "a label; label:none for songs without one"));
        sheet.Children.Add(Line("energy:high", "energy: high, medium, low, none"));
        sheet.Children.Add(Line("rating:yes", "hearts: yes, no, none"));
        sheet.Children.Add(Line("played:7", "heard in the last 7 days; played:never"));
        sheet.Children.Add(Line("-played-here:30", "not at your venue in the last 30 days"));
        sheet.Children.Add(Line("year:1935-1940", "the year, or a range"));
        // The song files' other tags (#119), with the one most songs have as the example.
        if (DataContext is not null && Vm.Library.TagNames().FirstOrDefault() is { } tag)
        {
            string? value = Vm.Library.SuggestionValues(tag.Key).FirstOrDefault()?.Value?.Replace("\"", "").ToLowerInvariant();
            string example = value is null ? tag.Key + ":" : $"{tag.Key}:{(value.Any(char.IsWhiteSpace) ? $"\"{value}\"" : value)}";
            sheet.Children.Add(Line(example, $"any other tag in your songs, by its name ({tag.Name})"));
        }
        sheet.Children.Add(new TextBlock
        {
            Text = "Tap a filter to try it. Start typing one (ar…) and the box suggests the rest.",
            Classes = { "muted" },
            FontSize = 11.5,
            Margin = new Thickness(6, 8, 6, 0),
            TextWrapping = TextWrapping.Wrap,
        });
        return sheet;

        static TextBlock Heading(string text) => new()
        {
            Text = text,
            Classes = { "muted" },
            FontSize = 11,
            FontWeight = FontWeight.Bold,
            LetterSpacing = 1,
            Margin = new Thickness(6, 6, 6, 2),
        };

        Control Line(string example, string description, bool tap = true)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("128,*"), ColumnSpacing = 8 };
            var words = new TextBlock
            {
                Text = example,
                FontFamily = (FontFamily)Application.Current!.FindResource("MonoFont")!,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
            };
            words.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("AccentBrush"));   // light or dark (#616)
            grid.Children.Add(words);
            var text = new TextBlock
            {
                Text = description,
                Classes = { "muted" },
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            if (!tap)
                return new Border { Padding = new Thickness(6, 4), Child = grid };
            var button = new Button { Classes = { "cheat" }, Content = grid };
            button.Click += (_, _) =>
            {
                SearchHelp.Hide();
                TryFilter(example);
            };
            return button;
        }
    }

    /// <summary>Puts an example filter from the cheat sheet in the search, in place of one on the same field.</summary>
    internal void TryFilter(string filter)
    {
        var library = Vm.Library;
        string field = filter[..filter.IndexOf(':')].TrimStart('-');
        if (field == "bpm")
            library.SetBpmFilter(filter);
        else if (field == "label")
            library.SetLabelFilter(filter[(field.Length + 1)..]);
        else
            library.SetFieldFilter(field, filter);
        SearchBox.Focus();
        SearchBox.CaretIndex = SearchBox.Text?.Length ?? 0;
    }

    /// <summary>The label button: each label (with how many songs), songs without one, or any.</summary>
    private void FillLabelFilterMenu()
    {
        var library = Vm.Library;
        var items = LabelFilterMenu.Items;
        items.Clear();
        FilterMenus.AddLabels(items, library.SearchText, search => library.SearchText = search, Vm.GetLabels().Select(l => (l.Name, l.Count)));
        if (LabelsMenu.Rename(Vm) is { } rename)
        {
            items.Add(new Separator());
            items.Add(rename);
        }
        items.Add(new MenuItem
        {
            Header = "Label songs: right-click them › Labels.\nOr type label:slow  -label:requests",
            IsEnabled = false,
            FontSize = 11,
        });
    }

    private void FillBpmFilterMenu()
    {
        var library = Vm.Library;
        var items = BpmFilterMenu.Items;
        items.Clear();

        // Near a deck's tempo as the room would hear it (with its tempo slider), as near as
        // Settings › Library says (the slider's reach to start with: anything listed could be
        // pitched to match).
        FilterMenus.AddBpm(items, library.SearchText, search => library.SearchText = search,
            Vm.ActiveDecks.Select(deck => ($"Near Deck {deck.Label}", deck.CurrentBpm)));
        items.Add(new MenuItem
        {
            Header = "Or type filters: bpm:130-150  ~bpm:140  artist:basie\nyear:1938  rating:yes  label:slow  -played:7  -word to leave out",
            IsEnabled = false,
            FontSize = 11,
        });
    }
}
