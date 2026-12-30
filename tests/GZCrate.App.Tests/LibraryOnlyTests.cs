using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>Where a save goes (#548): into the files, or in GZJam's library only, with the files left as they are.</summary>
public sealed class LibraryOnlyTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-only-").FullName;
    private readonly string _music;
    private readonly string _incoming;
    private readonly LibraryDatabase _database;
    private bool _gzjamOpen;

    public LibraryOnlyTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _music = Directory.CreateDirectory(Path.Combine(_folder, "Music")).FullName;
        _incoming = Directory.CreateDirectory(Path.Combine(_folder, "Incoming")).FullName;
        var root = _database.AddRoot(_music);
        TestMp3.Write(In("Atomic/01.mp3"), new(Title: "Splanky", Artist: "Count Basie", Album: "The Atomic Mr. Basie", Track: 1, Year: 1958, Genre: "Swing"));
        TestMp3.Write(In("Atomic/02.mp3"), new(Title: "Whirly-Bird", Artist: "Count Basie", Album: "The Atomic Mr. Basie", Track: 2, Year: 1958, Genre: "Swing"));
        TestMp3.Write(In("Atomic/03.mp3"), new(Title: "Teddy the Toad", Artist: "Count Basie", Album: "The Atomic Mr. Basie", Track: 3, Year: 1958, Genre: "Swing"));
        TestMp3.Write(Path.Combine(_incoming, "new.mp3"), new(Title: "Savoy", Artist: "Lucky Millinder", Genre: "Jump"));
        new LibraryScanner(_database).Scan(root, cancellationToken: Token);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string In(string relative)
    {
        string path = Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    private string Splanky => In("Atomic/01.mp3");

    private async Task<MainWindow> WindowAsync()
    {
        SqliteConnection.ClearAllPools();
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => _gzjamOpen)
        {
            FoldersFile = Path.Combine(_folder, "folders.json"),
            SaveSettingsFile = Path.Combine(_folder, "save.json"),
            RenameSettingsFile = Path.Combine(_folder, "rename.json"),
            SettingsFile = Path.Combine(_folder, "settings.json"),
        };
        window.Tree.Places = window.Tree.Sticks = () => [];
        window.Show();
        await window.AlbumsLoaded;
        await window.Playlists;
        await window.Listed;
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static string Status(MainWindow window) => window.FindControl<TextBlock>("StatusText")!.Text ?? "";

    private static void Press(MainWindow window, string key)
    {
        window.FindControl<Button>(key)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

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

    private static TagField Field(MainWindow window, string field) => window.Fields.Single(f => f.Field == field);

    private static string? InFile(string path, string field) => TagWriter.ReadFields(path, [field])![field];

    [AvaloniaFact]
    public async Task Library_only_keeps_the_tags_in_GZJam_and_leaves_the_files_and_Undo_takes_them_back()
    {
        byte[] file = File.ReadAllBytes(Splanky);
        var window = await WindowAsync();
        Assert.True(window.FindControl<ToggleButton>("IntoFilesKey")!.IsChecked);
        Assert.Equal("Save writes the files, and GZJam's library follows.", Status(window));

        Press(window, "LibraryOnlyKey");
        Assert.False(window.FindControl<ToggleButton>("IntoFilesKey")!.IsChecked);
        Assert.Contains("library only", Status(window));
        Select(window, "Splanky", "Whirly-Bird");
        Assert.False(Field(window, SongFields.Genre).IsLibraryEdit);
        Type(window, SongFields.Genre, "Lindy hop");
        Type(window, SongFields.Year, "1957");
        await window.SaveAsync();

        Assert.Equal("Saved 2 songs in GZJam's library only. The files are as they were.", Status(window));
        Assert.Equal(file, File.ReadAllBytes(Splanky));
        Assert.Equal(("Lindy hop", 1957), (_database.FindTrack(Splanky)!.Genre, _database.FindTrack(Splanky)!.Year));
        Assert.Equal("Lindy hop", _database.GetTagEdits(Splanky)[SongFields.Genre]);
        Assert.Empty(_database.GetEditsForFile(Splanky));   // GZJam doesn't write it later by itself
        Assert.DoesNotContain(window.Songs, r => r.IsChanged);
        Assert.True(Field(window, SongFields.Genre).IsLibraryEdit);
        Assert.False(Field(window, SongFields.Title).IsLibraryEdit);
        Select(window, "Teddy the Toad");
        Assert.False(Field(window, SongFields.Genre).IsLibraryEdit);

        await window.UndoAsync();
        Assert.Equal("Put back 2 songs.", Status(window));
        Assert.Equal(("Swing", 1958), (_database.FindTrack(Splanky)!.Genre, _database.FindTrack(Splanky)!.Year));
        Assert.Empty(_database.GetTagEdits(Splanky));
        Assert.Equal("Swing", window.Songs.Single(r => r.Title == "Splanky").Genre);
        Assert.Equal(file, File.ReadAllBytes(Splanky));
    }

    [AvaloniaFact]
    public async Task Into_the_files_writes_a_tag_that_was_only_in_the_library_and_its_dot_goes()
    {
        _database.EditTags([Splanky], new Dictionary<string, string?> { [SongFields.Genre] = "Lindy hop", [SongFields.Comment] = "Encore" });
        var window = await WindowAsync();
        Select(window, "Splanky");
        Assert.True(Field(window, SongFields.Genre).IsLibraryEdit);

        Type(window, SongFields.Genre, "Balboa");
        await window.SaveAsync();
        Assert.Equal("Balboa", InFile(Splanky, SongFields.Genre));
        Assert.False(Field(window, SongFields.Genre).IsLibraryEdit);
        Assert.True(Field(window, SongFields.Comment).IsLibraryEdit);   // not changed here, so still GZJam's own

        await window.UndoAsync();
        Assert.Equal("Swing", InFile(Splanky, SongFields.Genre));
        Assert.Equal("Lindy hop", _database.FindTrack(Splanky)!.Genre);
    }

    [AvaloniaFact]
    public async Task Undo_puts_back_the_edit_GZJam_had_and_leaves_what_was_changed_in_GZJam_since()
    {
        _database.EditTags([Splanky], new Dictionary<string, string?> { [SongFields.Genre] = "Blues" });
        var window = await WindowAsync();
        window.SaveInto(libraryOnly: true);
        Select(window, "Splanky", "Whirly-Bird");
        Type(window, SongFields.Genre, "Lindy hop");
        Type(window, SongFields.Comment, "Loud");
        await window.SaveAsync();
        _database.EditTags([Splanky], new Dictionary<string, string?> { [SongFields.Comment] = "Louder", [SongFields.Title] = "Splanky (live)" });

        await window.UndoAsync();
        var splanky = _database.FindTrack(Splanky)!;
        Assert.Equal(("Blues", "Louder", "Splanky (live)"), (splanky.Genre, splanky.Comment, splanky.Title));
        Assert.Equal("Swing", _database.FindTrack(In("Atomic/02.mp3"))!.Genre);
        Assert.Contains("1 couldn't be: 01.mp3 (it changed since)", Status(window));
    }

    [AvaloniaFact]
    public async Task A_song_whose_drive_is_away_can_be_changed_in_the_library_and_put_back()
    {
        File.Move(Splanky, Path.Combine(_folder, "away.mp3"));
        var window = await WindowAsync();
        window.SaveInto(libraryOnly: true);
        Select(window, "Splanky");
        Type(window, SongFields.Genre, "Lindy hop");
        await window.SaveAsync();
        Assert.Equal("Lindy hop", _database.FindTrack(Splanky)!.Genre);
        await window.UndoAsync();
        Assert.Equal("Swing", _database.FindTrack(Splanky)!.Genre);
        Assert.Empty(_database.GetTagEdits(Splanky));
    }

    [AvaloniaFact]
    public async Task Songs_the_library_does_not_have_wait_and_Files_always_writes_the_files()
    {
        var window = await WindowAsync();
        window.SaveInto(libraryOnly: true);
        await window.OpenFolderAsync(_incoming);
        await window.Listed;
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.FindControl<Control>("SaveKeys")!.IsVisible);
        Assert.Contains("writes the files", Status(window));
        Select(window, "Savoy");
        Type(window, SongFields.Genre, "Swing");

        window.GoToLibrary();
        await window.Listed;
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.FindControl<Control>("SaveKeys")!.IsVisible);
        Assert.False(window.FindControl<Button>("SaveButton")!.IsEnabled);
        await window.SaveAsync();
        Assert.Contains("GZJam's library doesn't have these songs", Status(window));

        Select(window, "Splanky");
        Type(window, SongFields.Genre, "Lindy hop");
        Assert.Equal("2 songs changed, not saved", window.FindControl<TextBlock>("PendingText")!.Text);
        await window.SaveAsync();
        Assert.Contains("1 song GZJam doesn't have waits: choose Into the files to save it.", Status(window));
        Assert.Equal("Jump", InFile(Path.Combine(_incoming, "new.mp3"), SongFields.Genre));
        Assert.Equal("Swing", InFile(Splanky, SongFields.Genre));

        Press(window, "IntoFilesKey");
        await window.SaveAsync();
        Assert.Equal("Swing", InFile(Path.Combine(_incoming, "new.mp3"), SongFields.Genre));
        Assert.Equal("Swing", InFile(Splanky, SongFields.Genre));   // saved before, and not changed since
    }

    [AvaloniaFact]
    public async Task While_GZJam_is_open_its_library_waits_and_the_choice_is_kept_for_next_time()
    {
        var window = await WindowAsync();
        Press(window, "LibraryOnlyKey");
        Press(window, "LibraryOnlyKey");   // pressed again: still on
        Assert.True(window.FindControl<ToggleButton>("LibraryOnlyKey")!.IsChecked);
        Select(window, "Splanky");
        Type(window, SongFields.Genre, "Lindy hop");
        _gzjamOpen = true;
        window.Tick();
        Assert.False(window.FindControl<Button>("SaveButton")!.IsEnabled);
        await window.SaveAsync();
        Assert.Contains("Close GZJam", Status(window));
        Assert.Empty(_database.GetTagEdits(Splanky));

        _gzjamOpen = false;
        window.Tick();
        await window.SaveAsync();
        Assert.Equal("Lindy hop", _database.GetTagEdits(Splanky)[SongFields.Genre]);
        window.Close();
        Assert.True((await WindowAsync()).ToLibraryOnly);
    }

    [AvaloniaTheory]
    [InlineData("Dark", 1360, 820, false)]
    [InlineData("Light", 1360, 820, true)]
    [InlineData("Dark", 1240, 760, true)]
    [InlineData("Dark", 900, 520, false)]
    [InlineData("Dark", 900, 520, true)]
    public async Task The_keys_fit_beside_Save(string theme, int width, int height, bool albums)
    {
        Avalonia.Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        _database.EditTags([Splanky], new Dictionary<string, string?> { [SongFields.Comment] = "Encore" });
        var window = await WindowAsync();
        (window.Width, window.Height) = (width, height);
        window.SaveInto(libraryOnly: true);
        if (albums)
            window.OpenItem(window.LibraryItems.Single(i => i.Name == "Albums"));
        Dispatcher.UIThread.RunJobs();
        Select(window, "Splanky", "Whirly-Bird");
        Type(window, SongFields.Genre, "Lindy hop");
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName,
            $"only-{(albums ? "albums" : "songs")}-{width}-{theme}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());

        var bar = window.FindControl<DockPanel>("Toolbar")!;
        var keys = (Panel)bar.Children[0];
        double used = keys.Children.Where(c => c.IsVisible).Sum(c => c.DesiredSize.Width + 2);
        double end = albums ? window.FindControl<Control>("OnlyToFix")!.Bounds.Width + 8 : 0;
        Assert.True(used + end <= bar.Bounds.Width, $"{used:0} and {end:0} in {bar.Bounds.Width:0}: "
            + string.Join(", ", keys.Children.Select(c => $"{c.Name ?? "-"} {c.DesiredSize.Width:0}")));
    }
}
