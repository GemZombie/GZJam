using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using GZCrate.App.Look;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;
using SkiaSharp;

namespace GZCrate.App.Tests;

/// <summary>
/// Library (#546): every song with GZJam's search, the albums, and the playlists, smart ones too.
/// A song is the same one wherever it's found, with one set of changes and one Undo.
/// </summary>
public sealed class LibraryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-library-").FullName;
    private readonly string _music;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;
    private bool _gzjamOpen;

    public LibraryTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _music = Directory.CreateDirectory(Path.Combine(_folder, "Music")).FullName;
        _root = _database.AddRoot(_music);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string In(string relative) => Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));

    private string Mp3(string relative, TestMp3.Tags tags)
    {
        TestMp3.Write(In(relative), tags);
        return In(relative);
    }

    /// <summary>Two Basie albums and a Millinder one.</summary>
    private void Songs()
    {
        Mp3("April/01.mp3", new(Title: "April in Paris", Artist: "Count Basie", Album: "April in Paris", Track: 1, Year: 1956, Genre: "Swing"));
        Mp3("April/02.mp3", new(Title: "Corner Pocket", Artist: "Count Basie", Album: "April in Paris", Track: 2, Year: 1956, Genre: "Swing"));
        Mp3("April/10.mp3", new(Title: "Shiny Stockings", Artist: "Count Basie", Album: "April in Paris", Track: 10, Year: 1956, Genre: "Swing"));
        Mp3("Atomic/09.mp3", new(Title: "Splanky", Artist: "Count Basie", Album: "The Atomic Mr. Basie", Track: 9, Year: 1958, Genre: "Swing"));
        Mp3("Millinder/01.mp3", new(Title: "Apollo Jump", Artist: "Lucky Millinder", Album: "Apollo Jump", Track: 1, Year: 1983, Genre: "Jump blues"));
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
    }

    private async Task<MainWindow> WindowAsync()
    {
        SqliteConnection.ClearAllPools();
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => _gzjamOpen)
        {
            FoldersFile = Path.Combine(_folder, "folders.json"),
            RenameSettingsFile = Path.Combine(_folder, "rename.json"),
            SettingsFile = Path.Combine(_folder, "settings.json"),
        };
        window.Tree.Places = window.Tree.Sticks = () => [];
        window.Show();
        await window.AlbumsLoaded;
        await window.Playlists;
        return window;
    }

    private static string? Text(MainWindow window, string name) => window.FindControl<TextBlock>(name)!.Text;

    private static LibraryItem Item(MainWindow window, string name) => window.LibraryItems.Single(i => i.Name == name);

    private static async Task SearchAsync(MainWindow window, string text)
    {
        window.FindControl<SearchField>("SongSearchBox")!.Text = text;
        await window.Listed;
        Dispatcher.UIThread.RunJobs();
    }

    private static void Choose(MainWindow window, string name) => window.FindControl<ListBox>("LibraryList")!.SelectedItem = Item(window, name);

    private static void Select(MainWindow window, params string[] titles)
    {
        var grid = window.FindControl<DataGrid>("SongGrid")!;
        grid.SelectedItems.Clear();
        foreach (var row in window.Songs.Where(r => titles.Contains(r.Title)))
            grid.SelectedItems.Add(row);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Type(MainWindow window, string field, string value)
    {
        window.Fields.Single(f => f.Field == field).Text = value;
        Dispatcher.UIThread.RunJobs();
    }

    private static IEnumerable<string?> Titles(MainWindow window) => window.Songs.Select(s => s.Title);

    // ───────────── Songs ─────────────

    [AvaloniaFact]
    public async Task Every_song_is_listed_and_found_with_GZJam_s_search_words()
    {
        Songs();
        _database.SetRating([In("April/02.mp3")], Rating.Loved);
        var window = await WindowAsync();
        Assert.Equal(["Songs", "Albums", "Playlists"], window.LibraryItems.Select(i => i.Name));
        Assert.Equal(["5", "3", "0"], window.LibraryItems.Select(i => i.CountText));
        Assert.Equal(5, window.Songs.Count);
        Assert.Equal("5 songs, 0 selected", Text(window, "SummaryText"));   // a tag typed never goes to all of them by itself
        Assert.False(window.FindControl<ToggleButton>("OnlyToFix")!.IsVisible);
        Assert.False(window.FindControl<TextBox>("AlbumFilter")!.IsEffectivelyVisible);

        await SearchAsync(window, "artist:basie year:1956");
        Assert.Equal(["April in Paris", "Corner Pocket", "Shiny Stockings"], Titles(window));
        Assert.Equal("3 songs", Text(window, "FoundText"));
        await SearchAsync(window, "rating:yes");
        Assert.Equal(["Corner Pocket"], Titles(window));
        Assert.Equal(Rating.Loved, window.Songs[0].Rating);
        await SearchAsync(window, "polka");
        Assert.Empty(window.Songs);
        Assert.Equal("No songs found", Text(window, "FoundText"));

        // Gone to the albums and back, the search is as it was.
        await SearchAsync(window, "basie");
        Choose(window, "Albums");
        Assert.True(window.FindControl<TextBox>("AlbumFilter")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<Border>("SearchBar")!.IsVisible);
        Choose(window, "Songs");
        await window.Listed;
        Assert.Equal(4, window.Songs.Count);
        await SearchAsync(window, "");
        Assert.Equal(5, window.Songs.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Numbers_sort_as_numbers_and_the_order_holds_through_a_search()
    {
        Songs();
        var window = await WindowAsync();
        var view = (Avalonia.Collections.DataGridCollectionView)window.FindControl<DataGrid>("SongGrid")!.ItemsSource!;
        var number = window.FindControl<DataGrid>("SongGrid")!.Columns.Single(c => (c.Header as string) == "#");
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();   // a header not laid out yet sorts nothing
        number.Sort(ListSortDirection.Descending);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["10", "9", "2", "1", "1"], window.Songs.Select(s => s.TrackNumber));
        Assert.NotEmpty(view.SortDescriptions);
        await SearchAsync(window, "basie");
        Assert.Equal(["10", "9", "2", "1"], window.Songs.Select(s => s.TrackNumber));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_search_box_suggests_as_GZJam_s_does()
    {
        Songs();
        var window = await WindowAsync();
        window.Find();
        Dispatcher.UIThread.RunJobs();
        window.KeyTextInput("artist:lu");
        var box = window.FindControl<SearchField>("SongSearchBox")!;
        Assert.Equal(["Lucky Millinder"], box.Shown.Select(s => s.Text));
        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Contains("Lucky Millinder", box.Text);
        await window.Listed;
        Assert.Equal(["Apollo Jump"], Titles(window));
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await window.Listed;
        Assert.Equal("", box.Text);
        Assert.Equal(5, window.Songs.Count);
        window.Close();
    }

    // ───────────── One set of changes ─────────────

    [AvaloniaFact]
    public async Task A_change_is_the_song_s_wherever_it_s_found_and_saved_and_undone_once()
    {
        Songs();
        var playlist = _database.CreatePlaylist("Tuesday");
        _database.AddToPlaylist(playlist.Id, [In("Atomic/09.mp3"), In("April/10.mp3")]);
        var window = await WindowAsync();
        await SearchAsync(window, "genre:swing");
        Select(window, "Splanky", "Shiny Stockings");
        Type(window, SongFields.Genre, "Lindy hop");
        Assert.Equal("2 songs changed, not saved", Text(window, "PendingText"));

        await SearchAsync(window, "millinder");
        Select(window, "Apollo Jump");
        Type(window, SongFields.Year, "1942");
        Choose(window, "Tuesday");
        await window.Listed;
        Assert.Equal(["Lindy hop", "Lindy hop"], window.Songs.Select(s => s.Genre));
        window.Open(window.AllAlbums.Single(a => a.Name == "Apollo Jump"));
        Assert.Equal("1942", window.Songs.Single().Year);
        Assert.Equal("3 songs changed, not saved", Text(window, "PendingText"));
        Assert.Same(Item(window, "Albums"), window.FindControl<ListBox>("LibraryList")!.SelectedItem);

        Choose(window, "Songs");
        await SearchAsync(window, "genre:swing");
        Select(window, "Splanky");
        await window.SaveAsync();
        Assert.Equal("Saved 3 files.", Text(window, "StatusText"));
        Assert.Equal("Lindy hop", _database.FindTrack(In("Atomic/09.mp3"))!.Genre);
        Assert.Equal("1942", _database.FindTrack(In("Millinder/01.mp3"))!.Year?.ToString());
        // Lindy hop doesn't fit the search any more, but the songs don't go from under the DJ.
        Assert.Contains("Splanky", Titles(window));
        Assert.Equal("4 songs, 1 selected", Text(window, "SummaryText"));

        await window.UndoAsync();
        Assert.Equal("Put back 3 files.", Text(window, "StatusText"));
        Assert.Equal("Swing", _database.FindTrack(In("Atomic/09.mp3"))!.Genre);
        Assert.Equal("Swing", window.Songs.Single(s => s.Title == "Splanky").Genre);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Renamed_songs_stay_listed_and_selected_where_they_are_now()
    {
        Songs();
        var window = await WindowAsync();
        await SearchAsync(window, "basie");
        Select(window, "Splanky", "Corner Pocket");
        window.ShowRename = rename =>
        {
            rename.FindControl<TextBox>("PatternBox")!.Text = "%artist%/%title%";
            rename.ShowPlan();
            rename.Use();
            return Task.FromResult(rename.Result);
        };
        await window.RenameAsync();
        Assert.StartsWith("Renamed 2 files.", Text(window, "StatusText"));
        Assert.Equal(["April in Paris", "Corner Pocket", "Shiny Stockings", "Splanky"], Titles(window));
        Assert.Equal("4 songs, 2 selected", Text(window, "SummaryText"));
        Assert.Equal(In("Count Basie/Splanky.mp3"), window.Songs.Single(s => s.Title == "Splanky").Path);
        await window.UndoAsync();
        Assert.Equal(In("Atomic/09.mp3"), window.Songs.Single(s => s.Title == "Splanky").Path);
        Assert.Equal("4 songs, 2 selected", Text(window, "SummaryText"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Look_up_takes_songs_of_one_album()
    {
        Songs();
        var window = await WindowAsync();
        window.ShowLookup = _ => Task.FromResult<LookupChoice?>(null);
        Assert.False(window.FindControl<Button>("LookupButton")!.IsEnabled);
        Select(window, "Splanky", "Corner Pocket");
        await window.LookUpAsync();
        Assert.StartsWith("Look up takes one album at a time", Text(window, "StatusText"));
        bool asked = false;
        window.ShowLookup = _ =>
        {
            asked = true;
            return Task.FromResult<LookupChoice?>(null);
        };
        Select(window, "April in Paris", "Corner Pocket");
        await window.LookUpAsync();
        Assert.True(asked);
        window.Close();
    }

    // ───────────── Playlists ─────────────

    [AvaloniaFact]
    public async Task Playlists_are_listed_in_their_folders_with_their_songs_in_order()
    {
        Songs();
        string outside = Path.Combine(_folder, "outside.mp3");
        TestMp3.Write(outside, new(Title: "Outside", Artist: "Somebody"));
        var folder = _database.CreatePlaylistFolder("Nights");
        var tuesday = _database.CreatePlaylist("Tuesday", folder.Id);
        _database.AddToPlaylist(tuesday.Id, [In("Millinder/01.mp3"), In("April/02.mp3"), outside, In("April/02.mp3"), In("April/01.mp3")]);
        _database.CreateSmartPlaylist("Fifties", "year:1950-1959");
        var window = await WindowAsync();
        Assert.Equal(["Songs", "Albums", "Playlists", "Nights", "Fifties"], window.LibraryItems.Select(i => i.Name));
        Assert.Equal("4", Item(window, "Fifties").CountText);

        window.FindControl<ListBox>("LibraryList")!.SelectedItem = Item(window, "Nights");   // chosen with an arrow key, it opens nothing
        Assert.Equal(5, window.Songs.Count);
        Dispatcher.UIThread.RunJobs();
        window.FindControl<ListBox>("LibraryList")!.ContainerFromItem(Item(window, "Nights"))!.Focus();
        window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        Assert.Equal(["Songs", "Albums", "Playlists", "Nights", "Tuesday", "Fifties"], window.LibraryItems.Select(i => i.Name));

        Choose(window, "Tuesday");
        await window.Listed;
        Assert.Equal(["Apollo Jump", "Corner Pocket", "April in Paris"], Titles(window));   // each once
        Assert.Equal("3 songs · 1 not in your music folders", Text(window, "FoundText"));
        await SearchAsync(window, "basie");
        Assert.Equal(["Corner Pocket", "April in Paris"], Titles(window));

        Choose(window, "Fifties");
        await window.Listed;
        Assert.Equal(4, window.Songs.Count);
        await SearchAsync(window, "splanky");
        Assert.Equal(["Splanky"], Titles(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task While_GZJam_is_open_the_library_can_be_searched_but_not_saved()
    {
        Songs();
        _gzjamOpen = true;
        var window = await WindowAsync();
        Mp3("New/01.mp3", new(Title: "Brand New", Artist: "Count Basie", Album: "New", Track: 1));
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);   // GZJam found it since
        await SearchAsync(window, "brand");
        Select(window, "Brand New");
        Type(window, SongFields.Year, "2026");
        await window.SaveAsync();
        Assert.StartsWith("Close GZJam to save", Text(window, "StatusText"));
        _gzjamOpen = false;
        window.Tick();
        await window.SaveAsync();
        Assert.Equal("Saved 1 file.", Text(window, "StatusText"));
        Assert.Equal(2026, _database.FindTrack(In("New/01.mp3"))!.Year);
        window.Close();
    }

    // ───────────── Files ─────────────

    [AvaloniaFact]
    public async Task Files_asks_for_a_folder_and_Library_comes_back_as_it_was()
    {
        Songs();
        var window = await WindowAsync();
        await SearchAsync(window, "splanky");
        ToggleButton files = window.FindControl<ToggleButton>("FilesKey")!, library = window.FindControl<ToggleButton>("LibraryKey")!;
        void Press(ToggleButton key)
        {
            key.IsChecked = key.IsChecked != true;   // as a click does first
            key.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Press(files);
        Assert.True(window.FindControl<TextBlock>("FolderHint")!.IsVisible);
        Assert.False(window.FindControl<ListBox>("LibraryList")!.IsVisible);
        Assert.Empty(window.Songs);
        Press(files);   // on already: it stays on
        Assert.True(files.IsChecked);

        string downloads = Path.Combine(_folder, "Downloads");
        TestMp3.Write(Path.Combine(downloads, "loose.mp3"), new(Title: "Loose", Artist: "Somebody"));
        await window.OpenFolderAsync(downloads);
        Assert.Equal(["Loose"], Titles(window));
        Press(library);
        await window.Listed;
        Assert.Equal((true, false), (library.IsChecked, files.IsChecked));
        Assert.Equal(["Splanky"], Titles(window));
        Press(files);
        for (int i = 0; i < 100 && !window.Songs.Any(); i++)
            await Task.Delay(20, Token);
        Assert.Equal(["Loose"], Titles(window));
        Assert.Equal(downloads, window.FolderOpen);
        window.Close();
    }

    // ───────────── Sizes ─────────────

    /// <summary>A collection of 60,000 songs, made in the library alone: no files.</summary>
    [AvaloniaFact]
    public async Task Sixty_thousand_songs_are_searched_and_sorted_quickly()
    {
        const int songs = 60_000;
        using (var c = new SqliteConnection($"Data Source={_database.DatabasePath}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $$"""
                WITH RECURSIVE n(i) AS (SELECT 0 UNION ALL SELECT i + 1 FROM n WHERE i < {{songs - 1}})
                INSERT INTO tracks (root_id, path, folder, file_name, file_size, modified_utc, title, artist, album, genre, year, track_number, duration_ms)
                SELECT {{_root.Id}}, $music || 'Artist ' || (i / 120) || $slash || 'Album ' || (i / 12) || $slash || i || '.mp3',
                       'Artist ' || (i / 120) || '/Album ' || (i / 12), i || '.mp3', 1, 1, 'Song ' || i, 'Artist ' || (i / 120), 'Album ' || (i / 12),
                       CASE i % 3 WHEN 0 THEN 'Swing' WHEN 1 THEN 'Blues' ELSE 'Jump' END, 1930 + i % 60, i % 12 + 1, 120000 + i FROM n;
                """;
            cmd.Parameters.AddWithValue("$music", _music + Path.DirectorySeparatorChar);
            cmd.Parameters.AddWithValue("$slash", Path.DirectorySeparatorChar.ToString());
            cmd.ExecuteNonQuery();
        }
        var said = TestContext.Current.TestOutputHelper;
        var clock = Stopwatch.StartNew();
        double Lap(string what)
        {
            Dispatcher.UIThread.RunJobs();
            double took = clock.Elapsed.TotalMilliseconds;
            said?.WriteLine($"{what}: {took:0} ms");
            clock.Restart();
            return took;
        }
        var window = await WindowAsync();
        Assert.Equal(songs, window.Songs.Count);
        Lap("Opened");
        await SearchAsync(window, "genre:swing");
        Assert.Equal(songs / 3, window.Songs.Count);
        double found = Lap("20,000 found");
        await SearchAsync(window, "title:\"song 59999\"");
        Assert.Single(window.Songs);
        double one = Lap("One found");
        await SearchAsync(window, "");
        double all = Lap("All again");
        window.FindControl<DataGrid>("SongGrid")!.Columns.Single(c => (c.Header as string) == "Title").Sort(ListSortDirection.Ascending);
        double sorted = Lap("Sorted by title");
        Assert.Equal(["Song 0", "Song 1", "Song 10"], window.Songs.Take(3).Select(s => s.Title));
        window.Close();
        Assert.True(Math.Max(Math.Max(found, one), Math.Max(all, sorted)) < 5000, $"{found:0}, {one:0}, {all:0}, {sorted:0} ms");
    }

    [AvaloniaTheory]
    [InlineData("Light", 1360, 820)]
    [InlineData("Dark", 1360, 820)]
    [InlineData("Dark", 900, 520)]
    public async Task Library_has_room_for_its_list_and_its_songs(string theme, int width, int height)
    {
        string[] titles = ["Shiny Stockings", "Corner Pocket", "Splanky", "Li'l Darlin'", "Whirly-Bird", "Teddy the Toad", "Moten Swing", "Blues in Hoss' Flat"];
        double[] tempos = [138, 129, 134, 62, 127, 126, 121, 122];
        for (int i = 0; i < titles.Length; i++)
        {
            string path = Mp3($"Basie {i / 3}/{i + 1:00} {titles[i]}.mp3", new(Title: titles[i], Artist: "Count Basie", Album: $"Basie, volume {i / 3 + 1}", Track: i + 1, Year: 1955 + i / 3, Genre: "Swing"));
            if (i % 3 == 0)
                File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(path)!, "folder.jpg"), FakeMusicBrainz.Picture(200, 200, new SKColor((byte)(60 + i * 20), 80, 110)));
        }
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        var paths = _database.Search(null, cancellationToken: Token).ToDictionary(t => t.Title!, t => t.Path);
        for (int i = 0; i < titles.Length; i++)
            _database.SetManualBpm([paths[titles[i]]], tempos[i]);
        _database.SetRating([paths["Shiny Stockings"], paths["Moten Swing"]], Rating.Loved);
        var folder = _database.CreatePlaylistFolder("Weekly dances");
        _database.CreatePlaylist("Beginners' night", folder.Id);
        foreach (string name in new[] { "Tuesday warm-up", "Balboa, fast", "Blues night", "Last hour" })
            _database.AddToPlaylist(_database.CreatePlaylist(name).Id, paths.Values.Take(name.Length % 8 + 1));
        _database.CreateSmartPlaylist("Loved, medium, not lately", "rating:yes -played:90");
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var window = await WindowAsync();
        (window.Width, window.Height) = (width, height);
        await SearchAsync(window, "artist:basie bpm:120-140");
        Select(window, "Shiny Stockings", "Splanky", "Moten Swing");
        Type(window, SongFields.Genre, "Lindy hop");
        Shot(window, $"library-songs-{width}-{theme}");
        double list = window.FindControl<ListBox>("LibraryList")!.Bounds.Height, songs = window.FindControl<DataGrid>("SongGrid")!.Bounds.Height;
        window.Open(window.AllAlbums[0]);
        Shot(window, $"library-albums-{width}-{theme}");
        double albums = window.FindControl<ListBox>("AlbumList")!.Bounds.Height;
        window.Revert();
        window.Close();
        Assert.True(list >= 200 && songs >= 200 && albums >= 90, $"list {list}, songs {songs}, albums {albums}");
    }

    private static void Shot(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
}
