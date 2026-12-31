using Avalonia;
using Avalonia.Controls;
using ToggleButton = Avalonia.Controls.Primitives.ToggleButton;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using GZJam.Library;
using GZJam.Testing;
using GZJam.UI;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// Files (#547): any folder on the computer, its songs in GZJam's library or not, every tool working
/// on both in one go. And the songs of folders outside the music added to it (#515), moved or
/// copied, with Undo.
/// </summary>
public sealed class FolderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-folders-").FullName;
    private readonly string _music, _downloads;
    private readonly LibraryDatabase _database;
    private bool _gzjamOpen;

    public FolderTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _music = Directory.CreateDirectory(Path.Combine(_folder, "Music")).FullName;
        _downloads = Directory.CreateDirectory(Path.Combine(_folder, "Downloads")).FullName;
        _database.AddRoot(_music);
        Mp3(_music, "Jump/01 - Caldonia.mp3", new(Title: "Caldonia", Artist: "Louis Jordan", Album: "Jump", Track: 1));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Mp3(string folder, string relative, TestMp3.Tags tags)
    {
        string path = In(folder, relative);
        TestMp3.Write(path, tags);
        return path;
    }

    private static string In(string folder, string relative) => Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Two songs of an album with its picture, and one loose.</summary>
    private void Download()
    {
        Mp3(_downloads, "Atomic Basie/a.mp3", new(Title: "Splanky", Artist: "Count Basie", Album: "The Atomic Mr. Basie", Track: 9));
        Mp3(_downloads, "Atomic Basie/b.mp3", new(Title: "Li'l Darlin'", Artist: "Count Basie", Album: "The Atomic Mr. Basie", Track: 11));
        File.WriteAllBytes(In(_downloads, "Atomic Basie/folder.jpg"), [1, 2, 3]);
        Mp3(_downloads, "loose.mp3", new(Title: "Shout, Sister, Shout", Artist: "Lucky Millinder"));
    }

    private static List<SongRow> SongsIn(params string[] paths) => paths.Select(p => new SongRow(new Track { Path = p, Folder = "", FileName = Path.GetFileName(p) })).ToList();

    private async Task<MainWindow> WindowAsync(bool rescan = true)
    {
        if (rescan)
            new LibraryScanner(_database).Scan(_database.GetRoots()[0], cancellationToken: Token);
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => _gzjamOpen)
        {
            FoldersFile = Path.Combine(_folder, "folders.json"),
            AddSettingsFile = Path.Combine(_folder, "add.json"),
            RenameSettingsFile = Path.Combine(_folder, "rename.json"),
        };
        window.Tree.Places = () => [new FilePlace("Downloads", _downloads, FilesKind.Place)];
        window.Tree.Sticks = () => [];
        window.Show();
        await window.AlbumsLoaded;
        return window;
    }

    /// <summary>The downloads with the folders in them, every song selected.</summary>
    private async Task OpenAllAsync(MainWindow window)
    {
        await window.OpenFolderAsync(_downloads);
        await window.Tree.OpenAsync(window.Tree.Items.Single(i => i.Name == "Downloads"));
        Assert.Contains("Atomic Basie", Lines(window));
        Press(window, "BelowKey");
        await window.Listed;
        window.FindControl<DataGrid>("SongGrid")!.SelectAll();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(MainWindow window, string name)
    {
        var key = window.FindControl<ToggleButton>(name)!;
        key.IsChecked = key.IsChecked != true;   // as a click does first
        key.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void Select(MainWindow window, params string[] titles)
    {
        Dispatcher.UIThread.RunJobs();   // the list is drawn first
        var grid = window.FindControl<DataGrid>("SongGrid")!;
        grid.SelectedItems.Clear();
        foreach (var row in window.Songs.Where(r => titles.Contains(r.Title)))
            grid.SelectedItems.Add(row);
        Dispatcher.UIThread.RunJobs();
    }

    private static List<SongRow> Chosen(MainWindow window) => window.FindControl<DataGrid>("SongGrid")!.SelectedItems.OfType<SongRow>().ToList();

    private static void Type(MainWindow window, string field, string value)
    {
        window.Fields.Single(f => f.Field == field).Text = value;
        Dispatcher.UIThread.RunJobs();
    }

    private static IEnumerable<string?> Titles(MainWindow window) => window.Songs.Select(s => s.Title);

    private static List<string> Lines(MainWindow window) => window.Tree.Items.Select(i => i.Name).ToList();

    private static string? Found(MainWindow window) => window.FindControl<TextBlock>("FolderFound")!.Text;

    private static string? GenreIn(string path)
    {
        using var file = TagLib.File.Create(path);
        return file.Tag.FirstGenre;
    }

    private static string Status(MainWindow window) => window.FindControl<TextBlock>("StatusText")!.Text ?? "";

    /// <summary>Answers Add to my music as a DJ would.</summary>
    private static void Answer(MainWindow window, bool? move = null, string? pattern = null, Action<AddWindow>? look = null) => window.ShowAdd = async add =>
    {
        await add.Planned;
        if (move is { } moves)
            (moves ? add.FindControl<RadioButton>("MoveThem") : add.FindControl<RadioButton>("CopyThem"))!.IsChecked = true;
        if (pattern is not null)
        {
            add.FindControl<TextBox>("PatternBox")!.Text = pattern;
            add.FindControl<RadioButton>("ByTags")!.IsChecked = true;
            add.ShowPlan();
        }
        await add.Planned;
        look?.Invoke(add);
        add.Add();
        if (add.Result is null)
        {
            await add.Planned;   // typed just now: it showed the plan first
            add.Add();
        }
        return add.Result;
    };

    // ───────────── In the window ─────────────

    [AvaloniaFact]
    public async Task Any_folder_opens_in_the_music_or_not_and_the_library_s_songs_are_marked()
    {
        Download();
        var window = await WindowAsync();
        await window.OpenFolderAsync(_downloads);
        Assert.Equal(_downloads, window.FolderOpen);
        Assert.Equal(["MUSIC FOLDERS", _music, "THIS COMPUTER", "Downloads"], Lines(window));
        Assert.Equal(["Shout, Sister, Shout"], Titles(window));   // its own songs, not those in its folders
        Assert.Equal("1 song", Found(window));
        Assert.Empty(Chosen(window));   // nothing's selected: a tag typed goes nowhere by accident
        Assert.True(window.FindControl<Border>("AddBar")!.IsVisible);

        string later = Mp3(_music, "Jump/02 - Let the Good Times Roll.mp3", new(Title: "Let the Good Times Roll", Artist: "Louis Jordan"));
        await window.OpenFolderAsync(Path.Combine(_music, "Jump"));
        Assert.Equal(["♪", ""], window.Songs.Select(s => s.Mark));
        Assert.Equal("1 of 2 in GZJam's library", Found(window));
        Assert.False(window.FindControl<Border>("AddBar")!.IsVisible);   // it's in the music
        Assert.Equal("Jump", ((FilesItem)window.FindControl<ListBox>("FolderList")!.SelectedItem!).Name);
        Assert.Equal(1, _database.GetTrackCount());
        Assert.Null(_database.FindTrack(later));
        Assert.Single(_database.GetRoots());

        await window.OpenFolderAsync(Path.Combine(_folder, "nowhere"));
        Assert.EndsWith("isn't there.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Files_opens_where_it_was_left_and_says_when_the_folder_isn_t_there()
    {
        Download();
        var window = await WindowAsync();
        await window.OpenFolderAsync(In(_downloads, "Atomic Basie"));
        window.Close();

        window = await WindowAsync(rescan: false);
        Assert.Null(window.FolderOpen);   // Library is first
        await window.GoToFilesAsync();
        Assert.Equal(["Splanky", "Li'l Darlin'"], Titles(window));

        Directory.Move(_downloads, _downloads + "2");
        await window.GoToFilesAsync();
        Assert.Empty(window.Songs);
        Assert.Equal("It isn't there now", Found(window));
        Directory.Move(_downloads + "2", _downloads);
        await window.GoToFilesAsync();
        Assert.Equal(2, window.Songs.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Subfolders_too_lists_the_songs_below_but_never_a_whole_drive_by_a_click()
    {
        Download();
        var window = await WindowAsync();
        window.Tree.Places = () => [new FilePlace("Disk", _folder, FilesKind.Drive), new FilePlace("Downloads", _downloads, FilesKind.Place)];
        await window.OpenFolderAsync(_downloads);
        Press(window, "BelowKey");
        await window.Listed;
        Assert.Equal(["Shout, Sister, Shout", "Splanky", "Li'l Darlin'"], Titles(window));
        window.FindControl<ListBox>("FolderList")!.SelectedItem = window.Tree.Items.Single(i => i.Kind == FilesItemKind.Drive);
        await window.Listed;
        Assert.False(window.FindControl<ToggleButton>("BelowKey")!.IsChecked);
        Assert.Empty(window.Songs);
        Assert.Equal("No songs right in it", Found(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Songs_in_the_library_and_not_are_saved_in_one_go_and_undone_in_one()
    {
        string known = In(_music, "Jump/01 - Caldonia.mp3");
        var window = await WindowAsync();
        string other = Mp3(_music, "Jump/02 - Beware.mp3", new(Title: "Beware", Artist: "Louis Jordan"));
        _database.SetRating([known], Rating.Loved);
        await window.OpenFolderAsync(Path.Combine(_music, "Jump"));
        Select(window, "Caldonia", "Beware");
        Assert.Equal("TAGS OF 2 SONGS · 1 IN LIBRARY", window.FindControl<TextBlock>("TagsHeader")!.Text);
        Type(window, SongFields.Genre, "Jump blues");
        await window.SaveAsync();
        Assert.Equal("Saved 2 files.", Status(window));
        Assert.Equal(["Jump blues", "Jump blues"], new[] { known, other }.Select(GenreIn));
        Assert.Equal("Jump blues", _database.FindTrack(known)!.Genre);
        Assert.Null(_database.FindTrack(other));
        Assert.Equal(2, Chosen(window).Count);
        Assert.All(window.Songs, s => Assert.Equal(("Jump blues", false), (s.Genre, s.IsChanged)));

        window.ShowRename = rename =>
        {
            rename.FindControl<TextBox>("PatternBox")!.Text = "%title%";
            rename.ShowPlan();
            rename.Use();
            return Task.FromResult(rename.Result);
        };
        await window.RenameAsync();
        Assert.Equal("Renamed 2 files.", Status(window));
        Assert.Equal(["Beware.mp3", "Caldonia.mp3"], window.Songs.Select(s => s.FileName));
        Assert.Equal(["", "♪"], window.Songs.Select(s => s.Mark));
        Assert.Equal(2, Chosen(window).Count);
        Assert.Equal(Rating.Loved, _database.GetMarks(In(_music, "Jump/Caldonia.mp3")).Rating);
        await window.UndoAsync();
        Assert.Equal("Put back 2 files.", Status(window));
        Assert.True(File.Exists(known) && File.Exists(other));
        Assert.Equal(Rating.Loved, _database.GetMarks(known).Rating);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_change_not_saved_is_on_its_song_in_Files_and_in_Library()
    {
        var window = await WindowAsync();
        await window.OpenFolderAsync(Path.Combine(_music, "Jump"));
        Select(window, "Caldonia");
        Type(window, SongFields.Year, "1945");
        window.GoToLibrary();
        await window.Listed;
        Assert.Equal(("1945", true), (window.Songs[0].Year, window.Songs[0].IsChanged));
        window.Open(window.AllAlbums[0]);
        Assert.Equal("1945", window.Songs[0].Year);
        await window.SaveAsync();
        Assert.Equal("Saved 1 file.", Status(window));
        await window.GoToFilesAsync();
        Assert.Equal(("1945", false), (window.Songs[0].Year, window.Songs[0].IsChanged));
        window.Close();
    }

    [AvaloniaFact]
    public async Task While_GZJam_is_open_the_songs_it_doesn_t_have_are_saved_and_its_own_wait()
    {
        Download();
        _gzjamOpen = true;
        var window = await WindowAsync();
        window.Open(window.AllAlbums[0]);
        Type(window, SongFields.Year, "1946");
        await window.SaveAsync();
        Assert.StartsWith("Close GZJam to save", Status(window));

        await window.OpenFolderAsync(In(_downloads, "Atomic Basie"));
        Select(window, "Splanky", "Li'l Darlin'");
        Type(window, SongFields.Year, "1958");
        Assert.Equal("3 songs changed, not saved", window.FindControl<TextBlock>("PendingText")!.Text);
        await window.SaveAsync();
        Assert.Equal("Saved 2 files. 1 song in GZJam's library waits: close GZJam, then save again.", Status(window));
        Select(window, "Splanky");   // the first of the two
        Type(window, SongFields.Genre, "Swing");
        await window.SaveAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["Splanky"], Chosen(window).Select(s => s.Title));   // still the one selected
        Select(window, "Splanky", "Li'l Darlin'");
        using (var file = TagLib.File.Create(In(_downloads, "Atomic Basie/a.mp3")))
            Assert.Equal(1958u, file.Tag.Year);

        window.ShowRename = rename =>
        {
            rename.FindControl<TextBox>("PatternBox")!.Text = "%track% - %title%";
            rename.ShowPlan();
            rename.Use();
            return Task.FromResult(rename.Result);
        };
        await window.RenameAsync();
        Assert.Equal("Renamed 2 files.", Status(window));
        Assert.True(File.Exists(In(_downloads, "Atomic Basie/09 - Splanky.mp3")));
        await window.UndoAsync();
        Assert.True(File.Exists(In(_downloads, "Atomic Basie/a.mp3")));

        window.GoToLibrary();
        Assert.True(window.Songs[0].IsChanged);
        Assert.Equal("1946", window.Songs[0].Year);
        _gzjamOpen = false;
        window.Tick();
        await window.SaveAsync();
        Assert.Equal("Saved 1 file.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_songs_that_wait_for_GZJam_are_marked_and_a_line_above_says_so()
    {
        Mp3(_music, "Jump/02 - Beware.mp3", new(Title: "Beware", Artist: "Louis Jordan"));
        new LibraryScanner(_database).AddFiles([In(_music, "Jump/01 - Caldonia.mp3")]);
        var window = await WindowAsync(rescan: false);
        var waits = window.FindControl<DataGrid>("SongGrid")!.Columns.Single(c => (c.Header as string) == "Waits");
        var bar = window.FindControl<Border>("WaitBar")!;
        string? Said() => window.FindControl<TextBlock>("WaitText")!.Text;
        IEnumerable<string?> Waiting() => window.Songs.Where(s => s.Waits).Select(s => s.Title);
        await window.OpenFolderAsync(Path.Combine(_music, "Jump"));
        _gzjamOpen = true;
        window.Tick();
        Assert.False(bar.IsVisible);   // nothing changed, so nothing waits
        Select(window, "Caldonia", "Beware");
        Type(window, SongFields.Year, "1946");
        Assert.True(bar.IsVisible && waits.IsVisible);
        Assert.Equal(["Caldonia"], Waiting());
        Assert.Equal("GZJam is open, so 1 changed song in its library waits: close GZJam to save it. The others can be saved now.", Said());

        await window.SaveAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["Caldonia"], Waiting());
        Assert.Equal("GZJam is open, so 1 changed song in its library waits: close GZJam to save it.", Said());

        // Closing asks, and says what it's waiting for.
        string asked = "";
        window.Ask = (_, question, _) => { asked = question; return Task.FromResult(false); };
        window.Close();
        Assert.True(window.IsVisible);
        Assert.Equal("1 song changed in GZCrate isn't saved, and waits for GZJam to close. Close and forget the change?", asked);

        _gzjamOpen = false;
        window.Tick();
        Assert.False(bar.IsVisible || waits.IsVisible);
        Assert.Empty(Waiting());
        Assert.True(window.Songs.Single(s => s.Title == "Caldonia").IsChanged);   // nothing is written by itself
        await window.SaveAsync();
        Assert.Equal("Saved 1 file.", Status(window));
        window.Close();
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public async Task A_song_GZJam_found_since_it_was_listed_waits_too()
    {
        _gzjamOpen = true;
        var window = await WindowAsync();
        string late = Mp3(_music, "Jump/02 - Beware.mp3", new(Title: "Beware", Artist: "Louis Jordan"));
        await window.OpenFolderAsync(Path.Combine(_music, "Jump"));
        Select(window, "Beware");
        Type(window, SongFields.Year, "1946");
        new LibraryScanner(_database).AddFiles([late]);   // GZJam does, on its own
        await window.SaveAsync();
        Assert.StartsWith("Close GZJam to save", Status(window));
        Assert.True(window.Songs.Single(s => s.Title == "Beware").InLibrary);
        using (var file = TagLib.File.Create(late))
            Assert.Equal(0u, file.Tag.Year);
        window.ShowRename = _ => throw new InvalidOperationException("shown");
        window.Revert();
        await window.RenameAsync();
        Assert.StartsWith("Close GZJam to rename", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task With_no_library_yet_Files_works_and_makes_none()
    {
        Download();
        string none = Path.Combine(_folder, "none.db");
        var window = new MainWindow(LibraryStatus.Of(none), () => _gzjamOpen) { FoldersFile = Path.Combine(_folder, "folders.json") };
        window.Tree.Places = () => [new FilePlace("Downloads", _downloads, FilesKind.Place)];
        window.Tree.Sticks = () => [];
        window.Show();
        await window.AlbumsLoaded;
        Assert.False(window.FindControl<ToggleButton>("LibraryKey")!.IsEnabled);
        Assert.Contains("hasn't made its library", window.FindControl<TextBlock>("FolderHint")!.Text);
        await window.OpenFolderAsync(In(_downloads, "Atomic Basie"));
        Assert.False(window.FindControl<Border>("AddBar")!.IsVisible);   // there's no music folder to add them to
        Select(window, "Splanky");
        Type(window, SongFields.Genre, "Swing");
        await window.SaveAsync();
        Assert.Equal("Saved 1 file.", Status(window));
        Assert.Equal("Swing", GenreIn(In(_downloads, "Atomic Basie/a.mp3")));
        await window.UndoAsync();
        Assert.Null(GenreIn(In(_downloads, "Atomic Basie/a.mp3")));
        Assert.False(File.Exists(none));

        File.WriteAllText(none, "");   // GZJam made one meanwhile: whose songs these are isn't known any more
        Type(window, SongFields.Genre, "Swing");
        await window.SaveAsync();
        Assert.StartsWith("GZJam has a library now", Status(window));
        Assert.Null(GenreIn(In(_downloads, "Atomic Basie/a.mp3")));
        window.Revert();
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_file_GZJam_keeps_a_heart_for_isn_t_moved_under_it()
    {
        Download();
        string loose = In(_downloads, "loose.mp3");
        _database.SetRating([loose], Rating.Loved);
        _gzjamOpen = true;
        var window = await WindowAsync();
        await OpenAllAsync(window);
        Answer(window, move: true);
        await window.AddToMusicAsync();
        Assert.StartsWith("Close GZJam first: one of these songs is", Status(window));
        Assert.True(File.Exists(loose));

        _gzjamOpen = false;
        window.Tick();
        await window.AddToMusicAsync();
        Assert.StartsWith("Moved 3 songs", Status(window));
        Assert.Equal(Rating.Loved, _database.GetMarks(In(_music, "loose.mp3")).Rating);
        await window.UndoAsync();
        Assert.Equal(Rating.Loved, _database.GetMarks(loose).Rating);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Songs_move_into_the_music_with_their_picture_and_Undo_puts_them_back()
    {
        Download();
        var window = await WindowAsync();
        await OpenAllAsync(window);
        Select(window, "Splanky", "Li'l Darlin'");
        Assert.Equal("Add 2 songs to my music…", window.FindControl<Button>("AddButton")!.Content);
        Answer(window, pattern: "%albumartist%/%album%/%track% - %title%", look: add =>
        {
            Assert.True(add.FindControl<RadioButton>("MoveThem")!.IsChecked);   // from a drive that stays
            Assert.Equal("2 will be moved", add.FindControl<TextBlock>("SummaryText")!.Text);
        });
        await window.AddToMusicAsync();
        Assert.Equal($"Moved 2 songs into {_music}: they're in your library now.", Status(window));
        string album = In(_music, "Count Basie/The Atomic Mr. Basie");
        Assert.True(File.Exists(Path.Combine(album, "09 - Splanky.mp3")));
        Assert.True(File.Exists(Path.Combine(album, "folder.jpg")));
        Assert.False(Directory.Exists(In(_downloads, "Atomic Basie")));   // nothing left in it
        Assert.DoesNotContain("Atomic Basie", Lines(window));
        Assert.Equal("Splanky", _database.FindTrack(Path.Combine(album, "09 - Splanky.mp3"))!.Title);
        Assert.Equal(["Shout, Sister, Shout"], Titles(window));
        Assert.Equal("3", window.LibraryItems.Single(i => i.Name == "Songs").CountText);

        await window.UndoAsync();
        Assert.Equal("Put back 2 songs.", Status(window));
        Assert.True(File.Exists(In(_downloads, "Atomic Basie/a.mp3")));
        Assert.True(File.Exists(In(_downloads, "Atomic Basie/folder.jpg")));
        Assert.False(Directory.Exists(In(_music, "Count Basie")));
        Assert.Equal(1, _database.GetTrackCount());
        Assert.Equal(3, window.Songs.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Songs_are_copied_while_GZJam_is_open_and_its_library_is_left_to_it()
    {
        Download();
        _gzjamOpen = true;
        var window = await WindowAsync();
        await OpenAllAsync(window);
        Answer(window, move: false);
        await window.AddToMusicAsync();
        Assert.Equal($"Copied 3 songs into {_music}: GZJam shows them in a moment.", Status(window));
        Assert.True(File.Exists(In(_music, "Atomic Basie/a.mp3")));
        Assert.True(File.Exists(In(_downloads, "Atomic Basie/a.mp3")));
        Assert.Equal(1, _database.GetTrackCount());

        await window.UndoAsync();
        Assert.StartsWith("Close GZJam to undo", Status(window));
        _gzjamOpen = false;
        window.Tick();
        File.AppendAllText(In(_music, "loose.mp3"), "x");   // changed since: it's the DJ's now
        await window.UndoAsync();
        Assert.StartsWith("Took away 2 copies.", Status(window));
        Assert.True(File.Exists(In(_music, "loose.mp3")));
        Assert.False(Directory.Exists(In(_music, "Atomic Basie")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Adding_waits_for_changes_not_saved()
    {
        Download();
        var window = await WindowAsync();
        await OpenAllAsync(window);
        window.ShowAdd = _ => throw new InvalidOperationException("shown");
        Type(window, SongFields.Year, "1958");
        await window.AddToMusicAsync();
        Assert.StartsWith("Save or revert the changes first", Status(window));
        window.Revert();
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_pattern_s_folders_are_made_in_the_folder_listed_when_it_s_outside_the_music()
    {
        Download();
        var window = await WindowAsync();
        await OpenAllAsync(window);
        Select(window, "Splanky", "Li'l Darlin'");
        window.ShowRename = async rename =>
        {
            rename.FindControl<TextBox>("PatternBox")!.Text = "%artist%/%album%/%title%";
            rename.ShowPlan();
            await rename.Planned;
            rename.Use();
            return rename.Result;
        };
        await window.RenameAsync();
        Assert.True(File.Exists(In(_downloads, "Count Basie/The Atomic Mr. Basie/Splanky.mp3")));
        Assert.Contains("Count Basie", Lines(window));
        Assert.DoesNotContain("Atomic Basie", Lines(window));   // empty now, so it's gone
        await window.UndoAsync();
        Assert.True(File.Exists(In(_downloads, "Atomic Basie/a.mp3")));
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(1360, 820, "Light")]
    [InlineData(1360, 820, "Dark")]
    [InlineData(900, 520, "Dark")]
    public async Task Folders_and_songs_both_have_room(int width, int height, string theme)
    {
        Download();
        for (int n = 1; n <= 12; n++)
            Mp3(_downloads, $"Swing Vol {n}/01.mp3", new(Title: $"Song {n}", Artist: "Various", Album: $"Swing Vol {n}", Track: 1));
        string[] titles = ["Apollo Jump", "Savoy", "Mason Flyer", "Sweet Slumber", "Shipyard Social Function"];
        for (int n = 0; n < titles.Length; n++)
            Mp3(_music, $"Incoming/{titles[n]}.mp3", new(Title: titles[n], Artist: "Lucky Millinder", Album: n % 2 == 0 ? "Apollo Jump" : null, Genre: "Swing"));
        Mp3(_music, "Incoming/track05.mp3", new());
        Directory.CreateDirectory(In(_music, "Incoming/Ella live/1957"));
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var window = await WindowAsync(rescan: false);
        new LibraryScanner(_database).AddFiles([In(_music, "Incoming/Apollo Jump.mp3"), In(_music, "Incoming/Mason Flyer.mp3"), In(_music, "Incoming/Shipyard Social Function.mp3")]);
        _gzjamOpen = true;
        window.Tree.Places = () => [new FilePlace("Downloads", _downloads, FilesKind.Place), new FilePlace("Windows (C:)", _folder, FilesKind.Drive)];
        window.Tree.Sticks = () => [new FilePlace("SANDISK (F:)", _music + "2", FilesKind.Stick)];
        (window.Width, window.Height) = (width, height);
        await window.OpenFolderAsync(_downloads);
        await window.Tree.Looked;
        Shot(window, $"files-outside-{width}-{theme}");
        await window.OpenFolderAsync(Path.Combine(_music, "Incoming"));
        await window.Tree.Looked;
        Select(window, "Apollo Jump", "Savoy");
        Type(window, SongFields.Genre, "Jump blues");
        window.UpdateLayout();
        double folders = window.FindControl<ListBox>("FolderList")!.Bounds.Height, songs = window.FindControl<DataGrid>("SongGrid")!.Bounds.Height;
        double path = window.FindControl<TextBlock>("FolderText")!.Bounds.Width;
        var keys = new[] { "BelowKey", "OpenFolderButton" }.Select(k => window.FindControl<Button>(k)!).Select(k => (k.Name, k.Bounds.Width, k.DesiredSize.Width)).ToList();
        Shot(window, $"files-{width}-{theme}");
        var add = new AddWindow(window.Songs, _downloads, null, false, _database.GetRoots(), Path.Combine(_folder, "add.json"));
        add.Show();
        await add.Planned;
        Shot(add, $"folders-add-{theme}");
        add.Close();
        window.Revert();
        window.Close();
        Assert.True(folders >= 200, $"folders {folders}");
        Assert.True(songs >= 200, $"songs {songs}");
        Assert.True(path >= 60, $"path {path}");
        double room = 292 - 18;
        Assert.True(keys.Sum(k => k.Item3) <= room * 0.95, string.Join(", ", keys));
    }

    // ───────────── The tree ─────────────

    [AvaloniaFact]
    public async Task The_arrow_opens_a_folder_without_choosing_it_and_so_do_the_arrow_keys()
    {
        Download();
        var window = await WindowAsync();
        await window.OpenFolderAsync(_music);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var list = window.FindControl<ListBox>("FolderList")!;
        var line = list.ContainerFromIndex(Lines(window).IndexOf("Downloads"))!;
        var arrow = line.TranslatePoint(new Point(15, line.Bounds.Height / 2), window)!.Value;
        window.MouseDown(arrow, MouseButton.Left);
        window.MouseUp(arrow, MouseButton.Left);
        await UntilAsync(() => Lines(window).Contains("Atomic Basie"));
        Assert.Equal(_music, window.FolderOpen);   // still

        var name = line.TranslatePoint(new Point(70, line.Bounds.Height / 2), window)!.Value;
        window.MouseDown(name, MouseButton.Left);
        window.MouseUp(name, MouseButton.Left);
        await window.Listed;
        Assert.Equal(_downloads, window.FolderOpen);
        Assert.Equal(["Shout, Sister, Shout"], Titles(window));
        window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);   // open already: into it
        await window.Listed;
        Assert.Equal(In(_downloads, "Atomic Basie"), window.FolderOpen);
        window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        await window.Listed;
        Assert.Equal(_downloads, window.FolderOpen);
        await UntilAsync(() => !Lines(window).Contains("Atomic Basie"));
        window.Close();
    }

    /// <summary>#413 in GZJam: opening a folder by its arrow moved the tree to the folder chosen, away from the one opened.</summary>
    [AvaloniaFact]
    public async Task Opening_a_folder_by_its_arrow_keeps_the_tree_where_it_was()
    {
        for (int n = 0; n < 60; n++)
            Directory.CreateDirectory(In(_downloads, $"Folder {n:00}/In it"));
        var window = await WindowAsync();
        await window.OpenFolderAsync(In(_downloads, "Folder 50"));
        await window.Tree.Looked;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var list = window.FindControl<ListBox>("FolderList")!;
        Assert.True(list.Scroll!.Offset.Y > 0);   // it went to the folder asked for
        foreach (string name in (string[])["Folder 03", "Folder 03", "Folder 05"])   // opened, closed, and another
        {
            list.Scroll!.Offset = default;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            int count = Lines(window).Count;
            var line = list.ContainerFromIndex(Lines(window).IndexOf(name))!;
            var arrow = line.TranslatePoint(new Point(35, line.Bounds.Height / 2), window)!.Value;
            window.MouseDown(arrow, MouseButton.Left);
            window.MouseUp(arrow, MouseButton.Left);
            await UntilAsync(() => Lines(window).Count != count);
            await window.Tree.Looked;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal(0, list.Scroll!.Offset.Y);
            Assert.Equal(In(_downloads, "Folder 50"), (list.SelectedItem as FilesItem)?.Path);   // still chosen
        }
        window.Close();
    }

    private static async Task UntilAsync(Func<bool> done)
    {
        for (int i = 0; i < 200 && !done(); i++)
        {
            await Task.Delay(20, Token);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(done());
    }

    private async Task<FilesTree> TreeAsync()
    {
        var tree = new FilesTree { Places = () => [new FilePlace("Downloads", _downloads, FilesKind.Place)], Sticks = () => _sticks };
        await tree.LoadAsync([_music]);
        return tree;
    }

    private List<FilePlace> _sticks = [];

    private static List<string> Names(FilesTree tree) => tree.Items.Select(i => new string('.', i.Depth) + i.Name).ToList();

    [AvaloniaFact]
    public async Task Folders_open_and_close_and_what_s_open_stays_open_when_they_re_read_again()
    {
        Directory.CreateDirectory(In(_downloads, "A/A1/A2"));
        Directory.CreateDirectory(In(_downloads, "B"));
        var tree = await TreeAsync();
        Assert.Equal(["MUSIC FOLDERS", _music, "THIS COMPUTER", "Downloads"], Names(tree));
        var a1 = await tree.ShowAsync(In(_downloads, "A/A1"));
        Assert.Equal("A1", a1.Name);
        Assert.Equal(["Downloads", ".A", "..A1", ".B"], Names(tree)[3..]);
        await tree.OpenAsync(a1);
        await tree.Looked;
        Assert.Equal(["Downloads", ".A", "..A1", "...A2", ".B"], Names(tree)[3..]);
        Assert.False(tree.Items.Single(i => i.Name == "A2").CanOpen);   // nothing in it

        Directory.CreateDirectory(In(_downloads, "Another"));
        Directory.Delete(In(_downloads, "B"));
        await tree.RefreshAsync();
        Assert.Equal(["Downloads", ".A", "..A1", "...A2", ".Another"], Names(tree)[3..]);
        Assert.Contains(a1, tree.Items);
        tree.Close(tree.Items.Single(i => i.Name == "A"));
        Assert.Equal(["Downloads", ".A", ".Another"], Names(tree)[3..]);
    }

    [AvaloniaFact]
    public async Task A_stick_comes_and_goes_and_a_folder_from_elsewhere_gets_its_own_line()
    {
        string stick = Directory.CreateDirectory(Path.Combine(_folder, "Stick", "Swing")).Parent!.FullName, elsewhere = Directory.CreateDirectory(Path.Combine(_folder, "Share")).FullName;
        var tree = await TreeAsync();
        await tree.ShowAsync(In(_downloads, ""));
        _sticks = [new FilePlace("SANDISK (F:)", stick, FilesKind.Stick)];
        Assert.Equal([stick], await tree.CheckSticksAsync());
        Assert.Empty(await tree.CheckSticksAsync());
        await tree.ShowAsync(Path.Combine(stick, "Swing"));
        Assert.Equal(["Downloads", "SANDISK (F:)", ".Swing"], Names(tree)[3..]);
        _sticks = [];
        Assert.Equal([stick], await tree.CheckSticksAsync());
        Assert.Equal(["Downloads"], Names(tree)[3..]);
        Assert.Equal("Share", (await tree.ShowAsync(elsewhere)).Name);
        Assert.Equal(["Downloads", "Share"], Names(tree)[3..]);

        string hidden = Directory.CreateDirectory(In(_downloads, ".kept/Songs")).FullName;
        Assert.Equal(hidden, (await tree.ShowAsync(hidden)).Path);   // not listed by itself, but asked for
    }

    [AvaloniaFact]
    public async Task A_stick_pulled_out_empties_its_folder_and_put_back_lists_it_again()
    {
        string stick = Path.Combine(_folder, "Stick");
        Mp3(stick, "Swing/01.mp3", new(Title: "Jumpin' at the Woodside", Artist: "Count Basie"));
        _sticks = [new FilePlace("SANDISK (F:)", stick, FilesKind.Stick)];
        var window = await WindowAsync();
        window.Tree.Sticks = () => _sticks;
        await window.OpenFolderAsync(Path.Combine(stick, "Swing"));
        Assert.Single(window.Songs);
        Directory.Move(stick, stick + " (out)");
        var there = _sticks;
        _sticks = [];
        await window.CheckSticksAsync();
        Assert.Empty(window.Songs);
        Assert.Equal("It isn't there now", Found(window));
        Directory.Move(stick + " (out)", stick);
        _sticks = there;
        await window.CheckSticksAsync();
        Assert.Single(window.Songs);
        window.Close();
    }

    [Fact]
    public void A_folder_s_songs_are_the_library_s_however_its_path_is_typed()
    {
        var root = new LibraryRoot(1, _music);
        Assert.Equal(In(_music, "Jump/a.mp3"), FolderSongs.AsLibraryHas(In(_music, "Jump/a.mp3"), [root]));
        string shouted = _music.ToUpperInvariant() + In(_music, "Jump/a.mp3")[_music.Length..];
        Assert.Equal(OperatingSystem.IsLinux() ? shouted : In(_music, "Jump/a.mp3"), FolderSongs.AsLibraryHas(shouted, [root]));
    }

    private static void Shot(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    // ───────────── The plan and the files ─────────────

    [Fact]
    public void The_plan_keeps_names_and_folders_never_two_on_one_path_and_skips_what_s_there()
    {
        string one = Mp3(_downloads, "One/01.mp3", new(Title: "A")), two = Mp3(_downloads, "Two/01.mp3", new(Title: "Another", Artist: "Someone")), loose = Mp3(_downloads, "x.mp3", new(Title: "X"));
        Directory.CreateDirectory(Path.Combine(_music, "One"));
        File.Copy(one, In(_music, "One/01.mp3"));
        File.WriteAllText(In(_music, "Two"), "a file, not a folder");
        var plan = AddToMusic.Plan(SongsIn(one, two, loose), _downloads, _music, pattern: null, album: "Downloads");
        Assert.Equal(["There already", In("Two", "01.mp3"), In("Downloads", "x.mp3")], plan.Select(s => s.Shown));
        Assert.Equal([false, true, true], plan.Select(s => s.Adds));

        File.AppendAllText(one, "longer");   // the same name, another file
        plan = AddToMusic.Plan(SongsIn(one), _downloads, _music, pattern: null);
        Assert.Equal(In("One", "01 (2).mp3"), Assert.Single(plan).Shown);
    }

    [Fact]
    public void What_can_t_be_added_stays_whole_and_the_rest_goes()
    {
        string one = Mp3(_downloads, "One/01.mp3", new(Title: "A")), two = Mp3(_downloads, "Two/01.mp3", new(Title: "B"));
        var plan = AddToMusic.Plan(SongsIn(one, two), _downloads, _music, pattern: null);
        File.WriteAllText(In(_music, "One"), "a file where the folder would be");   // since the plan was shown
        var add = AddToMusic.Run(_database, plan, _downloads, new HashSet<string>(), move: true, () => false, stop: Token);
        Assert.Equal([two], add.Done.Select(d => d.From));
        Assert.Equal(one, Assert.Single(add.NotAdded).Path);
        Assert.True(File.Exists(one));
        Assert.Empty(Directory.GetFiles(_music, "*.partial", SearchOption.AllDirectories));
    }

    [Fact]
    public void Nothing_is_written_over_even_if_it_came_after_the_plan()
    {
        string one = Mp3(_downloads, "One/01.mp3", new(Title: "A"));
        var plan = AddToMusic.Plan(SongsIn(one), _downloads, _music, pattern: null);
        Directory.CreateDirectory(Path.Combine(_music, "One"));
        File.WriteAllText(In(_music, "One/01.mp3"), "mine");
        foreach (bool move in (bool[])[true, false])
        {
            var add = AddToMusic.Run(_database, plan, _downloads, new HashSet<string>(), move, () => false, stop: Token);
            Assert.Equal("a file has that name now", Assert.Single(add.NotAdded).Why);
            Assert.Equal("mine", File.ReadAllText(In(_music, "One/01.mp3")));
            Assert.True(File.Exists(one));
        }
        Assert.Single(Directory.GetFiles(Path.Combine(_music, "One")));
    }
}
