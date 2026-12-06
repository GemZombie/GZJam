using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using GZJam.App.ViewModels;
using GZJam.Library;
using GZJam.Testing;

namespace GZJam.App.Tests;

/// <summary>Versions of the same song in the song list (#9): one row, the others folded under it.</summary>
public sealed class VersionsAppTests
{
    /// <summary>Three versions of Shiny Stockings, a cover of it, and another song.</summary>
    private static string Music()
    {
        string music = Directory.CreateTempSubdirectory("gzjam-versions-music-").FullName;
        void Song(string file, string title, string artist, string album) =>
            TestMp3.Write(Path.Combine(music, file), new TestMp3.Tags(title, artist, album, Duration: TimeSpan.FromSeconds(180)));
        Song("Basie/Decca/Shiny Stockings.mp3", "Shiny Stockings", "Count Basie", "Decca");
        Song("Basie/Live/Shiny Stockings (Live).mp3", "Shiny Stockings (Live)", "Count Basie and His Orchestra", "Live in Paris");
        Song("Basie/Best/Shiny Stockings.mp3", "Shiny Stockings", "Count Basie Orchestra", "The Best of");
        Song("Ella/Shiny Stockings.mp3", "Shiny Stockings", "Ella Fitzgerald", "Ella and Basie");
        Song("Basie/Decca/Corner Pocket.mp3", "Corner Pocket", "Count Basie", "Decca");
        return music;
    }

    private static List<string> Rows(AppHarness app) =>
        [.. app.Library.ResultRows.Select(t => $"{(t.IsOtherVersion ? "  " : "")}{t.DisplayTitle} | {t.Album}{(t.HasVersionsChip ? " [" + t.VersionsChipText + "]" : "")}")];

    private static void Refresh(AppHarness app)
    {
        app.Library.RefreshResults();
        AppHarness.WaitFor(() => !app.Library.IsSearching);
        AppHarness.Settle(100);
    }

    [AvaloniaFact]
    public void A_songs_versions_are_one_row_the_hearted_on_top_and_unfold_under_it()
    {
        string music = Music();
        try
        {
            using var app = new AppHarness(musicFolder: music);
            string best = Path.Combine(music, "Basie", "Best", "Shiny Stockings.mp3");
            app.Database.SetRating([best], Rating.Loved);
            app.Library.SearchText = "shiny";
            AppHarness.WaitFor(() => !app.Library.IsSearching && app.Library.Results.Count == 4);
            Refresh(app);

            Assert.Equal(2, app.Library.ResultRows.Count);   // Basie's three as one, and Ella's cover
            Track row = app.Library.ResultRows.Single(t => t.HasVersionsChip);
            Assert.Equal("The Best of", row.Album);   // the hearted one
            Assert.Equal("▸ 3 versions", row.VersionsChipText);
            Assert.DoesNotContain(app.Library.ResultRows, t => t.Artist == "Ella Fitzgerald" && t.HasVersionsChip);

            // The chip: the other two under it, the rest of the list as it was.
            var grid = app.Window.FindControl<DataGrid>("TrackGrid")!;
            app.Library.ToggleVersions(row);
            AppHarness.Settle(100);
            Assert.Equal(4, app.Library.ResultRows.Count);
            int at = app.Library.ResultRows.ToList().IndexOf(row);
            Assert.All(app.Library.ResultRows.Skip(at + 1).Take(2), t => Assert.True(t.IsOtherVersion));
            Assert.Equal("▾ 3 versions", row.VersionsChipText);
            app.Screenshot("versions-unfolded");

            // ← on one of them folds them, and its song's row is selected.
            grid.Focus();
            grid.SelectedItem = app.Library.ResultRows[at + 1];
            app.Window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
            app.Window.KeyRelease(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
            Assert.Equal(2, app.Library.ResultRows.Count);
            Assert.Same(row, grid.SelectedItem);

            // → unfolds them again; they stay unfolded through a new search for the same song.
            app.Window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            app.Window.KeyRelease(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            Assert.Equal(4, app.Library.ResultRows.Count);
            Refresh(app);
            Assert.Equal(4, app.Library.ResultRows.Count);
        }
        finally
        {
            Directory.Delete(music, recursive: true);
        }
    }

    [AvaloniaFact]
    public void A_search_that_finds_one_version_shows_it_with_the_others_unfoldable()
    {
        string music = Music();
        try
        {
            using var app = new AppHarness(musicFolder: music);
            app.Library.SearchText = "paris";
            AppHarness.WaitFor(() => !app.Library.IsSearching && app.Library.Results.Count == 1);
            AppHarness.Settle(100);

            Track row = Assert.Single(app.Library.ResultRows);
            Assert.Equal("Live in Paris", row.Album);
            Assert.True(row.HasVersionsChip);
            Assert.Equal("▸ 3 versions", row.VersionsChipText);

            app.Library.ToggleVersions(row);
            Assert.Equal(["Shiny Stockings (Live) | Live in Paris [▾ 3 versions]", "  Shiny Stockings | The Best of", "  Shiny Stockings | Decca"],   // in folder order
                Rows(app));

            // The whole library: five songs, four rows; the open song stays open.
            app.Library.SearchText = "";
            AppHarness.WaitFor(() => !app.Library.IsSearching && app.Library.Results.Count == 5);
            AppHarness.Settle(100);
            Assert.Equal(5, app.Library.ResultRows.Count);
            Assert.Equal(2, app.Library.ResultRows.Count(t => t.IsOtherVersion));
        }
        finally
        {
            Directory.Delete(music, recursive: true);
        }
    }

    [AvaloniaFact]
    public void A_song_retitled_as_a_version_folds_in_at_once_and_out_again_on_undo()
    {
        string music = Music();
        try
        {
            using var app = new AppHarness(musicFolder: music);
            AppHarness.WaitFor(() => !app.Library.IsSearching && app.Library.Results.Count == 5);
            AppHarness.Settle(100);
            Assert.Equal(3, app.Library.ResultRows.Count);   // Basie's three as one, Ella's, Corner Pocket
            var grid = app.Window.FindControl<DataGrid>("TrackGrid")!;
            Track pocket = app.Library.ResultRows.Single(t => t.DisplayTitle == "Corner Pocket");
            grid.SelectedItem = pocket;

            // Corner Pocket was Shiny Stockings all along: one more version, its row gone, the song's selected.
            TagEditOutcome outcome = AppHarness.Await(app.ViewModel.EditTagsAsync([pocket],
                new Dictionary<string, string?> { [SongFields.Title] = "Shiny Stockings" }))!;
            AppHarness.WaitFor(() => app.Library.ResultRows.Count == 2);
            AppHarness.Settle(100);
            Track row = app.Library.ResultRows.Single(t => t.HasVersionsChip);
            Assert.Equal("▸ 4 versions", row.VersionsChipText);
            Assert.DoesNotContain(pocket, app.Library.ResultRows);
            Assert.Same(row, grid.SelectedItem);

            // Undo: its own song again.
            AppHarness.Await(outcome.Undo());
            AppHarness.WaitFor(() => app.Library.ResultRows.Count == 3);
            Assert.Equal("▸ 3 versions", app.Library.ResultRows.Single(t => t.HasVersionsChip).VersionsChipText);
            Assert.False(app.Library.ResultRows.Single(t => t.DisplayTitle == "Corner Pocket").HasVersionsChip);
        }
        finally
        {
            Directory.Delete(music, recursive: true);
        }
    }

    [AvaloniaFact]
    public void A_decks_song_swaps_for_another_version_until_the_room_hears_it()
    {
        string music = Music();
        try
        {
            using var app = new AppHarness(musicFolder: music);
            AppHarness.WaitFor(() => !app.Library.IsSearching && app.Library.Results.Count == 5);
            Track decca = app.Library.Results.Single(t => t.Album == "Decca" && t.DisplayTitle == "Shiny Stockings");
            Track live = app.Library.Results.Single(t => t.Album == "Live in Paris");
            Track pocket = app.Library.Results.Single(t => t.DisplayTitle == "Corner Pocket");
            DeckViewModel deck = app.ViewModel.Deck1!;

            Assert.True(AppHarness.Await(app.ViewModel.LoadToDeckAsync(deck, pocket)));
            Assert.False(deck.CanSwapVersion);   // one version only
            Assert.True(AppHarness.Await(app.ViewModel.LoadToDeckAsync(deck, decca)));
            Assert.True(deck.CanSwapVersion);
            Assert.Equal("3 versions", deck.VersionsText);
            AppHarness.Settle(100);
            app.Screenshot("versions-deck");
            var versions = app.ViewModel.VersionsOf(decca);
            Assert.Equal(3, versions.Count);
            Assert.Contains(decca, versions);   // the song list's own copies
            Assert.Equal("Shiny Stockings (Live) – Count Basie and His Orchestra · Live in Paris · 2:59",   // the test file's length
                MainWindowViewModel.DescribeVersion(live, decca));

            // Swapped, and back with Undo; nothing goes to the queue.
            Assert.True(AppHarness.Await(app.ViewModel.SwapVersionAsync(deck, live)));
            Assert.Same(live, deck.Track);
            Assert.Equal(live.Path, deck.Deck.TrackPath);
            Assert.Empty(app.ViewModel.Queue.Items);
            app.ViewModel.NoticeUndo!();
            AppHarness.WaitFor(() => deck.Track == decca);

            // The room hears it: no chip, and no swap.
            deck.TogglePlayCommand.Execute(null);
            deck.Refresh();
            Assert.True(deck.IsOnAir);
            Assert.False(deck.CanSwapVersion);
            Assert.False(AppHarness.Await(app.ViewModel.SwapVersionAsync(deck, live)));
            Assert.Same(decca, deck.Track);
        }
        finally
        {
            Directory.Delete(music, recursive: true);
        }
    }

    [AvaloniaFact]
    public void A_queued_songs_chip_puts_another_version_in_its_place()
    {
        string music = Music();
        try
        {
            using var app = new AppHarness(musicFolder: music);
            AppHarness.WaitFor(() => !app.Library.IsSearching && app.Library.Results.Count == 5);
            Track best = app.Library.Results.Single(t => t.Album == "The Best of");
            Track live = app.Library.Results.Single(t => t.Album == "Live in Paris");
            Track pocket = app.Library.Results.Single(t => t.DisplayTitle == "Corner Pocket");
            app.ViewModel.Queue.Add([pocket, best, pocket]);
            AppHarness.Settle(100);
            QueueItem item = app.ViewModel.Queue.Items[1];
            Assert.True(item.HasVersions);
            Assert.Equal("3 versions", item.VersionsText);
            Assert.False(app.ViewModel.Queue.Items[0].HasVersions);
            app.Screenshot("versions-queue");

            app.ViewModel.SwapVersion(item, live);
            Assert.Equal([pocket, live, pocket], app.ViewModel.Queue.Items.Select(i => i.Track));
            app.ViewModel.NoticeUndo!();
            Assert.Equal([pocket, best, pocket], app.ViewModel.Queue.Items.Select(i => i.Track));
        }
        finally
        {
            Directory.Delete(music, recursive: true);
        }
    }

    [AvaloniaFact]
    public void The_menu_plays_a_version_first_splits_one_off_and_joins_songs_each_undoable()
    {
        string music = Music();
        try
        {
            using var app = new AppHarness(musicFolder: music);
            AppHarness.WaitFor(() => !app.Library.IsSearching && app.Library.Results.Count == 5);
            AppHarness.Settle(100);
            string best = Path.Combine(music, "Basie", "Best", "Shiny Stockings.mp3");
            app.Database.SetRating([best], Rating.Loved);
            Refresh(app);
            Track Row() => app.Library.ResultRows.Single(t => t.HasVersionsChip);
            Track Shown(string album) => app.Library.Results.Single(t => t.Album == album && t.DisplayTitle.StartsWith("Shiny", StringComparison.Ordinal) && t.Artist != "Ella Fitzgerald");
            void Settled(Func<bool> done)
            {
                AppHarness.WaitFor(() => !app.Library.IsSearching && done());
                AppHarness.Settle(100);
            }
            Assert.Equal("The Best of", Row().Album);

            // Play this version first: the Decca one on the row, over the hearted one; Undo, back.
            AppHarness.Await(app.ViewModel.PlayVersionFirstAsync(Shown("Decca")));
            Settled(() => Row().Album == "Decca");
            Assert.True(Row().IsFirstVersion);
            app.ViewModel.NoticeUndo!();
            Settled(() => Row().Album == "The Best of");

            // Not a version of this: the live one on its own, and the queued copy says so.
            app.ViewModel.Queue.Add([Shown("Live in Paris")]);
            QueueItem queued = app.ViewModel.Queue.Items[0];
            Assert.True(queued.HasVersions);
            AppHarness.Await(app.ViewModel.NotAVersionAsync([Shown("Live in Paris")]));
            Settled(() => app.Library.ResultRows.Count == 4);
            Assert.Equal("▸ 2 versions", Row().VersionsChipText);
            Assert.False(queued.HasVersions);
            app.ViewModel.NoticeUndo!();
            Settled(() => app.Library.ResultRows.Count == 3);
            Assert.Equal("▸ 3 versions", Row().VersionsChipText);
            Assert.True(queued.HasVersions);

            // Versions of one song: Ella's joins Basie's (the song with the most), all of it; Undo, apart again.
            Track ella = app.Library.ResultRows.Single(t => t.Artist == "Ella Fitzgerald");
            Assert.True(MainWindowViewModel.CanJoinVersions([ella, Row()]));
            Assert.False(MainWindowViewModel.CanJoinVersions([Shown("Decca"), Row()]));
            AppHarness.Await(app.ViewModel.JoinVersionsAsync([ella, Row()]));
            Settled(() => app.Library.ResultRows.Count == 2);
            Assert.Equal("▸ 4 versions", Row().VersionsChipText);
            app.ViewModel.NoticeUndo!();
            Settled(() => app.Library.ResultRows.Count == 3);
            Assert.Equal("▸ 3 versions", Row().VersionsChipText);
        }
        finally
        {
            Directory.Delete(music, recursive: true);
        }
    }

    [AvaloniaFact]
    public void A_playlist_shows_every_version_it_has()
    {
        string music = Music();
        try
        {
            using var app = new AppHarness(musicFolder: music);
            AppHarness.WaitFor(() => !app.Library.IsSearching && app.Library.Results.Count == 5);
            var paths = app.Library.Results.Where(t => t.DisplayTitle.StartsWith("Shiny", StringComparison.Ordinal)).Select(t => t.Path).ToList();
            long id = app.Database.CreatePlaylist("Friday").Id;
            app.Database.AddToPlaylist(id, paths);
            app.Library.RefreshPlaylists();
            app.Library.SelectedPlaylist = app.Library.Playlists.Single(p => p.Id == id);
            AppHarness.WaitFor(() => !app.Library.IsSearching && app.Library.Results.Count == 4);
            AppHarness.Settle(100);

            Assert.Equal(4, app.Library.ResultRows.Count);
            Assert.DoesNotContain(app.Library.ResultRows, t => t.HasVersionsChip || t.IsOtherVersion);
        }
        finally
        {
            Directory.Delete(music, recursive: true);
        }
    }
}
