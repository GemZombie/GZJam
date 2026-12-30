using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// Deleting songs and folders (#570): asked first, into the bin and never for good, GZJam's library
/// letting go of them, and Undo bringing back the files with their hearts, cues and playlists.
/// </summary>
public sealed class DeleteTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-delete-").FullName;
    private readonly string _music, _downloads, _trash;
    private readonly LibraryDatabase _database;
    private readonly List<MoveQuestion> _asked = [];
    private bool _answer = true, _gzjamOpen, _hasBin = true;
    private long? _room;
    private string? _stuck;

    public DeleteTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _music = Directory.CreateDirectory(Path.Combine(_folder, "Music")).FullName;
        _downloads = Directory.CreateDirectory(Path.Combine(_folder, "Downloads")).FullName;
        _trash = Path.Combine(_folder, "Trash");
        _database.AddRoot(_music);
        Song(_music, "Incoming/apollo.mp3", "Apollo Jump");
        Song(_music, "Incoming/mason.mp3", "Mason Flyer");
        Song(_music, "Incoming/savoy.mp3", "Savoy");
        File.WriteAllText(In(_music, "Incoming/savoy.lrc"), "[00:01]Savoy");
        File.WriteAllBytes(In(_music, "Incoming/folder.jpg"), [1, 2, 3]);
        Song(_music, "Big bands/Basie/01.mp3", "Splanky", "Atomic Basie");
        Song(_music, "Big bands/Basie/02.mp3", "Li'l Darlin'", "Atomic Basie");
        File.WriteAllBytes(In(_music, "Big bands/Basie/folder.jpg"), [1, 2, 3]);
        Song(_music, "Big bands/Basie/Live/01.mp3", "Corner Pocket", "Live");
        Song(_downloads, "new.mp3", "Not Mine Yet");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string In(string folder, string relative) => Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));
    private string Music(string relative) => In(_music, relative);

    private static void Song(string folder, string relative, string title, string? album = null) =>
        TestMp3.Write(In(folder, relative), new(Title: title, Artist: "Lucky Millinder", Album: album));

    /// <summary>A bin in the test's own folder, never the computer's.</summary>
    private Bin TestBin => new(_ => _hasBin, _ => _room,
        path => path == _stuck ? throw new IOException("in use") : RecycleBin.Freedesktop.Recycle(path, _trash, path), RecycleBin.Restore);

    private async Task<MainWindow> WindowAsync(string? files = "Incoming")
    {
        new LibraryScanner(_database).Scan(_database.GetRoots()[0], cancellationToken: Token);
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => _gzjamOpen)
        {
            FoldersFile = Path.Combine(_folder, "folders.json"),
            MoveSettingsFile = Path.Combine(_folder, "move.json"),
            SettingsFile = Path.Combine(_folder, "settings.json"),
            Bin = TestBin,
            AskDelete = question =>
            {
                _asked.Add(question);
                return Task.FromResult(_answer);
            },
        };
        window.Tree.Places = () => [new FilePlace("Downloads", _downloads, FilesKind.Place)];
        window.Tree.Sticks = () => [];
        window.Show();
        await window.AlbumsLoaded;
        if (files is not null)
        {
            await window.OpenFolderAsync(Music(files));
            await window.Tree.Looked;
        }
        Settle(window);
        return window;
    }

    private static void Settle(MainWindow window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static T Part<T>(Control window, string name) where T : Control => window.FindControl<T>(name)!;
    private static string Status(MainWindow window) => Part<TextBlock>(window, "StatusText").Text ?? "";
    private static List<string?> Titles(MainWindow window) => window.Songs.Select(s => s.Title).Order(StringComparer.Ordinal).ToList();

    private static void Select(MainWindow window, params string[] titles)
    {
        Dispatcher.UIThread.RunJobs();
        var grid = Part<DataGrid>(window, "SongGrid");
        grid.SelectedItems.Clear();
        foreach (var row in window.Songs.Where(r => titles.Contains(r.Title)))
            grid.SelectedItems.Add(row);
        Settle(window);
    }

    private long ListedIn(string playlist, params string[] songs)
    {
        long id = _database.CreatePlaylist(playlist).Id;
        _database.AddToPlaylist(id, songs);
        return id;
    }

    private List<string> Playlist(long id) => _database.GetPlaylistEntries(id).Select(e => e.Path).ToList();

    [AvaloniaFact]
    public async Task Songs_go_to_the_bin_and_out_of_the_library_and_Undo_brings_back_all_of_it()
    {
        string savoy = Music("Incoming/savoy.mp3"), mason = Music("Incoming/mason.mp3"), apollo = Music("Incoming/apollo.mp3");
        _database.SetRating([savoy], Rating.Loved);
        _database.SetCues(savoy, [new SongCue(1, TimeSpan.FromSeconds(12))]);
        long list = ListedIn("Lindy", mason, savoy, apollo);
        var window = await WindowAsync();
        Select(window, "Savoy", "Mason Flyer");
        await window.DeleteAsync();

        var asked = Assert.Single(_asked);
        Assert.Equal("Delete 2 songs?", asked.Title);
        Assert.Equal($"From {Music("Incoming")}\nThey go to the {RecycleBin.Name}, with 1 cover or lyrics file. Undo brings them back.", asked.Detail);
        Assert.Equal("1 has a heart, 2 are in playlists and 1 has cues, labels or other notes of yours. GZJam lets go of that too.", asked.Warning);
        Assert.Equal($"Moved 2 songs to the {RecycleBin.Name}.", Status(window));
        Assert.Equal(["Apollo Jump"], Titles(window));
        Assert.Equal(["apollo.mp3", "folder.jpg"], Directory.GetFiles(Music("Incoming")).Select(Path.GetFileName).Order());   // Apollo's still using the cover
        Assert.Equal(["mason.mp3", "savoy.lrc", "savoy.mp3"], Directory.GetFiles(Path.Combine(_trash, "files")).Select(Path.GetFileName).Order());
        Assert.Null(_database.FindTrack(savoy));
        Assert.Equal([apollo], Playlist(list));
        Assert.Empty(_database.GetSongsNotInLibrary());   // nothing left over that shows as missing

        await window.UndoAsync();
        Assert.Equal("Put back 2 songs.", Status(window));
        Assert.Equal(["Apollo Jump", "Mason Flyer", "Savoy"], Titles(window));
        Assert.True(File.Exists(Music("Incoming/savoy.lrc")));
        Assert.Equal(Rating.Loved, _database.FindTrack(savoy)!.Rating);
        Assert.Equal([new SongCue(1, TimeSpan.FromSeconds(12))], _database.GetCues(savoy));
        Assert.Equal([mason, savoy, apollo], Playlist(list));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_trash, "files")));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_trash, "info")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_last_song_of_a_folder_takes_the_cover_and_the_folder_with_it()
    {
        var window = await WindowAsync(files: "Big bands");
        Part<Avalonia.Controls.Primitives.ToggleButton>(window, "BelowKey").IsChecked = true;
        Part<Button>(window, "BelowKey").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await window.Listed;
        Select(window, "Corner Pocket");
        await window.DeleteAsync();
        Assert.False(Directory.Exists(Music("Big bands/Basie/Live")));
        Select(window, "Splanky", "Li'l Darlin'");
        await window.DeleteAsync();
        Assert.False(Directory.Exists(Music("Big bands/Basie")));
        Assert.True(Directory.Exists(Music("Big bands")));   // it's the one listed
        await window.UndoAsync();
        Assert.True(File.Exists(Music("Big bands/Basie/folder.jpg")));
        Assert.Equal(["Li'l Darlin'", "Splanky"], Titles(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_folder_goes_whole_and_comes_back_whole()
    {
        string splanky = Music("Big bands/Basie/01.mp3");
        _database.SetRating([splanky], Rating.Loved);
        var window = await WindowAsync(files: "Big bands/Basie");
        await window.DeleteFolderAsync(Music("Big bands/Basie"));
        Assert.Equal("Delete the folder Basie?", Assert.Single(_asked).Title);
        Assert.Equal($"3 songs in 2 folders, and 1 other file.\nIt goes to the {RecycleBin.Name}. Undo brings it back.", _asked[0].Detail);
        Assert.Equal("1 has a heart. GZJam lets go of that too.", _asked[0].Warning);
        Assert.Equal($"Moved the folder Basie to the {RecycleBin.Name}.", Status(window));
        Assert.False(Directory.Exists(Music("Big bands/Basie")));
        Assert.Equal(["Basie"], Directory.GetDirectories(Path.Combine(_trash, "files")).Select(Path.GetFileName));   // one thing to put back by hand
        Assert.Equal(Music("Big bands"), window.FolderOpen);
        Assert.Null(_database.FindTrack(splanky));

        await window.UndoAsync();
        Assert.Equal("Put back the folder Basie.", Status(window));
        Assert.True(File.Exists(Music("Big bands/Basie/Live/01.mp3")));
        Assert.Equal(Rating.Loved, _database.FindTrack(splanky)!.Rating);
        Assert.Equal(Music("Big bands/Basie"), window.FolderOpen);
        Assert.Equal(["Li'l Darlin'", "Splanky"], Titles(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task In_Library_an_album_goes_with_its_folder_and_a_search_loses_the_song()
    {
        var window = await WindowAsync(files: null);
        var albums = Part<ListBox>(window, "AlbumList");
        albums.SelectedItem = window.AllAlbums.Single(a => a.FullFolder == Music("Big bands/Basie/Live"));
        Settle(window);
        await window.DeleteAsync();
        Assert.Equal("Delete the folder Live?", Assert.Single(_asked).Title);
        Assert.DoesNotContain(window.AllAlbums, a => a.FullFolder == Music("Big bands/Basie/Live"));
        await window.UndoAsync();
        Assert.Contains(window.AllAlbums, a => a.FullFolder == Music("Big bands/Basie/Live"));

        // A search in Songs: the row is gone, and back with Undo.
        Part<ListBox>(window, "LibraryList").SelectedIndex = 0;
        Settle(window);
        await window.Listed;
        Settle(window);
        int all = window.Songs.Count;
        Select(window, "Savoy");
        await window.DeleteAsync();
        Assert.Equal("Delete “Savoy”?", _asked[^1].Title);
        Assert.Equal(all - 1, window.Songs.Count);
        Assert.DoesNotContain("Savoy", Titles(window));
        await window.UndoAsync();
        Assert.Contains("Savoy", Titles(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Without_a_yes_or_a_bin_or_with_too_much_for_it_nothing_goes()
    {
        var window = await WindowAsync();
        Select(window, "Savoy");
        _answer = false;
        await window.DeleteAsync();
        Assert.Single(_asked);
        _answer = true;

        _hasBin = false;
        await window.DeleteAsync();
        Assert.Equal($"There's no {RecycleBin.Name} for that drive, so nothing was deleted: GZCrate never deletes for good.", Status(window));
        await window.DeleteFolderAsync(Music("Big bands/Basie"));
        Assert.StartsWith($"There's no {RecycleBin.Name}", Status(window), StringComparison.Ordinal);
        _hasBin = true;
        _room = 0;   // the DJ has the bin switched off
        await window.DeleteAsync();
        Assert.StartsWith($"There's no {RecycleBin.Name}", Status(window), StringComparison.Ordinal);
        _room = 100;
        await window.DeleteAsync();
        Assert.Contains($"more than the {RecycleBin.Name} holds (100 bytes), so nothing was deleted", Status(window));
        _room = null;

        Assert.Single(_asked);
        Assert.True(File.Exists(Music("Incoming/savoy.mp3")));
        Assert.NotNull(_database.FindTrack(Music("Incoming/savoy.mp3")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_music_folder_and_the_computer_s_own_stay_and_so_does_the_music_while_GZJam_is_open()
    {
        var window = await WindowAsync();
        await window.DeleteFolderAsync(_music);
        Assert.Equal("It's one of your music folders, so it stays where GZJam looks for it.", Status(window));
        await window.DeleteFolderAsync(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        Assert.NotEqual("", Status(window));
        _gzjamOpen = true;
        window.Tick();
        Select(window, "Savoy");
        await window.DeleteAsync();
        Assert.StartsWith("Close GZJam to delete songs", Status(window), StringComparison.Ordinal);
        await window.DeleteFolderAsync(Music("Big bands/Basie"));
        Assert.StartsWith("Close GZJam to delete a folder", Status(window), StringComparison.Ordinal);
        Assert.Empty(_asked);

        // Songs it doesn't have can go all the same.
        await window.OpenFolderAsync(_downloads);
        Select(window, "Not Mine Yet");
        await window.DeleteAsync();
        Assert.Equal("Delete “Not Mine Yet”?", Assert.Single(_asked).Title);
        Assert.Equal("", _asked[0].Warning);
        Assert.False(File.Exists(In(_downloads, "new.mp3")));
        await window.UndoAsync();
        Assert.True(File.Exists(In(_downloads, "new.mp3")));

        // Unless GZJam keeps a heart for one: that's its library's.
        _database.SetRating([In(_downloads, "new.mp3")], Rating.Loved);
        Select(window, "Not Mine Yet");
        await window.DeleteAsync();
        Assert.StartsWith("Close GZJam to delete these songs", Status(window), StringComparison.Ordinal);
        _gzjamOpen = false;
        await window.DeleteAsync();
        Assert.Equal("It has a heart. GZJam lets go of that too.", _asked[^1].Warning);
        Assert.False(File.Exists(In(_downloads, "new.mp3")));
        _gzjamOpen = true;
        await window.UndoAsync();
        Assert.StartsWith("Close GZJam to undo", Status(window), StringComparison.Ordinal);
        Assert.False(File.Exists(In(_downloads, "new.mp3")));
        _gzjamOpen = false;
        await window.UndoAsync();
        Assert.Equal(1, _database.GivenTo([In(_downloads, "new.mp3")]).Hearts);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_song_in_use_stays_with_its_heart_and_the_others_go()
    {
        string savoy = Music("Incoming/savoy.mp3");
        _database.SetRating([savoy], Rating.Loved);
        var window = await WindowAsync();
        window.Songs.Single(s => s.Title == "Savoy").Set(SongFields.Genre, "Swing");
        _stuck = savoy;
        Select(window, "Savoy", "Mason Flyer", "Apollo Jump");
        await window.DeleteAsync();
        Assert.Contains("1 song has changes not saved, which are forgotten.", _asked[0].Warning);
        Assert.Equal($"Moved 2 songs to the {RecycleBin.Name}. 1 couldn't be: savoy.mp3 (it's in use, or can't be deleted).", Status(window));
        Assert.Equal(["Savoy"], Titles(window));
        Assert.Equal(Rating.Loved, _database.FindTrack(savoy)!.Rating);
        Assert.True(File.Exists(Music("Incoming/savoy.lrc")));
        Assert.True(File.Exists(Music("Incoming/folder.jpg")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task What_can_t_come_back_out_of_the_bin_keeps_its_heart_for_when_it_does()
    {
        string savoy = Music("Incoming/savoy.mp3"), away = Path.Combine(_folder, "taken.mp3");
        _database.SetRating([savoy], Rating.Loved);
        var window = await WindowAsync();
        Select(window, "Savoy", "Mason Flyer");
        await window.DeleteAsync();
        File.Move(Path.Combine(_trash, "files", "savoy.mp3"), away);
        await window.UndoAsync();
        Assert.Equal($"Put back 1 song. 1 couldn't be: savoy.mp3 (it isn't in the {RecycleBin.Name} any more).", Status(window));
        Assert.Equal(["Apollo Jump", "Mason Flyer"], Titles(window));
        Assert.Null(_database.FindTrack(savoy));
        File.Move(away, savoy);   // by hand
        new LibraryScanner(_database).Scan(_database.GetRoots()[0], cancellationToken: Token);
        Assert.Equal(Rating.Loved, _database.FindTrack(savoy)!.Rating);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_Delete_key_is_for_the_list_it_s_pressed_in_and_the_menus_have_it()
    {
        var window = await WindowAsync();
        Select(window, "Savoy");
        Part<DataGrid>(window, "SongGrid").Focus();
        Settle(window);
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        await window.Working;
        Assert.Equal("Delete “Savoy”?", Assert.Single(_asked).Title);
        Settle(window);

        Select(window, "Mason Flyer");
        var box = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(Part<ItemsControl>(window, "TagFields")).OfType<TextBox>().First();
        box.Focus();
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        await window.Working;
        Assert.Single(_asked);   // a letter, not a song

        var folders = Part<ListBox>(window, "FolderList");
        Dispatcher.UIThread.RunJobs();
        ((ListBoxItem)folders.ContainerFromIndex(folders.SelectedIndex)!).Focus();
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        await window.Working;
        Assert.Equal("Delete the folder Incoming?", _asked[^1].Title);

        Assert.True(Part<MenuItem>(window, "DeleteFolderMenu").IsVisible);
        foreach (string menu in new[] { "SongMenu", "AlbumMenu", "FolderMenu" })
            Assert.Contains(window.FindControl<ContextMenu>(menu)!.Items.OfType<MenuItem>(), i => Equals(i.Header, "_Delete…"));
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public async Task Pictures_of_it(string theme)
    {
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        try
        {
            _database.SetRating([Music("Incoming/savoy.mp3")], Rating.Loved);
            ListedIn("Lindy", Music("Incoming/savoy.mp3"), Music("Incoming/mason.mp3"));
            var window = await WindowAsync();
            Select(window, "Savoy", "Mason Flyer");
            await window.DeleteAsync();
            var dialog = MoveDialogs.Question(_asked[0], "Delete");
            dialog.Show();
            Shot(dialog, $"delete-1-songs-{theme}");
            dialog.Close();
            (window.Width, window.Height) = (1280, 760);
            Shot(window, $"delete-3-after-{theme}");
            await window.DeleteFolderAsync(Music("Big bands/Basie"));
            dialog = MoveDialogs.Question(_asked[1], "Delete");
            dialog.Show();
            Shot(dialog, $"delete-2-folder-{theme}");
            dialog.Close();
            window.Close();
        }
        finally
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
        }
    }

    private static void Shot(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName, name + ".png"), new PngBitmapEncoderOptions());
    }
}
