using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// Collections (#573): albums by many artists aren't among the albums to fix, their songs stay
/// together when they're filed by their tags, and marking them writes Various Artists and the
/// compilation tag into the files, with Undo.
/// </summary>
public sealed class CollectionTests : IDisposable
{
    private const string Filed = "%albumartist%/%album%/%track% - %title%";
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-collections-").FullName;
    private readonly string _music;
    private readonly string _databasePath;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;
    private bool _gzjamOpen;

    public CollectionTests()
    {
        _databasePath = Path.Combine(_folder, "library.db");
        _database = new LibraryDatabase(_databasePath);
        _music = Path.Combine(_folder, "Music");
        Directory.CreateDirectory(_music);
        _root = _database.AddRoot(_music);
        Album("Jump", "Jumpin' Like Mad", "Louis Jordan", "Wynonie Harris", "Roy Brown", "Big Joe Turner");
        Album("Women of Swing", "Women of Swing", "Ella Fitzgerald", "Anita O'Day", "Helen Humes");
        Album("Guests", "Basie and Friends", "Count Basie", "Count Basie", "Tony Bennett");
        Album("Atomic", "The Atomic Mr. Basie", "Count Basie", "Count Basie");
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>An album of one song by each artist, numbered.</summary>
    private void Album(string folder, string name, params string[] artists)
    {
        for (int i = 0; i < artists.Length; i++)
            TestMp3.Write(At(folder, $"{i + 1:00}.mp3"), new(Title: $"{name} {i + 1}", Artist: artists[i], Album: name, Track: i + 1, Year: 1950));
    }

    private string At(params string[] parts) => Path.Combine([_music, .. parts]);

    private static (string? AlbumArtist, bool Compilation) InFile(string path) =>
        (TagWriter.ReadFields(path, [SongFields.AlbumArtist])![SongFields.AlbumArtist], CompilationTag.IsOn(path));

    private async Task<MainWindow> WindowAsync()
    {
        SqliteConnection.ClearAllPools();
        var window = new MainWindow(LibraryStatus.Of(_databasePath), () => _gzjamOpen)
        {
            RenameSettingsFile = Path.Combine(_folder, "rename.json"),
        };
        window.Show();
        await window.AlbumsLoaded;
        return window;
    }

    private static T Part<T>(Window window, string name) where T : Control => window.FindControl<T>(name)!;

    private static string? Status(Window window) => Part<TextBlock>(window, "StatusText").Text;

    private static void Open(MainWindow window, string album) =>
        Part<ListBox>(window, "AlbumList").SelectedItem = window.AllAlbums.Single(a => a.Name == album);

    private static void SelectOne(MainWindow window, int song)
    {
        Dispatcher.UIThread.RunJobs();
        var grid = Part<DataGrid>(window, "SongGrid");
        grid.SelectedItems.Clear();
        grid.SelectedItems.Add(window.Songs[song]);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task Every_collection_listed_is_marked_and_put_back()
    {
        var window = await WindowAsync();
        Assert.Equal(["Basie and Friends"], window.AllAlbums.Where(a => a.HasProblems).Select(a => a.Name));
        Part<ListBox>(window, "WholeList").SelectedIndex = 0;

        IReadOnlyList<string>? offered = null;
        window.ShowCollections = marking =>
        {
            offered = marking.Choices.Select(c => $"{c.Name}: {c.Counts}: {c.Artists}").ToList();
            Assert.Equal("7 files will change", Part<TextBlock>(marking, "SummaryText").Text);
            Assert.Equal("Mark 2 albums", Part<Button>(marking, "MarkButton").Content);
            var all = Part<CheckBox>(marking, "AllBox");
            Assert.True(all.IsChecked);
            marking.Choices[1].IsChosen = false;
            Assert.Null(all.IsChecked);
            Assert.Equal("Mark 1 album", Part<Button>(marking, "MarkButton").Content);
            all.IsChecked = false;
            Assert.All(marking.Choices, c => Assert.False(c.IsChosen));
            Assert.False(Part<Button>(marking, "MarkButton").IsEnabled);
            marking.Use();
            Assert.Null(marking.Result);
            all.IsChecked = true;
            marking.Use();
            return Task.FromResult(marking.Result);
        };
        await window.MarkCollectionsAsync();
        Assert.Equal(["Jumpin' Like Mad: 4 artists · 4 songs: Louis Jordan, Wynonie Harris, Roy Brown, Big Joe Turner",
            "Women of Swing: 3 artists · 3 songs: Ella Fitzgerald, Anita O'Day, Helen Humes"], offered);
        Assert.Equal("Marked 2 albums as collections: 7 files changed.", Status(window));
        Assert.All(new[] { At("Jump", "01.mp3"), At("Jump", "04.mp3"), At("Women of Swing", "03.mp3") }, p => Assert.Equal(("Various Artists", true), InFile(p)));
        Assert.Equal((null, false), InFile(At("Guests", "01.mp3")));   // not one, so not offered
        Assert.Equal((null, false), InFile(At("Atomic", "01.mp3")));
        var marked = window.AllAlbums.Single(a => a.Name == "Women of Swing");
        Assert.Equal("Various Artists", marked.Artist);
        Assert.Equal("Collection · 3 artists", marked.NoteText);
        Assert.Equal("Anita O'Day", _database.FindTrack(At("Women of Swing", "02.mp3"))!.Artist);   // the songs keep their own
        Assert.True(window.WholeOpen);

        window.ShowCollections = _ => throw new InvalidOperationException("asked again");
        await window.MarkCollectionsAsync();
        Assert.Equal("The collections here are all marked already.", Status(window));

        await window.UndoAsync();
        Assert.Equal("Put back 7 files.", Status(window));
        Assert.Equal((null, false), InFile(At("Jump", "01.mp3")));
        Assert.Null(_database.FindTrack(At("Jump", "01.mp3"))!.AlbumArtist);
        window.Close();
    }

    [AvaloniaFact]
    public async Task One_album_is_marked_whole_whatever_GZCrate_thinks_it_is()
    {
        var window = await WindowAsync();
        Open(window, "Basie and Friends");
        SelectOne(window, 0);
        window.ShowCollections = marking =>
        {
            Assert.False(Part<CheckBox>(marking, "AllBox").IsVisible);
            marking.Use();
            return Task.FromResult(marking.Result);
        };
        await window.MarkCollectionsAsync();
        Assert.Equal("Marked “Basie and Friends” as a collection: 3 files changed.", Status(window));
        Assert.Equal(("Various Artists", true), InFile(At("Guests", "03.mp3")));
        Assert.False(window.AllAlbums.Single(a => a.Name == "Basie and Friends").HasProblems);
        await window.MarkCollectionsAsync();
        Assert.Equal("“Basie and Friends” is marked as a collection already.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task An_album_its_files_call_a_compilation_isnt_one_to_fix()
    {
        foreach (string song in Directory.GetFiles(At("Guests")))
            Assert.Null(TagWriter.Write(song, new Dictionary<string, string?> { [SongFields.Compilation] = CompilationTag.Yes }));   // as iTunes does
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        var window = await WindowAsync();
        var album = window.AllAlbums.Single(a => a.Name == "Basie and Friends");
        Assert.False(album.HasProblems);
        Assert.Equal("Collection · 2 artists", album.NoteText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Nothing_is_marked_while_GZJam_is_open_or_changes_wait()
    {
        var window = await WindowAsync();
        window.ShowCollections = _ => throw new InvalidOperationException("asked");
        Open(window, "Women of Swing");
        window.Songs[0].Set(SongFields.Genre, "Swing");
        await window.MarkCollectionsAsync();
        Assert.StartsWith("Save or revert the changes first", Status(window));
        window.Revert();

        _gzjamOpen = true;
        window.Tick();
        await window.MarkCollectionsAsync();
        Assert.StartsWith("Close GZJam to mark collections", Status(window));
        Assert.Equal((null, false), InFile(At("Women of Swing", "01.mp3")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_folder_in_Files_can_be_marked_too()
    {
        string stick = Path.Combine(_folder, "Stick");
        TestMp3.Write(Path.Combine(stick, "1.mp3"), new(Title: "One", Artist: "A", Album: "Mix", Track: 1));
        TestMp3.Write(Path.Combine(stick, "2.mp3"), new(Title: "Two", Artist: "B", Album: "Mix", Track: 2));
        TestMp3.Write(Path.Combine(stick, "3.mp3"), new(Title: "Three", Artist: "C", Album: "Mix", Track: 3));
        var window = await WindowAsync();
        await window.OpenFolderAsync(stick);
        Dispatcher.UIThread.RunJobs();
        Part<DataGrid>(window, "SongGrid").SelectAll();
        Dispatcher.UIThread.RunJobs();
        window.ShowCollections = marking =>
        {
            marking.Use();
            return Task.FromResult(marking.Result);
        };
        await window.MarkCollectionsAsync();
        Assert.Equal("Marked “Mix” as a collection: 3 files changed.", Status(window));
        Assert.Equal(("Various Artists", true), InFile(Path.Combine(stick, "2.mp3")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_collection_is_filed_together_and_one_song_of_it_too()
    {
        var window = await WindowAsync();
        IReadOnlyList<string?>? places = null;
        window.ShowRename = async rename =>
        {
            Part<TextBox>(rename, "PatternBox").Text = Filed;
            rename.ShowPlan();
            await rename.Planned;
            places = rename.Plan.Select(s => s.To is null ? null : Path.GetRelativePath(_music, Path.GetDirectoryName(s.To)!).Replace('\\', '/')).ToList();
            Assert.Equal(places.Contains("Tony Bennett/Basie and Friends"), Part<TextBlock>(rename, "SplitText").IsVisible);
            return null;
        };
        Part<ListBox>(window, "WholeList").SelectedIndex = 0;
        await window.RenameAsync();
        Assert.Equal(["Count Basie/Basie and Friends", "Count Basie/The Atomic Mr. Basie", "Tony Bennett/Basie and Friends",
            "Various Artists/Jumpin' Like Mad", "Various Artists/Women of Swing"], places!.Distinct().Order(StringComparer.Ordinal));

        // Found on its own, it still belongs with the others.
        Open(window, "Women of Swing");
        SelectOne(window, 1);
        await window.RenameAsync();
        Assert.Equal(["Various Artists/Women of Swing"], places);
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
            var window = await WindowAsync();
            (window.Width, window.Height) = (1280, 760);
            Open(window, "Women of Swing");
            Shot(window, $"collections-1-list-{theme}");
            var marking = new CollectionWindow(window.AllAlbums.Where(a => a.IsCollection).ToList());
            marking.Show();
            Shot(marking, $"collections-2-mark-{theme}");
            marking.Close();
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
