using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GZJam.Library;
using GZJam.Testing;
using GZJam.UI;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// Moving songs and folders (#564): dragged onto a folder in Files, or with Move to… from any list;
/// the question first, the library following, covers going along, and Undo. And folders made and renamed.
/// </summary>
public sealed class MoveTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-move-").FullName;
    private readonly string _music, _downloads;
    private readonly LibraryDatabase _database;
    private readonly List<MoveQuestion> _asked = [];
    private MoveAnswer _answer = new(true, false);
    private bool _gzjamOpen;

    public MoveTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _music = Directory.CreateDirectory(Path.Combine(_folder, "Music")).FullName;
        _downloads = Directory.CreateDirectory(Path.Combine(_folder, "Downloads")).FullName;
        _database.AddRoot(_music);
        Song(_music, "Incoming/apollo.mp3", "Apollo Jump");
        Song(_music, "Incoming/mason.mp3", "Mason Flyer");
        Song(_music, "Incoming/savoy.mp3", "Savoy");
        File.WriteAllText(In(_music, "Incoming/savoy.lrc"), "[00:01]Savoy");
        Song(_music, "Lindy/Slow/lover.mp3", "Lover Man");
        Song(_music, "Big bands/Basie/01.mp3", "Splanky", "Atomic Basie");
        Song(_music, "Big bands/Basie/02.mp3", "Li'l Darlin'", "Atomic Basie");
        File.WriteAllBytes(In(_music, "Big bands/Basie/folder.jpg"), [1, 2, 3]);
        Song(_music, "Big bands/Basie/Live/01.mp3", "Corner Pocket", "Live");
        Directory.CreateDirectory(In(_music, "West Coast"));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string In(string folder, string relative) => Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));

    private string Music(string relative) => In(_music, relative);

    private static string Song(string folder, string relative, string title, string? album = null)
    {
        string path = In(folder, relative);
        TestMp3.Write(path, new(Title: title, Artist: "Lucky Millinder", Album: album));
        return path;
    }

    private async Task<MainWindow> WindowAsync(bool rescan = true)
    {
        if (rescan)
            new LibraryScanner(_database).Scan(_database.GetRoots()[0], cancellationToken: Token);
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => _gzjamOpen)
        {
            FoldersFile = Path.Combine(_folder, "folders.json"),
            MoveSettingsFile = Path.Combine(_folder, "move.json"),
            SettingsFile = Path.Combine(_folder, "settings.json"),
            AskMove = question =>
            {
                _asked.Add(question);
                return Task.FromResult(_answer);
            },
            ShowMoveTo = _ => throw new InvalidOperationException("Move to shown"),
            AskName = _ => throw new InvalidOperationException("a name asked"),
        };
        window.Tree.Places = () => [new FilePlace("Downloads", _downloads, FilesKind.Place)];
        window.Tree.Sticks = () => [];
        window.Show();
        await window.AlbumsLoaded;
        return window;
    }

    private async Task<MainWindow> FilesAsync(string relative = "Incoming")
    {
        var window = await WindowAsync();
        await window.OpenFolderAsync(Music(relative));
        await window.Tree.Looked;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return window;
    }

    private static T Part<T>(Control window, string name) where T : Control => window.FindControl<T>(name)!;

    private static void Select(MainWindow window, params string[] titles)
    {
        Dispatcher.UIThread.RunJobs();
        var grid = Part<DataGrid>(window, "SongGrid");
        grid.SelectedItems.Clear();
        foreach (var row in window.Songs.Where(r => titles.Contains(r.Title)))
            grid.SelectedItems.Add(row);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Type(TextBox box, string text)
    {
        box.Text = text;
        Dispatcher.UIThread.RunJobs();
    }

    private static List<string?> Chosen(MainWindow window) => Part<DataGrid>(window, "SongGrid").SelectedItems.OfType<SongRow>().Select(r => r.Title).ToList();

    private static List<string?> Titles(MainWindow window) => window.Songs.Select(s => s.Title).Order(StringComparer.Ordinal).ToList();

    private static List<string> Lines(MainWindow window) => window.Tree.Items.Select(i => new string('.', i.Depth) + i.Name).ToList();

    private static FilesItem Line(MainWindow window, string name) => window.Tree.Items.Single(i => i.Name == name);

    private static string Status(MainWindow window) => Part<TextBlock>(window, "StatusText").Text ?? "";

    private static Point At(MainWindow window, Control control, double x) => control.TranslatePoint(new Point(x, control.Bounds.Height / 2), window)!.Value;

    private static Point FolderAt(MainWindow window, string name)
    {
        window.UpdateLayout();
        var list = Part<ListBox>(window, "FolderList");
        return At(window, list.ContainerFromItem(Line(window, name))!, 90);
    }

    private static Point SongAt(MainWindow window, string title) =>
        At(window, Part<DataGrid>(window, "SongGrid").GetVisualDescendants().OfType<DataGridRow>().Single(r => r.IsVisible && r.DataContext is SongRow s && s.Title == title), 180);

    private static void Drag(MainWindow window, Point from, Point to, bool drop = true)
    {
        window.MouseDown(from, MouseButton.Left);
        for (int i = 1; i <= 6; i++)
        {
            window.MouseMove(from + (to - from) * (i / 6.0), RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();
        }
        if (drop)
            window.MouseUp(to, MouseButton.Left);
    }

    private static string? Tag(MainWindow window) => OverlayLayer.GetOverlayLayer(window)!.Children.OfType<Border>().SingleOrDefault(b => b.Classes.Contains("drag-tag")) is { } tag
        ? string.Join(" | ", tag.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text)) : null;

    private static List<string?> Outlined(MainWindow window) => Part<ListBox>(window, "FolderList").GetRealizedContainers().Where(c => c.Classes.Contains("drop")).Select(c => (c.DataContext as FilesItem)?.Name).ToList();

    private static async Task UntilAsync(Func<bool> done)
    {
        for (int i = 0; i < 300 && !done(); i++)
        {
            await Task.Delay(20, Token);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(done());
    }

    // ───────────── Dragged in Files ─────────────

    [AvaloniaFact]
    public async Task Songs_dragged_onto_a_folder_move_there_with_their_hearts_and_lyrics_and_Undo_puts_them_back()
    {
        var window = await FilesAsync();
        await window.Tree.OpenAsync(Line(window, "Lindy"));
        var savoy = _database.FindTrack(Music("Incoming/savoy.mp3"))!;
        _database.SetRating([savoy.Path], Rating.Loved);
        Select(window, "Mason Flyer", "Savoy");

        Drag(window, SongAt(window, "Savoy"), FolderAt(window, "Slow"), drop: false);
        Assert.Equal("2 songs → Lindy › Slow", Tag(window));
        Assert.Equal(["Slow"], Outlined(window));
        window.MouseMove(FolderAt(window, "Incoming"), RawInputModifiers.LeftMouseButton);
        Assert.Equal("2 songs | They're in there already.", Tag(window));
        Assert.Empty(Outlined(window));
        window.MouseMove(FolderAt(window, "Slow"), RawInputModifiers.LeftMouseButton);
        window.MouseUp(FolderAt(window, "Slow"), MouseButton.Left);
        Assert.Null(Tag(window));
        Assert.Empty(Outlined(window));
        await window.Working;

        var asked = Assert.Single(_asked);
        Assert.Equal("Move 2 songs to Lindy › Slow?", asked.Title);
        Assert.Equal($"From {Music("Incoming")}\nHearts, cues, plays and playlists go with them.", asked.Detail);
        Assert.Equal("", asked.Warning);
        Assert.True(asked.CanSkip);
        Assert.Equal("Moved 2 songs to Lindy › Slow. 1 lyrics or cue file went along.", Status(window));
        Assert.True(File.Exists(Music("Lindy/Slow/savoy.lrc")));
        var now = _database.FindTrack(Music("Lindy/Slow/savoy.mp3"))!;
        Assert.Equal((savoy.Id, Rating.Loved), (now.Id, now.Rating));
        Assert.Equal(["Apollo Jump"], Titles(window));
        Assert.Equal(Music("Incoming"), window.FolderOpen);

        await window.UndoAsync();
        Assert.Equal("Put back 2 files.", Status(window));
        Assert.Equal(["Apollo Jump", "Mason Flyer", "Savoy"], Titles(window));
        Assert.True(File.Exists(Music("Incoming/savoy.lrc")));
        Assert.Equal(Rating.Loved, _database.FindTrack(Music("Incoming/savoy.mp3"))!.Rating);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_song_not_selected_is_dragged_alone_and_a_click_among_several_leaves_one()
    {
        var window = await FilesAsync();
        Select(window, "Mason Flyer", "Savoy");
        Drag(window, SongAt(window, "Apollo Jump"), FolderAt(window, "West Coast"), drop: false);
        Assert.Equal("“Apollo Jump” → West Coast", Tag(window));
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.False(window.IsDragging);
        window.MouseUp(FolderAt(window, "West Coast"), MouseButton.Left);
        await window.Working;
        Assert.Empty(_asked);
        Assert.True(File.Exists(Music("Incoming/apollo.mp3")));

        Select(window, "Mason Flyer", "Savoy");
        window.MouseDown(SongAt(window, "Savoy"), MouseButton.Left);
        Assert.Equal(2, Chosen(window).Count);
        window.MouseUp(SongAt(window, "Savoy"), MouseButton.Left);
        Assert.Equal(["Savoy"], Chosen(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task No_leaves_everything_and_Dont_ask_again_holds_until_the_View_menu_says_so()
    {
        var window = await FilesAsync();
        _answer = default;
        await window.MoveSongsAsync([window.Songs.Single(s => s.Title == "Savoy")], Music("West Coast"));
        Assert.True(File.Exists(Music("Incoming/savoy.mp3")));

        _answer = new(true, true);
        await window.MoveSongsAsync([window.Songs.Single(s => s.Title == "Savoy")], Music("West Coast"));
        await window.MoveSongsAsync([window.Songs.Single(s => s.Title == "Mason Flyer")], Music("West Coast"));
        Assert.Equal(2, _asked.Count);   // not the last one
        Assert.True(File.Exists(Music("West Coast/mason.mp3")));
        window.Close();

        window = await FilesAsync();
        var ask = Part<MenuItem>(window, "AskMoveMenu");
        Assert.False(ask.IsChecked);   // kept
        // Out of the music, it's asked all the same.
        await window.MoveSongsAsync([window.Songs.Single(s => s.Title == "Apollo Jump")], _downloads);
        Assert.Equal(3, _asked.Count);
        Assert.False(_asked[^1].CanSkip);
        ask.IsChecked = true;
        ask.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await window.OpenFolderAsync(Music("West Coast"));
        await window.MoveSongsAsync([window.Songs[0]], Music("Lindy"));
        Assert.Equal(4, _asked.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_folder_listed_stays_when_its_last_song_goes()
    {
        var window = await FilesAsync();
        await window.MoveSongsAsync(window.Songs, Music("West Coast"));
        Assert.True(Directory.Exists(Music("Incoming")));
        Assert.Equal(Music("Incoming"), window.FolderOpen);
        Assert.Empty(window.Songs);
        await window.UndoAsync();
        Assert.Equal(3, window.Songs.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_name_that_s_taken_gets_a_number_and_that_s_always_asked()
    {
        Song(_music, "West Coast/savoy.mp3", "Another Savoy");
        var window = await FilesAsync();
        _answer = new(true, true);
        await window.MoveSongsAsync([window.Songs.Single(s => s.Title == "Apollo Jump")], Music("West Coast"));
        await window.MoveSongsAsync([window.Songs.Single(s => s.Title == "Savoy")], Music("West Coast"));
        Assert.Equal("1 song has a name that's taken there, and gets a (2).", _asked[^1].Warning);
        Assert.False(_asked[^1].CanSkip);
        Assert.Equal("Savoy", _database.FindTrack(Music("West Coast/savoy (2).mp3"))!.Title);
        Assert.Equal("Another Savoy", _database.FindTrack(Music("West Coast/savoy.mp3"))!.Title);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Changes_not_saved_go_with_the_song()
    {
        var window = await FilesAsync();
        Select(window, "Savoy");
        window.Fields.Single(f => f.Field == SongFields.Genre).Text = "Swing";
        await window.MoveSongsAsync([window.Songs.Single(s => s.Title == "Savoy")], Music("West Coast"));
        await window.OpenFolderAsync(Music("West Coast"));
        var savoy = Assert.Single(window.Songs);
        Assert.True(savoy.IsChanged);
        Assert.Equal("Swing", savoy.Genre);
        await window.SaveAsync();
        using (var file = TagLib.File.Create(Music("West Coast/savoy.mp3")))
            Assert.Equal("Swing", file.Tag.FirstGenre);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Out_of_the_music_songs_leave_the_library_and_back_in_they_join_it_with_their_hearts()
    {
        var window = await FilesAsync();
        _database.SetRating([Music("Incoming/savoy.mp3")], Rating.Loved);
        int songs = _database.GetTrackCount();
        await window.MoveSongsAsync([window.Songs.Single(s => s.Title == "Savoy")], _downloads);
        Assert.Equal("That's outside your music folders, so 1 song leaves GZJam's library.", _asked[^1].Warning);
        Assert.Equal(songs - 1, _database.GetTrackCount());
        await window.OpenFolderAsync(_downloads);
        Assert.False(Assert.Single(window.Songs).InLibrary);

        await window.MoveSongsAsync(window.Songs, Music("West Coast"));
        Assert.Contains("It joins GZJam's library.", _asked[^1].Detail);
        Assert.Equal(Rating.Loved, _database.FindTrack(Music("West Coast/savoy.mp3"))!.Rating);
        await window.UndoAsync();
        Assert.Equal(songs - 1, _database.GetTrackCount());
        Assert.True(File.Exists(In(_downloads, "savoy.mp3")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task While_GZJam_is_open_nothing_in_the_music_moves_and_songs_elsewhere_do()
    {
        Song(_downloads, "loose.mp3", "Loose");
        Directory.CreateDirectory(In(_downloads, "Later"));
        var window = await FilesAsync();
        _gzjamOpen = true;
        window.Tick();
        await window.MoveSongsAsync(window.Songs, Music("West Coast"));
        Assert.StartsWith("Close GZJam to move songs", Status(window));
        await window.MoveFolderAsync(Music("Big bands/Basie"), Music("Lindy"));
        Assert.StartsWith("Close GZJam to move", Status(window));
        await window.OpenFolderAsync(_downloads);
        await window.MoveSongsAsync(window.Songs, Music("West Coast"));
        Assert.StartsWith("Close GZJam to move songs", Status(window));
        Assert.Empty(_asked);
        await window.MoveSongsAsync(window.Songs, In(_downloads, "Later"));
        Assert.True(File.Exists(In(_downloads, "Later/loose.mp3")));
        await window.UndoAsync();
        Assert.True(File.Exists(In(_downloads, "loose.mp3")));
        window.Close();
    }

    // ───────────── Folders ─────────────

    [AvaloniaFact]
    public async Task A_folder_dragged_onto_another_moves_with_everything_in_it_and_Undo_puts_it_back()
    {
        var window = await FilesAsync("Big bands/Basie/Live");
        int id = _database.GetTrackCount();
        long live = _database.FindTrack(Music("Big bands/Basie/Live/01.mp3"))!.Id;
        Drag(window, FolderAt(window, "Basie"), FolderAt(window, "West Coast"));
        await window.Working;
        var asked = Assert.Single(_asked);
        Assert.Equal("Move the folder Basie into West Coast?", asked.Title);
        Assert.Equal("3 songs in 2 folders, with their covers and other files.\nHearts, cues, plays and playlists go with them.", asked.Detail);
        Assert.True(asked.CanSkip);
        Assert.Equal("Moved the folder Basie into West Coast: 3 songs.", Status(window));
        Assert.True(File.Exists(Music("West Coast/Basie/folder.jpg")));
        Assert.False(Directory.Exists(Music("Big bands/Basie")));
        Assert.Equal(live, _database.FindTrack(Music("West Coast/Basie/Live/01.mp3"))!.Id);
        Assert.Equal(id, _database.GetTrackCount());
        Assert.Equal(Music("West Coast/Basie"), window.FolderOpen);   // the folder pressed was listed, and is followed
        Assert.Equal("Basie", ((FilesItem)Part<ListBox>(window, "FolderList").SelectedItem!).Name);
        Assert.Equal(["Li'l Darlin'", "Splanky"], Titles(window));

        await window.UndoAsync();
        Assert.Equal("Put back the folder Basie.", Status(window));
        Assert.Equal(live, _database.FindTrack(Music("Big bands/Basie/Live/01.mp3"))!.Id);
        Assert.Equal(Music("Big bands/Basie"), window.FolderOpen);
        Assert.False(Directory.Exists(Music("West Coast/Basie")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_folder_that_s_there_already_becomes_one_with_it_and_Undo_takes_them_apart()
    {
        Song(_music, "Lindy/Basie/01.mp3", "Jumpin' at the Woodside", "Best of");
        var window = await FilesAsync("Big bands/Basie");
        await window.MoveFolderAsync(Music("Big bands/Basie"), Music("Lindy"));
        Assert.Equal("Lindy has a Basie already: the two become one. 1 song has a name that's taken there, and gets a (2).", Assert.Single(_asked).Warning);
        Assert.Equal("Jumpin' at the Woodside", _database.FindTrack(Music("Lindy/Basie/01.mp3"))!.Title);
        Assert.Equal("Splanky", _database.FindTrack(Music("Lindy/Basie/01 (2).mp3"))!.Title);
        Assert.Equal("Corner Pocket", _database.FindTrack(Music("Lindy/Basie/Live/01.mp3"))!.Title);
        Assert.False(Directory.Exists(Music("Big bands/Basie")));
        Assert.Equal(Music("Lindy/Basie"), window.FolderOpen);
        Assert.Equal(3, window.Songs.Count);

        await window.UndoAsync();
        Assert.Equal(["01.mp3"], Directory.EnumerateFileSystemEntries(Music("Lindy/Basie")).Select(Path.GetFileName));
        Assert.Equal("Splanky", _database.FindTrack(Music("Big bands/Basie/01.mp3"))!.Title);
        Assert.True(File.Exists(Music("Big bands/Basie/folder.jpg")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_folder_with_a_file_in_use_stays_and_an_Undo_that_couldn_t_can_be_tried_again()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps a folder where it is for a file open in it.");
        var window = await FilesAsync();
        using (File.Open(Music("Big bands/Basie/folder.jpg"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await window.MoveFolderAsync(Music("Big bands/Basie"), Music("Lindy"));
            Assert.StartsWith("The folder stayed where it was. 1 couldn't be: Basie (it can't be moved, or a program has a file in it open)", Status(window));
        }
        Assert.NotNull(_database.FindTrack(Music("Big bands/Basie/01.mp3")));
        await window.MoveFolderAsync(Music("Big bands/Basie"), Music("Lindy"));
        using (File.Open(Music("Lindy/Basie/folder.jpg"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await window.UndoAsync();
            Assert.StartsWith("The folder Basie stayed where it is", Status(window));
            Assert.NotNull(_database.FindTrack(Music("Lindy/Basie/01.mp3")));
        }
        await window.UndoAsync();
        Assert.Equal("Put back the folder Basie.", Status(window));
        Assert.NotNull(_database.FindTrack(Music("Big bands/Basie/01.mp3")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_folder_with_no_songs_moves_too()
    {
        Directory.CreateDirectory(Music("West Coast/Later"));
        var window = await FilesAsync("West Coast/Later");
        await window.MoveFolderAsync(Music("West Coast/Later"), Music("Lindy"));
        Assert.Equal("There's nothing in it.", Assert.Single(_asked).Detail);
        Assert.True(Directory.Exists(Music("Lindy/Later")));
        Assert.Equal(Music("Lindy/Later"), window.FolderOpen);
        Assert.Contains("..Later", Lines(window));
        await window.UndoAsync();
        Assert.True(Directory.Exists(Music("West Coast/Later")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Folders_that_must_stay_say_why()
    {
        string servers = Directory.CreateDirectory(Music("From the server")).FullName;
        File.WriteAllText(Path.Combine(_folder, "settings.json"), System.Text.Json.JsonSerializer.Serialize(new { ServerDownloadsFolder = servers }));
        var window = await FilesAsync();
        await window.MoveFolderAsync(_music, _downloads);
        Assert.StartsWith("It's one of your music folders", Status(window));
        await window.MoveFolderAsync(_folder, _downloads);
        Assert.StartsWith("One of your music folders is in it", Status(window));
        await window.MoveFolderAsync(Music("Lindy"), Music("Lindy/Slow"));
        Assert.Equal("A folder can't go into itself.", Status(window));
        await window.MoveFolderAsync(Music("Lindy/Slow"), Music("Lindy"));
        Assert.Equal("It's in there already.", Status(window));
        await window.MoveFolderAsync(Music("Lindy"), servers);
        Assert.StartsWith("GZJam keeps the songs from your server there", Status(window));
        await window.MoveFolderAsync(servers, Music("Lindy"));
        Assert.StartsWith("GZJam keeps the songs from your server there", Status(window));
        await window.MoveSongsAsync(window.Songs, servers);
        Assert.StartsWith("GZJam keeps the songs from your server there", Status(window));
        Assert.Empty(_asked);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_folder_is_renamed_and_the_library_follows()
    {
        var window = await FilesAsync("Big bands/Basie");
        window.AskName = _ => Task.FromResult<string?>("Count Basie");
        await window.RenameFolderAsync(Line(window, "Basie"));
        Assert.Equal("Renamed the folder Basie to Count Basie.", Status(window));
        Assert.Equal("Splanky", _database.FindTrack(Music("Big bands/Count Basie/01.mp3"))!.Title);
        Assert.Equal(Music("Big bands/Count Basie"), window.FolderOpen);
        Assert.Contains("..Count Basie", Lines(window));

        window.AskName = _ => Task.FromResult<string?>("COUNT Basie");   // only its capitals
        await window.RenameFolderAsync(Line(window, "Count Basie"));
        Assert.Equal(["COUNT Basie"], Directory.EnumerateDirectories(Music("Big bands")).Select(Path.GetFileName));
        Assert.Contains("..COUNT Basie", Lines(window));
        Assert.NotNull(_database.FindTrack(Music("Big bands/COUNT Basie/01.mp3")));
        await window.UndoAsync();
        Assert.Equal(["Count Basie"], Directory.EnumerateDirectories(Music("Big bands")).Select(Path.GetFileName));

        await window.RenameFolderAsync(window.Tree.Items.First(i => i.Kind == FilesItemKind.Music));
        Assert.StartsWith("It's one of your music folders", Status(window));
        Assert.Empty(_asked);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_new_folder_shows_in_the_tree_and_the_one_listed_stays_listed()
    {
        var window = await FilesAsync("West Coast");
        window.AskName = _ => Task.FromResult<string?>("Blues");
        await window.NewFolderAsync(Line(window, "West Coast"));
        Assert.True(Directory.Exists(Music("West Coast/Blues")));
        Assert.Contains("..Blues", Lines(window));
        Assert.Equal(Music("West Coast"), window.FolderOpen);
        Assert.Equal("West Coast", ((FilesItem)Part<ListBox>(window, "FolderList").SelectedItem!).Name);
        Assert.Contains("West Coast › Blues", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public void A_folder_s_name_is_tidied_and_one_that_s_taken_is_refused()
    {
        var window = MoveDialogs.Name("New folder", "", "Make", name => name == "Slow" ? "That name is taken there." : null);
        window.Show();
        var box = window.GetLogicalDescendants().OfType<TextBox>().Single();
        var make = window.GetLogicalDescendants().OfType<Button>().Single(b => b.IsDefault);
        Assert.False(make.IsEnabled);
        Type(box, "Slow");
        Assert.False(make.IsEnabled);
        Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "That name is taken there.");
        Type(box, "AC/DC?");
        Assert.True(make.IsEnabled);
        Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.StartsWith("It'll be “AC", StringComparison.Ordinal) == true);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_closed_folder_opens_when_a_drag_rests_on_it()
    {
        var window = await FilesAsync();
        Assert.DoesNotContain("..Slow", Lines(window));
        Drag(window, SongAt(window, "Savoy"), FolderAt(window, "Lindy"), drop: false);
        await UntilAsync(() => Lines(window).Contains("..Slow"));
        Assert.True(window.IsDragging);
        window.MouseMove(FolderAt(window, "Slow"), RawInputModifiers.LeftMouseButton);
        window.MouseUp(FolderAt(window, "Slow"), MouseButton.Left);
        await window.Working;
        Assert.True(File.Exists(Music("Lindy/Slow/savoy.mp3")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_right_click_opens_the_folder_s_menu_without_listing_it()
    {
        var window = await FilesAsync();
        var at = FolderAt(window, "West Coast");
        window.MouseDown(at, MouseButton.Right);
        window.MouseUp(at, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        var menu = Part<ListBox>(window, "FolderList").ContextMenu!;
        Assert.True(menu.IsOpen);
        Assert.Equal(Music("Incoming"), window.FolderOpen);
        window.AskName = _ => Task.FromResult<string?>("WCS");
        menu.Items.OfType<MenuItem>().Single(i => i.Name == "FolderRenameItem").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await window.Working;
        Assert.True(Directory.Exists(Music("WCS")));
        menu.Close();
        window.Close();
    }

    [AvaloniaFact]
    public async Task By_finger_a_sideways_swipe_drags_and_holding_still_opens_the_menu()
    {
        var window = await FilesAsync();
        Select(window, "Mason Flyer", "Savoy");
        var (from, to) = (SongAt(window, "Savoy"), FolderAt(window, "West Coast"));
        var finger = window.TouchBegin(from);
        for (int i = 1; i <= 8; i++)
            window.TouchMove(finger, from + new Vector(-6 * i, 0));
        Assert.True(window.IsDragging);
        window.TouchMove(finger, to);
        Assert.Equal("2 songs → West Coast", Tag(window));
        window.TouchEnd(finger, to);
        await window.Working;
        Assert.True(File.Exists(Music("West Coast/mason.mp3")));
        Assert.True(File.Exists(Music("West Coast/savoy.mp3")));

        var menu = Part<ListBox>(window, "FolderList").ContextMenu!;
        finger = window.TouchBegin(FolderAt(window, "Lindy"));
        await UntilAsync(() => window.IsDragging);
        Assert.False(menu.IsOpen);
        window.TouchEnd(finger, FolderAt(window, "Lindy"));
        Assert.True(menu.IsOpen);
        menu.Close();

        window.GoToLibrary();   // here it's for playlists, and the menu opens all the same
        await window.Listed;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        menu = Part<DataGrid>(window, "SongGrid").ContextMenu!;
        finger = window.TouchBegin(SongAt(window, "Savoy"));
        await UntilAsync(() => window.IsDragging);
        Assert.Equal("“Savoy”", Tag(window));
        window.TouchEnd(finger, SongAt(window, "Savoy"));
        Assert.True(menu.IsOpen);
        Assert.Equal(["Savoy"], Chosen(window));
        menu.Close();
        window.Close();
    }

    // ───────────── From Library ─────────────

    [AvaloniaFact]
    public async Task In_Library_an_album_open_moves_folder_and_all_and_songs_of_it_alone()
    {
        Directory.Delete(Music("Big bands/Basie/Live"), recursive: true);
        var window = await WindowAsync();
        window.Open(window.AllAlbums.Single(a => a.Name == "Atomic Basie"));
        Dispatcher.UIThread.RunJobs();
        var titles = new List<string?>();
        window.ShowMoveTo = async to =>
        {
            await to.Working;
            titles.Add(Part<TextBlock>(to, "WhatText").Text);
            return Music("Lindy");
        };
        await window.MoveToAsync();
        Assert.Equal(["Move the folder Basie to"], titles);
        Assert.Empty(_asked);   // just chosen, and nothing to warn of
        Assert.True(File.Exists(Music("Lindy/Basie/folder.jpg")));
        Assert.Equal(2, window.Songs.Count);
        Assert.All(window.Songs, s => Assert.Equal(Music("Lindy/Basie"), s.Folder));

        Select(window, "Splanky");
        await window.MoveToAsync();
        Assert.Equal("Move “Splanky” to", titles[^1]);
        Assert.True(File.Exists(Music("Lindy/01.mp3")));
        Assert.Equal(["Li'l Darlin'"], Titles(window));   // the album stays open
        window.Close();
    }

    [AvaloniaFact]
    public async Task In_Library_songs_from_a_search_move_and_stay_listed_and_show_in_Files()
    {
        var window = await WindowAsync();
        await window.Listed;
        Select(window, "Savoy", "Lover Man");
        window.ShowMoveTo = _ => Task.FromResult<string?>(Music("West Coast"));
        window.KeyPressQwerty(PhysicalKey.M, RawInputModifiers.Control | RawInputModifiers.Shift);
        await window.Working;
        Assert.Equal("Moved 2 songs to West Coast. 1 lyrics or cue file went along. Removed 2 empty folders.", Status(window));
        Assert.Equal(7, window.Songs.Count);
        Assert.Equal(2, Chosen(window).Count);
        Select(window, "Savoy");
        await window.ShowInFilesAsync();
        Assert.Equal(Music("West Coast"), window.FolderOpen);
        Assert.Equal(["Savoy"], Chosen(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_folder_to_move_to_is_found_by_name_or_made()
    {
        var window = new MoveToWindow("Move 2 songs to", [_music], new FilesTree { Places = () => [], Sticks = () => [] }, Music("Incoming"),
            path => path == Music("Incoming") ? "They're in there already." : null);
        window.Show();
        await window.Working;
        var (list, move, find) = (Part<ListBox>(window, "FolderList"), Part<Button>(window, "MoveButton"), Part<TextBox>(window, "FindBox"));
        Assert.DoesNotContain(window.Tree.Items, i => i.Name == "THIS COMPUTER");
        Assert.Equal("Incoming", ((FilesItem)list.SelectedItem!).Name);
        Assert.False(move.IsEnabled);
        Assert.Equal("They're in there already.", Part<TextBlock>(window, "WhyText").Text);

        Type(find, "lin sl");
        await window.Working;
        Assert.Equal(["Lindy › Slow"], list.Items.OfType<FilesItem>().Select(i => i.Name));
        Assert.True(move.IsEnabled);
        Type(find, "nothing");
        await window.Working;
        Assert.False(move.IsEnabled);
        Assert.Equal("No folder in your music has that name.", Part<TextBlock>(window, "WhyText").Text);
        Type(find, "slow");
        await window.Working;
        Type(find, "");
        await window.Working;
        Assert.Equal("Slow", ((FilesItem)list.SelectedItem!).Name);   // shown where it is

        window.AskName = _ => Task.FromResult<string?>("Slower");
        Part<Button>(window, "NewButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await window.Working;
        Assert.True(Directory.Exists(Music("Lindy/Slow/Slower")));
        Assert.Equal("Slower", ((FilesItem)list.SelectedItem!).Name);
        Assert.True(move.IsEnabled);
        window.Close();
    }

    // ───────────── How it looks ─────────────

    [AvaloniaTheory]
    [InlineData(1360, 820, "Dark")]
    [InlineData(1360, 820, "Light")]
    [InlineData(900, 520, "Dark")]
    public async Task Moving_looks_right(int width, int height, string theme)
    {
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        Song(_music, "Lindy/Fast/x.mp3", "Bugle Call Rag");
        var window = await FilesAsync();
        (window.Width, window.Height) = (width, height);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        await window.Tree.OpenAsync(Line(window, "Lindy"));
        await window.Tree.Looked;
        Select(window, "Mason Flyer", "Savoy");
        Drag(window, SongAt(window, "Savoy"), FolderAt(window, "Slow"), drop: false);
        Shot(window, $"move-drag-{width}-{theme}");
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.MouseUp(new Point(5, 5), MouseButton.Left);
        var keys = new[] { "NewFolderButton", "RenameFolderButton", "MoveFolderButton" }.Select(k => Part<Button>(window, k)).ToList();
        double folders = Part<ListBox>(window, "FolderList").Bounds.Height;
        string widths = string.Join(", ", keys.Select(k => $"{k.Name} {k.Bounds.Width}"));
        Assert.True(keys.All(k => k.Bounds.Right <= 292 - 18 && k.Bounds.Y == keys[0].Bounds.Y), widths);
        Assert.True(folders >= 200, $"folders {folders}");
        window.Close();

        foreach (var (name, question) in new[]
        {
            ("songs", new MoveQuestion("Move 2 songs to Lindy › Slow?", "From D:\\Music\\Incoming\nHearts, cues, plays and playlists go with them.", "", true)),
            ("folder", new MoveQuestion("Move the folder Basie into Big bands?", "48 songs in 4 folders, with their covers and other files.\nHearts, cues, plays and playlists go with them.",
                "Big bands has a Basie already: the two become one. 2 songs have names that are taken there, and get a (2).", false)),
        })
        {
            var dialog = MoveDialogs.Question(question);
            dialog.Show();
            Shot(dialog, $"move-ask-{name}-{theme}");
            dialog.Close();
        }
        var naming = MoveDialogs.Name("New folder in Lindy", "", "Make", _ => null);
        naming.Show();
        naming.GetLogicalDescendants().OfType<TextBox>().Single().Text = "Blues";
        Shot(naming, $"move-name-{theme}");
        naming.Close();
        var to = new MoveToWindow("Move 3 songs to", [_music], new FilesTree { Places = () => [], Sticks = () => [] }, Music("Lindy/Slow"), _ => null);
        to.Show();
        await to.Working;
        await to.Tree.Looked;
        Shot(to, $"move-to-{theme}");
        to.Close();
    }

    /// <summary>As in Files (#583): opening a folder by its arrow leaves the tree where it is.</summary>
    [AvaloniaFact]
    public async Task Move_to_stays_where_it_was_scrolled_when_a_folder_is_opened()
    {
        for (int n = 0; n < 60; n++)
            Directory.CreateDirectory(Music($"Folder {n:00}/In it"));
        var to = new MoveToWindow("Move 3 songs to", [_music], new FilesTree { Places = () => [], Sticks = () => [] }, Music("Folder 50"), _ => null);
        to.Show();
        await to.Working;
        await to.Tree.Looked;
        Dispatcher.UIThread.RunJobs();
        to.UpdateLayout();
        var list = Part<ListBox>(to, "FolderList");
        Assert.True(list.Scroll!.Offset.Y > 0);   // it opens at the folder they're in
        list.Scroll!.Offset = default;
        Dispatcher.UIThread.RunJobs();
        await to.Tree.OpenAsync(to.Tree.Items.Single(i => i.Name == "Folder 03"));
        Dispatcher.UIThread.RunJobs();
        to.UpdateLayout();
        Assert.Contains(to.Tree.Items, i => i.Name == "In it");
        Assert.Equal(0, list.Scroll!.Offset.Y);
        Assert.Equal("Folder 50", (list.SelectedItem as FilesItem)?.Name);
        to.Close();
    }

    private static void Shot(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
}
