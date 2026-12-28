using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using GZJam.Library;
using GZJam.Testing;
using GZJam.UI;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// Folders outside the library (#515): opened beside My music, every tool working on them, with
/// GZJam open too, and their songs added to the music, moved or copied, with Undo.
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
        window.Show();
        await window.AlbumsLoaded;
        return window;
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
    public async Task A_folder_opens_beside_My_music_and_GZJam_s_library_knows_nothing_of_it()
    {
        Download();
        var window = await WindowAsync();
        Assert.Equal(["My music"], window.Places.Select(p => p.Name));
        Assert.Equal("1 song", window.Places[0].Summary);

        await window.OpenFolderAsync(_downloads);
        Assert.Equal(["My music", "Downloads"], window.Places.Select(p => p.Name));
        Assert.Equal("2 albums · 3 songs", window.Here.Summary);
        Assert.True(window.WholeOpen);
        Assert.Equal(3, window.Songs.Count);
        Assert.Equal(1, _database.GetTrackCount());
        Assert.Single(_database.GetRoots());

        await window.GoToAsync(window.Places[0]);
        Assert.Equal(["Caldonia"], window.AllAlbums.SelectMany(a => a.Songs).Select(s => s.Title));

        await window.OpenFolderAsync(Path.Combine(_music, "Jump"));   // no second way into the library
        Assert.Equal(2, window.Places.Count);
        Assert.True(window.Here.IsMusic);
        Assert.Contains("is in your music folders", Status(window));
        await window.OpenFolderAsync(_folder);
        Assert.Equal(2, window.Places.Count);
        Assert.Contains("is inside that one", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Folders_are_kept_for_next_time_until_closed_and_one_not_there_says_so()
    {
        Download();
        var window = await WindowAsync();
        await window.OpenFolderAsync(_downloads);
        window.Close();

        window = await WindowAsync(rescan: false);
        Assert.Equal(["My music", "Downloads"], window.Places.Select(p => p.Name));
        Assert.True(window.Here.IsMusic);
        Assert.Null(window.Places[1].Database);   // read when it's opened
        Directory.Move(_downloads, _downloads + "2");
        await window.GoToAsync(window.Places[1]);
        Assert.Contains("isn't there", window.Here.Summary);
        Directory.Move(_downloads + "2", _downloads);
        await window.GoToAsync(window.Places[0]);
        await window.GoToAsync(window.Places[1]);
        Assert.Equal(3, window.Songs.Count);

        await window.ClosePlaceAsync(window.Places[1]);
        Assert.True(window.Here.IsMusic);
        Assert.True(File.Exists(In(_downloads, "loose.mp3")));
        window.Close();
        window = await WindowAsync(rescan: false);
        Assert.Single(window.Places);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_folder_that_became_a_music_folder_is_only_in_My_music()
    {
        Download();
        var window = await WindowAsync();
        await window.OpenFolderAsync(_downloads);
        await window.GoToAsync(window.Places[0]);
        _database.AddRoot(_downloads);
        await window.GoToAsync(window.Places[1]);
        Assert.Single(window.Places);
        Assert.True(window.Here.IsMusic);
        window.Close();
        KeptSettings.Save(new FolderSettings { Folders = [_downloads] }, Path.Combine(_folder, "folders.json"));
        window = await WindowAsync(rescan: false);
        Assert.Single(window.Places);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Tags_are_saved_and_files_renamed_there_while_GZJam_is_open_but_not_in_My_music()
    {
        Download();
        _gzjamOpen = true;
        var window = await WindowAsync();
        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;
        window.Fields.Single(f => f.Field == SongFields.Year).Text = "1946";
        await window.SaveAsync();
        Assert.StartsWith("Close GZJam to save", Status(window));

        await window.OpenFolderAsync(_downloads);
        Assert.True(window.Places[0].HasChanges);   // they wait there
        window.FindControl<ListBox>("AlbumList")!.SelectedItem = window.AllAlbums.Single(a => a.Songs.Count == 2);
        window.Fields.Single(f => f.Field == SongFields.Year).Text = "1958";
        await window.SaveAsync();
        Assert.Equal("Saved 2 files.", Status(window));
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

        await window.GoToAsync(window.Places[0]);
        Assert.True(window.Songs[0].IsChanged);
        Assert.Equal("1946", window.Songs[0].Year);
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
        await window.OpenFolderAsync(_downloads);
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
        await window.OpenFolderAsync(_downloads);
        window.FindControl<ListBox>("AlbumList")!.SelectedItem = window.AllAlbums.Single(a => a.Songs.Count == 2);
        Assert.Equal("Add 2 songs to my music…", window.FindControl<Button>("AddButton")!.Content);
        Answer(window, pattern: "%albumartist%/%album%/%track% - %title%", look: add =>
        {
            Assert.True(add.FindControl<RadioButton>("MoveThem")!.IsChecked);   // from a drive that stays
            Assert.Equal("2 will be moved", add.FindControl<TextBlock>("SummaryText")!.Text);
        });
        await window.AddToMusicAsync();
        Assert.Equal($"Moved 2 songs into {_music}: they're in My music now.", Status(window));
        string album = In(_music, "Count Basie/The Atomic Mr. Basie");
        Assert.True(File.Exists(Path.Combine(album, "09 - Splanky.mp3")));
        Assert.True(File.Exists(Path.Combine(album, "folder.jpg")));
        Assert.False(Directory.Exists(In(_downloads, "Atomic Basie")));   // nothing left in it
        Assert.Equal("Splanky", _database.FindTrack(Path.Combine(album, "09 - Splanky.mp3"))!.Title);
        Assert.Equal("1 album · 1 song", window.Here.Summary);
        Assert.Equal("3 songs", window.Places[0].Summary);

        await window.UndoAsync();
        Assert.Equal("Put back 2 songs.", Status(window));
        Assert.True(File.Exists(In(_downloads, "Atomic Basie/a.mp3")));
        Assert.True(File.Exists(In(_downloads, "Atomic Basie/folder.jpg")));
        Assert.False(Directory.Exists(In(_music, "Count Basie")));
        Assert.Equal(1, _database.GetTrackCount());
        Assert.Equal("2 albums · 3 songs", window.Here.Summary);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Songs_are_copied_while_GZJam_is_open_and_its_library_is_left_to_it()
    {
        Download();
        _gzjamOpen = true;
        var window = await WindowAsync();
        await window.OpenFolderAsync(_downloads);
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
        await window.OpenFolderAsync(_downloads);
        window.ShowAdd = _ => throw new InvalidOperationException("shown");
        window.Fields.Single(f => f.Field == SongFields.Year).Text = "1958";
        await window.AddToMusicAsync();
        Assert.StartsWith("Save or revert the changes first", Status(window));
        window.Revert();
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(1360, 820, "Light")]
    [InlineData(1360, 820, "Dark")]
    [InlineData(900, 520, "Dark")]
    public async Task Places_and_albums_both_have_room(int width, int height, string theme)
    {
        Download();
        for (int n = 1; n <= 12; n++)
            Mp3(_downloads, $"Swing Vol {n}/01.mp3", new(Title: $"Song {n}", Artist: "Various", Album: $"Swing Vol {n}", Track: 1));
        Directory.CreateDirectory(Path.Combine(_folder, "New rips"));
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var window = await WindowAsync();
        (window.Width, window.Height) = (width, height);
        await window.OpenFolderAsync(Path.Combine(_folder, "New rips"));
        await window.OpenFolderAsync(_downloads);
        window.FindControl<ListBox>("AlbumList")!.SelectedItem = window.AllAlbums.Single(a => a.Songs.Count == 2);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        double albums = window.FindControl<ListBox>("AlbumList")!.Bounds.Height, songs = window.FindControl<DataGrid>("SongGrid")!.Bounds.Height;
        Shot(window, $"folders-{width}-{theme}");
        var add = new AddWindow(window.Songs, _downloads, null, false, _database.GetRoots(), Path.Combine(_folder, "add.json"));
        add.Show();
        await add.Planned;
        Shot(add, $"folders-add-{theme}");
        add.Close();
        window.Close();
        Assert.True(albums >= 90, $"albums {albums}");
        Assert.True(songs >= 200, $"songs {songs}");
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
