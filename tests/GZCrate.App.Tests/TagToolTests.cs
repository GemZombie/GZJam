using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// Fix case and Replace in tags (#76): the text of many tags at once, every change worked out
/// and shown first, then taken as changes not saved yet.
/// </summary>
public sealed class TagToolTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-tagtools-").FullName;
    private readonly string _music;
    private readonly string _databasePath;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;

    public TagToolTests()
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
        TestMp3.Write(path, tags);
        return path;
    }

    private List<SongRow> Scanned()
    {
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        return _database.Search(null, cancellationToken: Token).OrderBy(t => t.Path).Select(t => new SongRow(t)).ToList();
    }

    private static readonly string[] Titles = [SongFields.Title];

    [Theory]
    [InlineData("THE KID FROM RED BANK", "The Kid from Red Bank")]
    [InlineData("the kid from red bank", "The Kid from Red Bank")]
    [InlineData("DON'T GET AROUND MUCH ANYMORE", "Don't Get Around Much Anymore")]
    [InlineData("'ROUND MIDNIGHT", "'Round Midnight")]
    [InlineData("JUMP-JIVE (LIVE AT THE SAVOY)", "Jump-Jive (Live at the Savoy)")]
    [InlineData("SWING: THE BEST OF", "Swing: The Best Of")]
    [InlineData("A NIGHT IN TUNISIA", "A Night in Tunisia")]
    [InlineData("STOMPIN' AT THE SAVOY - TAKE 2", "Stompin' at the Savoy - Take 2")]
    public void Title_case_capitalizes_words_but_not_the_small_ones_inside(string now, string willBe) =>
        Assert.Equal(willBe, TagTools.Case(now, CaseStyle.Title));

    [Theory]
    [InlineData("THE KID FROM RED BANK", "Sentence", "The kid from red bank")]
    [InlineData("I GOT RHYTHM (LIVE)", "Sentence", "I got rhythm (Live)")]
    [InlineData("Caldonia", "Upper", "CALDONIA")]
    [InlineData("Caldonia", "Lower", "caldonia")]
    public void The_other_styles(string now, string style, string willBe) =>
        Assert.Equal(willBe, TagTools.Case(now, Enum.Parse<CaseStyle>(style)));

    [Fact]
    public void Only_shouting_tags_change_and_words_to_keep_keep_their_spelling()
    {
        Mp3("a.mp3", new(Title: "DJ JAZZY'S AC/DC MEDLEY"));
        Mp3("b.mp3", new(Title: "Hootie Blues", Artist: "Jay McShann"));
        Mp3("c.mp3", new(Title: "lonesome road", Artist: "JAY MCSHANN"));
        var rows = Scanned();

        var changes = TagTools.FixCase(rows, [SongFields.Title, SongFields.Artist], CaseStyle.Title, onlyShouting: true, TagTools.KeepWords);

        Assert.Equal(
            [("DJ JAZZY'S AC/DC MEDLEY", "DJ Jazzy's AC/DC Medley"), ("lonesome road", "Lonesome Road"), ("JAY MCSHANN", "Jay McShann")],
            changes.Select(c => (c.Now!, c.WillBe!)));
        Assert.Equal([SongFields.Title, SongFields.Title, SongFields.Artist], changes.Select(c => c.Field));

        // Without "only shouting", a mixed-case tag changes too, unless it's already right.
        var all = TagTools.FixCase(rows, Titles, CaseStyle.Upper, onlyShouting: false, "");
        Assert.Contains(all, c => c.WillBe == "HOOTIE BLUES");
        Assert.DoesNotContain(all, c => c.Now == "DJ JAZZY'S AC/DC MEDLEY");
    }

    [Fact]
    public void Replace_finds_plain_words_whole_words_and_regular_expressions()
    {
        Mp3("a.mp3", new(Title: "Jumpin' at the Woodside", Artist: "Basie, Count"));
        Mp3("b.mp3", new(Title: "Every Tub", Artist: "Count Basie Orchestra", Comment: "Downloaded from example.com"));
        var rows = Scanned();
        string[] artists = [SongFields.Artist];

        var plain = TagTools.Replace(rows, artists, "basie", "Basie", matchCase: false, wholeWords: false, regex: false);
        Assert.Empty(plain);   // the same once case is ignored: nothing changes

        var orchestra = TagTools.Replace(rows, artists, " Orchestra", "", matchCase: true, wholeWords: false, regex: false);
        Assert.Equal("Count Basie", Assert.Single(orchestra).WillBe);

        var turned = TagTools.Replace(rows, artists, "^(.+), (.+)$", "$2 $1", matchCase: false, wholeWords: false, regex: true);
        Assert.Equal("Count Basie", Assert.Single(turned).WillBe);

        var dollars = TagTools.Replace(rows, Titles, "Woodside", "$1 Woodside", matchCase: false, wholeWords: false, regex: false);
        Assert.Equal("Jumpin' at the $1 Woodside", Assert.Single(dollars).WillBe);

        var whole = TagTools.Replace(rows, Titles, "at", "At", matchCase: true, wholeWords: true, regex: false);
        Assert.Equal("Jumpin' At the Woodside", Assert.Single(whole).WillBe);   // not "Every Tub" or "the"

        var gone = TagTools.Replace(rows, [SongFields.Comment], "Downloaded from example.com", "", matchCase: false, wholeWords: false, regex: false);
        Assert.Null(Assert.Single(gone).WillBe);   // a tag left empty is taken off

        Assert.Equal("Type what to find.", TagTools.FindProblem("", regex: false));
        Assert.StartsWith("That isn't a regular expression", TagTools.FindProblem("(unclosed", regex: true));
        Assert.Empty(TagTools.Replace(rows, Titles, "(unclosed", "", matchCase: false, wholeWords: false, regex: true));
    }

    [AvaloniaFact]
    public async Task The_windows_show_every_change_and_take_them_as_changes_not_saved()
    {
        Mp3("Jump/01.mp3", new(Title: "CALDONIA", Artist: "Jordan, Louis", Album: "Jump"));
        Mp3("Jump/02.mp3", new(Title: "Choo Choo Ch'Boogie", Artist: "Jordan, Louis", Album: "Jump"));
        Scanned();
        SqliteConnection.ClearAllPools();
        var window = new MainWindow(LibraryStatus.Of(_databasePath), () => false);
        string? summary = null;
        window.ShowChanges = shown =>
        {
            IReadOnlyList<TagChange>? result = null;
            switch (shown)
            {
                case CaseWindow fix:
                    Assert.Equal("Fix case of 2 songs' tags", fix.Title);
                    summary = fix.FindControl<TextBlock>("SummaryText")!.Text;
                    result = fix.Changes;
                    fix.Use();
                    break;
                case ReplaceWindow replace:
                    replace.FindControl<TextBox>("FindBox")!.Text = "^(.+), (.+)$";
                    replace.FindControl<TextBox>("WithBox")!.Text = "$2 $1";
                    replace.FindControl<CheckBox>("UseRegex")!.IsChecked = true;
                    Dispatcher.UIThread.RunJobs();
                    replace.ShowChanges();
                    summary = replace.FindControl<TextBlock>("SummaryText")!.Text;
                    result = replace.Changes;
                    replace.Use();
                    break;
            }
            return Task.FromResult(result);
        };
        window.Show();
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;

        await window.FixCaseAsync();
        Assert.Equal("1 tag will change · 1 song stays as it is", summary);
        Assert.Equal("Fixed case: 1 tag in 1 song changed. Not saved yet.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.Equal(["Caldonia", "Choo Choo Ch'Boogie"], window.Songs.Select(s => s.Title));

        await window.ReplaceAsync();
        Assert.Equal("2 tags in 2 songs will change", summary);
        Assert.Equal(["Louis Jordan", "Louis Jordan"], window.Songs.Select(s => s.Artist));
        Assert.All(window.Songs, s => Assert.True(s.IsChanged));

        window.Revert();
        Assert.Equal(["CALDONIA", "Choo Choo Ch'Boogie"], window.Songs.Select(s => s.Title));
        window.Close();
    }
}
