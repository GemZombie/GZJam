using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// Make MP3 tags the same kind (#76), through GZCrate's window: every file's change shown first,
/// then the files, with the library reading them again, and Undo putting them back.
/// </summary>
public sealed class TagKindTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-tagkinds-").FullName;
    private readonly string _music;
    private readonly string _databasePath;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;

    public TagKindTests()
    {
        _databasePath = Path.Combine(_folder, "library.db");
        _database = new LibraryDatabase(_databasePath);
        _music = Path.Combine(_folder, "Music");
        Directory.CreateDirectory(_music);
        _root = _database.AddRoot(_music);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Mp3(string relative, TestMp3.Tags tags)
    {
        string path = Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));
        TestMp3.Write(path, tags);   // ID3v2.3 and ID3v1, as TagLib# saves them
        return path;
    }

    private static TagLib.TagTypes OnDisk(string path)
    {
        using var file = TagLib.File.Create(path);
        return file.TagTypesOnDisk;
    }

    [AvaloniaFact]
    public async Task The_window_shows_each_change_waits_for_GZJam_changes_the_files_and_Undo_puts_them_back()
    {
        string one = Mp3("Jump/01.mp3", new(Title: "Caldonia", Artist: "Louis Jordan", Album: "Jump", Track: 1));
        string two = Mp3("Jump/02.mp3", new(Title: "Choo Choo Ch'Boogie", Artist: "Louis Jordan", Album: "Jump", Track: 2));
        byte[] oneBefore = File.ReadAllBytes(one), twoBefore = File.ReadAllBytes(two);
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        SqliteConnection.ClearAllPools();

        bool gzjamOpen = true;
        string? shownTitle = null;
        IReadOnlyList<string>? shownNow = null;
        var window = new MainWindow(LibraryStatus.Of(_databasePath), () => gzjamOpen);
        window.ShowTagKinds = kinds =>
        {
            shownTitle = kinds.Title;
            shownNow = kinds.Plan.Select(s => s.Now).ToList();
            Assert.Equal("2 files will change", kinds.FindControl<TextBlock>("SummaryText")!.Text);
            Assert.Equal(["ID3v2.3", "ID3v2.3"], kinds.Plan.Select(s => s.WillBe));
            kinds.Use();
            return Task.FromResult(kinds.Result);
        };
        window.Show();
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;

        await window.MakeTagsOneKindAsync();
        Assert.Equal("Close GZJam to change the tags: GZCrate never changes a file GZJam might be playing.", window.FindControl<TextBlock>("StatusText")!.Text);
        gzjamOpen = false;
        window.Fields.Single(f => f.Field == SongFields.Year).Text = "1946";   // looks at GZJam again, and leaves a change
        await window.MakeTagsOneKindAsync();
        Assert.Equal("Save or revert the changes first: this rewrites the tags in the files.", window.FindControl<TextBlock>("StatusText")!.Text);
        window.Revert();

        await window.MakeTagsOneKindAsync();
        Assert.Equal("Make 2 songs' tags the same kind", shownTitle);
        Assert.Equal(["ID3v2.3 + ID3v1", "ID3v2.3 + ID3v1"], shownNow);
        Assert.Equal("Changed the tags of 2 files. They're ID3v2.3 now, with no ID3v1 or APE tags.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.Equal(TagLib.TagTypes.Id3v2, OnDisk(one));
        Assert.Equal(TagLib.TagTypes.Id3v2, OnDisk(two));
        Assert.Equal(["Caldonia", "Choo Choo Ch'Boogie"], window.Songs.Select(s => s.Title));
        Assert.Equal(new FileInfo(one).Length, _database.FindTrack(one)!.FileSize);   // the library read it again

        await window.UndoAsync();
        Assert.Equal("Put back the tags of 2 files.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.Equal(oneBefore, File.ReadAllBytes(one));
        Assert.Equal(twoBefore, File.ReadAllBytes(two));
        window.Close();
    }

    [AvaloniaFact]
    public void The_choices_change_the_plan_and_files_already_right_are_left_out()
    {
        string old = Mp3("Jump/01.mp3", new(Title: "Caldonia"));
        string right = Path.Combine(_music, "Jump", "02.mp3");
        TestMp3.Write(right);
        using (var file = TagLib.File.Create(right))
        {
            ((TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2, create: true)).Title = "Choo Choo Ch'Boogie";
            file.RemoveTags(TagLib.TagTypes.Id3v1);
            file.Save();
        }
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        var songs = _database.Search(null, cancellationToken: Token).OrderBy(t => t.Path).Select(t => new SongRow(t)).ToList();

        var window = new TagKindsWindow(songs);
        var summary = window.FindControl<TextBlock>("SummaryText")!;
        var preview = window.FindControl<DataGrid>("Preview")!;
        Assert.Equal("1 file will change · 1 already right", summary.Text);
        Assert.Equal([Path.GetFileName(old)], preview.ItemsSource!.Cast<TagKindRow>().Select(r => r.File));

        window.FindControl<CheckBox>("TakeOffOld")!.IsChecked = false;
        Assert.Equal("0 files will change · 2 already right", summary.Text);
        Assert.False(window.FindControl<Button>("ChangeButton")!.IsEnabled);
        window.FindControl<ComboBox>("VersionBox")!.SelectedIndex = 1;
        Assert.Equal(4, window.Version);
        Assert.Equal("2 files will change", summary.Text);
        Assert.Equal(["ID3v2.4 + ID3v1", "ID3v2.4"], window.Plan.Select(s => s.WillBe));

        window.FindControl<CheckBox>("OnlyChanges")!.IsChecked = false;
        Assert.Equal(2, preview.ItemsSource!.Cast<TagKindRow>().Count());
    }
}
