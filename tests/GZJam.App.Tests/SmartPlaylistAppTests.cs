using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using GZJam.App.Controls;
using GZJam.App.ViewModels;
using GZJam.App.Views;
using GZJam.Library;

namespace GZJam.App.Tests;

/// <summary>Smart playlists in the app (#455): a search saved by name, opened, queued and changed like a playlist.</summary>
public sealed class SmartPlaylistAppTests
{
    private static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    private static T Find<T>(AppHarness app, string name) where T : Control => app.Window.FindControl<T>(name)!;

    private static MenuItem SaveItem(AppHarness app)
    {
        var button = Find<Button>(app, "FilterButton");
        // Pressed, not shown from code: the menu is filled as its button is pressed.
        Point at = button.TranslatePoint(new Point(10, button.Bounds.Height / 2), app.Window)!.Value;
        app.Window.MouseDown(at, MouseButton.Left);
        app.Window.MouseUp(at, MouseButton.Left);
        AppHarness.Settle(200);
        return ((MenuFlyout)button.Flyout!).Items.OfType<MenuItem>().Single(i => (string?)i.Header == "Save as smart playlist…");
    }

    /// <summary>Types a search and saves it, as the DJ would.</summary>
    private static PlaylistInfo Save(AppHarness app, string search, string name)
    {
        app.Library.SearchText = search;
        AppHarness.Settle();
        app.ViewModel.PromptAsync = (_, _, _, _) => Task.FromResult<string?>(name);
        PlaylistInfo made = AppHarness.Await(app.ViewModel.SaveSmartPlaylistAsync())!;
        AppHarness.Settle();
        return made;
    }

    private static List<string> Shown(AppHarness app) => app.Library.Results.Select(t => t.DisplayTitle).ToList();

    [AvaloniaFact]
    public void A_search_is_saved_from_the_Filter_menu_and_opens_like_a_playlist()
    {
        using var app = new AppHarness();
        AppHarness.Settle(200);
        Assert.False(SaveItem(app).IsEnabled);   // nothing searched for yet
        Find<Button>(app, "FilterButton").Flyout!.Hide();

        app.Library.SearchText = "basie bpm:120-200";
        AppHarness.Settle();
        var found = Shown(app);
        Assert.NotEmpty(found);
        string? asked = null, suggested = null;
        app.ViewModel.PromptAsync = (_, message, _, suggestion) =>
        {
            (asked, suggested) = (message, suggestion);
            return Task.FromResult<string?>("Basie, medium");
        };
        MenuItem save = SaveItem(app);
        Assert.True(save.IsEnabled);
        app.Screenshot("smart-playlist-save");
        Click(save);
        Find<Button>(app, "FilterButton").Flyout!.Hide();
        AppHarness.Settle();

        Assert.Contains("basie bpm:120-200", asked);
        Assert.Equal("basie bpm:120-200", suggested);
        Assert.Equal("Basie, medium", app.Library.SelectedPlaylist?.Name);
        Assert.Equal("", app.Library.SearchText);
        Assert.Equal(found, Shown(app));
        Assert.True(Find<Border>(app, "PlaylistBar").IsVisible);
        Assert.StartsWith($"{found.Count} songs · ", app.Library.PlaylistSummary);
        Assert.EndsWith("basie bpm:120-200", app.Library.PlaylistSummary);
        Assert.False(app.Library.CanReorderPlaylist);

        // In the panel: a magnifier, and no count, which would only be a guess.
        var row = Find<ListBox>(app, "PlaylistList").GetVisualDescendants().OfType<ListBoxItem>().Single(i => i.DataContext is PlaylistInfo);
        Assert.True(row.GetVisualDescendants().OfType<ShapeIcon>().Single(i => i.Classes.Contains("smart-playlist-mark")).IsEffectivelyVisible);
        Assert.DoesNotContain(row.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "0");
        app.Screenshot("smart-playlist-open");
        var more = Find<Button>(app, "PlaylistMoreButton");
        more.Flyout!.ShowAt(more);
        AppHarness.Settle(200);
        app.Screenshot("smart-playlist-more");
    }

    [AvaloniaFact]
    public void Searching_in_it_narrows_it_and_saves_as_both_searches()
    {
        using var app = new AppHarness();
        Save(app, "basie", "Basie");
        app.Library.SearchText = "april";
        AppHarness.Settle();
        Assert.Contains("April in Paris", Shown(app));
        Assert.All(app.Library.Results, t => Assert.Contains("Basie", t.DisplayArtist));
        Assert.Contains("match", app.Library.PlaylistSummary);

        Assert.Equal("basie april", app.Library.SearchToSave?.Search);
        PlaylistInfo narrower = AppHarness.Await(app.ViewModel.SaveSmartPlaylistAsync())!;
        Assert.Equal(("Basie 2", "basie april"), (narrower.Name, narrower.Search));
    }

    [AvaloniaFact]
    public void A_folders_search_stays_in_the_folder()
    {
        using var app = new AppHarness();
        app.Library.SelectedFolder = app.Library.Roots.Single(r => r.IsMyMusicFolder).Children.Single(c => c.Name == "Blues");
        PlaylistInfo made = Save(app, "bpm:60-300", "Any blues");
        Assert.Equal(Path.Combine(app.MusicPath, "Blues"), made.SearchIn);
        Assert.Equal(["Confessin' the Blues", "Hootie Blues"], Shown(app).Order());
        Assert.EndsWith("bpm:60-300 in Blues", app.Library.PlaylistSummary);
    }

    [AvaloniaFact]
    public void With_nothing_to_save_it_says_how()
    {
        using var app = new AppHarness();
        app.ViewModel.PromptAsync = (_, _, _, _) => throw new InvalidOperationException("Nothing to name");
        Click(Find<MenuItem>(app, "NewSmartPlaylistItem"));
        AppHarness.Settle(200);
        Assert.Contains("Save as smart playlist", app.ViewModel.Notice);
        Assert.True(Find<TextBox>(app, "SearchBox").IsFocused);

        // A search in a playlist of songs isn't one: it holds those songs, whatever they are.
        var songs = app.ViewModel.CreatePlaylist("Songs", app.Library.Results.Take(3).ToList())!;
        app.Library.OpenPlaylist(songs.Id);
        app.Library.SearchText = "basie";
        AppHarness.Settle();
        Assert.Null(app.Library.SearchToSave);
    }

    [AvaloniaFact]
    public void It_keeps_the_lists_sort_and_is_queued_and_played_in_it()
    {
        using var app = new AppHarness();
        var sort = new AppSettings.ListSort(nameof(Track.Bpm), true);
        app.ViewModel.RememberSort(app.Library.SortKey, sort);
        PlaylistInfo made = Save(app, "basie", "Basie");
        Assert.Equal(sort, app.ViewModel.SortFor(app.Library.SortKey));
        var fastestFirst = app.Library.Results.OrderByDescending(t => t.Bpm).Select(t => t.DisplayTitle).ToList();
        Assert.Equal(fastestFirst, app.Library.ResultRows.Select(t => t.DisplayTitle));

        app.ViewModel.AddPlaylistToQueue(made);
        AppHarness.WaitFor(() => app.ViewModel.Queue.Items.Count > 0);
        Assert.Equal(fastestFirst, app.ViewModel.Queue.Items.Select(i => i.Track.DisplayTitle));
        // The list's own rows, so their marks stay in step.
        Assert.All(app.ViewModel.Queue.Items, i => Assert.Contains(app.Library.Results, r => ReferenceEquals(r, i.Track)));

        app.ViewModel.Queue.Clear();
        app.ViewModel.AddPlaylistToQueue(made, shuffled: true);
        AppHarness.WaitFor(() => app.ViewModel.Queue.Items.Count > 0);
        Assert.Equal(fastestFirst.Order(), app.ViewModel.Queue.Items.Select(i => i.Track.DisplayTitle).Order());

        // Export and Send read it the same way.
        Assert.Equal(fastestFirst, AppHarness.Await(app.ViewModel.ReadPlaylistAsync(made)).Select(t => t.DisplayTitle));
    }

    /// <summary>A smart playlist can be thousands of songs: they go in the queue as one change, not one each.</summary>
    [AvaloniaFact]
    public void Many_songs_go_into_the_queue_at_once_in_their_place()
    {
        using var app = new AppHarness();
        var songs = app.Library.Results.ToList();
        var queue = app.ViewModel.Queue;
        queue.Add(songs.Take(2));
        int changes = 0;
        queue.Items.CollectionChanged += (_, _) => changes++;

        var added = queue.Add(Enumerable.Range(0, 5000).Select(i => songs[i % songs.Count]), 1);
        AppHarness.Settle(200);

        Assert.Equal(1, changes);
        Assert.Equal((5000, 5002), (added.Count, queue.Items.Count));
        Assert.Same(added[0], queue.Items[1]);
        Assert.Same(songs[1], queue.Items[^1].Track);
        Assert.Equal(Enumerable.Range(1, 5002), queue.Items.Select(i => i.Number));
        // The list on screen has them in the same order.
        var shown = Find<ListBox>(app, "QueueList").GetVisualDescendants().OfType<ListBoxItem>().Select(i => i.DataContext)
            .OfType<QueueItem>().OrderBy(i => i.Number).ToList();
        Assert.True(shown.Count > 3);
        Assert.Equal(queue.Items.Take(shown.Count), shown);
    }

    [AvaloniaFact]
    public void One_that_finds_nothing_says_so()
    {
        using var app = new AppHarness();
        PlaylistInfo made = Save(app, "rating:yes", "Hearts");
        Assert.Empty(app.Library.Results);
        Assert.Contains("rating:yes", app.Library.EmptyMessage);
        Assert.DoesNotContain("Drag songs", app.Library.EmptyMessage);
        app.ViewModel.AddPlaylistToQueue(made);
        AppHarness.WaitFor(() => app.ViewModel.Notice is not null);
        Assert.Contains("No songs match \"Hearts\"", app.ViewModel.Notice);
    }

    [AvaloniaFact]
    public void Songs_cant_be_added_or_taken_out_by_hand()
    {
        using var app = new AppHarness();
        PlaylistInfo made = Save(app, "basie", "Basie");
        app.ViewModel.CreatePlaylist("Saturday");
        AppHarness.Settle(150);

        var menu = new MenuItem();
        PlaylistsMenu.Fill(menu, app.ViewModel, app.Library.Results);
        Assert.Equal(["Saturday", "New playlist…"], menu.Items.OfType<MenuItem>().Select(i => (string?)i.Header));

        // Dragged onto its name: not lit up, nothing added, and the DJ hears why.
        var row = Find<DataGrid>(app, "TrackGrid").GetVisualDescendants().OfType<DataGridRow>().First(r => r.DataContext == app.Library.ResultRows[0]);
        var item = Find<ListBox>(app, "PlaylistList").GetVisualDescendants().OfType<ListBoxItem>().First(i => i.DataContext is PlaylistInfo { IsSmart: true });
        bool lit = true;
        app.MouseDrag(row.TranslatePoint(new Point(200, row.Bounds.Height / 2), app.Window)!.Value,
            item.TranslatePoint(new Point(40, item.Bounds.Height / 2), app.Window)!.Value,
            over: () => lit = item.Classes.Contains("drop-target"));
        AppHarness.Settle(200);
        Assert.False(lit);
        Assert.Contains("smart playlist", app.ViewModel.Notice);
        Assert.Empty(app.Database.GetPlaylistEntries(made.Id));
    }

    [AvaloniaFact]
    public void Its_search_is_changed_and_it_follows_a_renamed_label_and_new_labels()
    {
        using var app = new AppHarness();
        PlaylistInfo made = Save(app, "basie", "Mine");
        app.ViewModel.PromptAsync = (_, _, _, now) => Task.FromResult<string?>(now == "basie" ? "label:slow" : null);
        Click(Find<MenuItem>(app, "PlaylistChangeSearchItem"));
        AppHarness.Settle();
        Assert.Equal("label:slow", app.Library.SelectedPlaylist?.Search);
        Assert.Empty(app.Library.Results);

        Track topsy = app.Database.Search("topsy").Single();
        app.ViewModel.SetLabel([topsy], "Slow", true);
        AppHarness.Settle();
        Assert.Equal(["Topsy"], Shown(app));

        app.ViewModel.RenameLabel("Slow", "Drag");
        AppHarness.Settle();
        Assert.Equal("label:Drag", app.Library.SelectedPlaylist?.Search);
        Assert.Equal(["Topsy"], Shown(app));
        Assert.Equal(made.Id, app.Library.SelectedPlaylist?.Id);
    }

    [AvaloniaFact]
    public void Deleting_it_asks_and_leaves_the_songs()
    {
        using var app = new AppHarness();
        PlaylistInfo made = Save(app, "basie", "Basie");
        int songs = app.Database.Search(null).Count;
        string? asked = null;
        app.ViewModel.ConfirmAsync = (_, message, _) =>
        {
            asked = message;
            return Task.FromResult(asked is not null && app.Library.Playlists.Count == 1);
        };
        AppHarness.Await(app.ViewModel.DeletePlaylistAsync(made));
        AppHarness.Settle(200);
        Assert.Contains("basie", asked);
        Assert.Empty(app.Library.Playlists);
        Assert.Equal(songs, app.Database.Search(null).Count);
    }
}
