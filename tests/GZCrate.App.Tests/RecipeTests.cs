using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// Recipes (#76): tools and their choices saved by name, kept in a file, run in one go on the
/// songs selected with every change shown first, a rename taking the tags the steps before it
/// made, and Undo putting the files back as they were.
/// </summary>
public sealed class RecipeTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-recipes-").FullName;
    private readonly string _music;
    private readonly string _databasePath;
    private readonly string _recipesFile;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;

    public RecipeTests()
    {
        _databasePath = Path.Combine(_folder, "library.db");
        _recipesFile = Path.Combine(_folder, "settings", "gzcrate-recipes.json");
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

    /// <summary>An MP3 with these tags, its track number as another tagger wrote it ("1").</summary>
    private string Mp3(string relative, TestMp3.Tags tags)
    {
        string path = Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));
        TestMp3.Write(path, tags with { Track = null });
        if (tags.Track is { } track)
        {
            using var file = TagLib.File.Create(path);
            ((TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2)).SetTextFrame("TRCK", track.ToString(System.Globalization.CultureInfo.InvariantCulture));
            file.Save();
        }
        return path;
    }

    private static string? Trck(string path)
    {
        using var file = TagLib.File.Create(path);
        return ((TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2)).GetFrames<TagLib.Id3v2.TextInformationFrame>("TRCK")
            .SelectMany(f => f.Text).FirstOrDefault();
    }

    private static Recipe Tidy() => new()
    {
        Name = "Tidy new music",
        Steps =
        [
            new() { Kind = StepKind.Rename, Pattern = "%track% - %title%" },
            new() { Kind = StepKind.TrackNumbers, TwoDigits = true, FillIn = false },
            new() { Kind = StepKind.FixCase, Fields = [SongFields.Title] },
        ],
    };

    [Fact]
    public void Recipes_are_kept_in_a_file_and_read_back()
    {
        var tidy = Tidy();
        tidy.Steps.Add(new() { Kind = StepKind.Replace, Fields = [SongFields.Artist], Find = "&", With = "and", WholeWords = true });
        tidy.Sort();
        Assert.Equal([StepKind.FixCase, StepKind.Replace, StepKind.TrackNumbers, StepKind.Rename], tidy.Steps.Select(s => s.Kind));

        Assert.Null(RecipeBook.Save(_recipesFile, [tidy, new Recipe { Name = "Empty" }]));
        var back = RecipeBook.Load(_recipesFile);

        Assert.Equal(["Tidy new music", "Empty"], back.Select(r => r.Name));
        Assert.Equal(tidy.Steps.Select(s => s.Sentence), back[0].Steps.Select(s => s.Sentence));
        Assert.Equal(tidy.Steps[1] with { Fields = back[0].Steps[1].Fields }, back[0].Steps[1]);
        Assert.Equal([SongFields.Artist], back[0].Steps[1].Fields);
        Assert.Contains("\"Kind\": \"Replace\"", File.ReadAllText(_recipesFile), StringComparison.Ordinal);   // readable, and safe to reorder

        Assert.Empty(RecipeBook.Load(Path.Combine(_folder, "none.json")));
        File.WriteAllText(_recipesFile, "not json");
        Assert.Empty(RecipeBook.Load(_recipesFile));
    }

    [Fact]
    public void A_step_reads_as_a_sentence()
    {
        Assert.Equal("Fix case of Title: Like This, only where ALL CAPS or all lowercase",
            new RecipeStep { Kind = StepKind.FixCase, Fields = [SongFields.Title], KeepWords = "" }.Sentence);
        Assert.Equal("Replace “&” with “and” in Artist and Album artist, whole words",
            new RecipeStep { Kind = StepKind.Replace, Fields = [SongFields.Artist, SongFields.AlbumArtist], Find = "&", With = "and", WholeWords = true }.Sentence);
        Assert.Equal("Track numbers as 01, 02", new RecipeStep { Kind = StepKind.TrackNumbers, FillIn = false }.Sentence);
        Assert.Equal("Rename files like %track% - %title%", new RecipeStep { Kind = StepKind.Rename, Pattern = "%track% - %title%" }.Sentence);
    }

    [AvaloniaFact]
    public async Task A_recipe_runs_in_one_go_and_Undo_puts_the_files_back()
    {
        string one = Mp3("Jump/track01.mp3", new(Title: "CALDONIA", Artist: "Louis Jordan", Album: "Jump", Track: 1));
        string two = Mp3("Jump/track02.mp3", new(Title: "beware", Artist: "Louis Jordan", Album: "Jump", Track: 2));
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        Assert.Null(RecipeBook.Save(_recipesFile, [Tidy()]));
        SqliteConnection.ClearAllPools();

        bool gzjamOpen = false;
        string? title = null, summary = null;
        IReadOnlyList<string>? steps = null;
        var window = new MainWindow(LibraryStatus.Of(_databasePath), () => gzjamOpen) { RecipesFile = _recipesFile };
        window.ShowRecipeRun = async run =>
        {
            await run.Planned;
            title = run.Title;
            summary = run.FindControl<TextBlock>("SummaryText")!.Text;
            steps = run.Plan!.Said;
            run.Use();
            return run.Result;
        };
        window.Show();
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;
        var recipe = Assert.Single(window.Recipes);
        Assert.Equal(["Tidy new music", "_Make and change recipes…"],
            window.FindControl<MenuItem>("RecipesMenu")!.Items.OfType<MenuItem>().Select(m => m.Header as string));

        gzjamOpen = true;
        window.Fields.Single(f => f.Field == SongFields.Year).Text = "1946";   // looks at GZJam again
        window.Revert();
        await window.RunRecipeAsync(recipe);
        Assert.Equal("Close GZJam to run a recipe: GZCrate never changes a file GZJam might be playing.", window.FindControl<TextBlock>("StatusText")!.Text);
        gzjamOpen = false;
        window.Fields.Single(f => f.Field == SongFields.Year).Text = "1946";
        await window.RunRecipeAsync(recipe);
        Assert.Equal("Save or revert the changes first: this rewrites the tags in the files.", window.FindControl<TextBlock>("StatusText")!.Text);
        window.Revert();

        await window.RunRecipeAsync(recipe);
        Assert.Equal("Tidy new music on 2 songs", title);
        Assert.Equal(
        [
            "Fix case: 2 tags in 2 songs will change",
            "Track numbers as 01, 02: 2 files will change",
            "Rename files from tags: 2 will be renamed",
        ], steps);
        Assert.Equal("6 changes in 2 files", summary);
        Assert.Equal("Ran “Tidy new music”: changed 2 files and renamed 2 files.", window.FindControl<TextBlock>("StatusText")!.Text);
        string newOne = Path.Combine(_music, "Jump", "01 - Caldonia.mp3"), newTwo = Path.Combine(_music, "Jump", "02 - Beware.mp3");
        Assert.Equal(["01 - Caldonia.mp3", "02 - Beware.mp3"], window.Songs.Select(s => s.FileName));   // the case fixed first
        Assert.False(File.Exists(one));
        Assert.Equal(("01", "02"), (Trck(newOne), Trck(newTwo)));
        Assert.Equal("Caldonia", _database.FindTrack(newOne)!.Title);

        await window.UndoAsync();
        Assert.Equal("Put back what “Tidy new music” changed.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.Equal(("1", "2"), (Trck(one), Trck(two)));   // every step undone, the last first
        Assert.False(File.Exists(newOne));
        Assert.Equal(["track01.mp3", "track02.mp3"], window.Songs.Select(s => s.FileName));
        Assert.Equal("CALDONIA", _database.FindTrack(one)!.Title);
        window.Close();
    }

    [Fact]
    public void Jobs_one_after_another_on_a_file_are_undone_byte_for_byte()
    {
        string one = Mp3("Jump/track01.mp3", new(Title: "Caldonia", Artist: "Louis Jordan", Album: "Jump", Track: 1));
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        byte[] before = File.ReadAllBytes(one);
        var songs = _database.Search(null, cancellationToken: Token).Select(t => new SongRow(t)).ToList();
        var recipe = new Recipe
        {
            Name = "Files",
            Steps = [new() { Kind = StepKind.TrackNumbers, FillIn = false }, new() { Kind = StepKind.TagKinds, Version = 4 }],
        };

        var plan = RecipePlan.Of(recipe, songs, _database.GetRoots());
        Assert.Equal(2, plan.Work);
        using var job = RecipeJob.Run(_database, plan, _database.GetRoots(), stop: Token);
        Assert.Empty(job.NotChanged);
        Assert.Equal("01", Trck(one));
        using (var file = TagLib.File.Create(one))
            Assert.Equal(4, ((TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2)).Version);

        Assert.Empty(job.Undo());
        Assert.Equal(before, File.ReadAllBytes(one));   // the later job first, then the one before it
    }

    [AvaloniaFact]
    public async Task A_recipe_with_nothing_to_do_says_so_and_writes_nothing()
    {
        string one = Mp3("Jump/01 - Caldonia.mp3", new(Title: "Caldonia", Artist: "Louis Jordan", Album: "Jump", Track: 1));
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        using (var file = TagLib.File.Create(one))
        {
            ((TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2)).SetTextFrame("TRCK", "01");
            file.Save();
        }
        byte[] before = File.ReadAllBytes(one);
        SqliteConnection.ClearAllPools();

        string? summary = null;
        bool canRun = true;
        var window = new MainWindow(LibraryStatus.Of(_databasePath), () => false);
        window.ShowRecipeRun = async run =>
        {
            await run.Planned;
            summary = run.FindControl<TextBlock>("SummaryText")!.Text;
            canRun = run.FindControl<Button>("RunButton")!.IsEnabled;
            run.Use();
            return run.Result;
        };
        window.Show();
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;

        await window.RunRecipeAsync(Tidy());
        Assert.Equal("Nothing to change: the songs are as the recipe would make them.", summary);
        Assert.False(canRun);
        Assert.Equal(before, File.ReadAllBytes(one));

        await window.RunRecipeAsync(new Recipe { Name = "Nothing yet" });
        Assert.Equal("“Nothing yet” has no steps yet: add them in Tools › Recipes › Make and change recipes.", window.FindControl<TextBlock>("StatusText")!.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_recipe_window_makes_recipes_from_the_tools_own_windows()
    {
        Mp3("Jump/track01.mp3", new(Title: "CALDONIA", Artist: "Louis Jordan", Album: "Jump", Track: 1));
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        SqliteConnection.ClearAllPools();

        var window = new MainWindow(LibraryStatus.Of(_databasePath), () => false) { RecipesFile = _recipesFile };
        var shown = new List<string>();
        window.ShowRecipes = async recipes =>
        {
            recipes.ShowTool = tool =>
            {
                shown.Add(tool.Title ?? "");
                switch (tool)
                {
                    case CaseWindow fix:
                        Assert.Equal("Use in recipe", fix.FindControl<Button>("TakeButton")!.Content);
                        fix.FindControl<ComboBox>("StyleBox")!.SelectedIndex = (int)CaseStyle.Sentence;
                        fix.Use();
                        return Task.FromResult<RecipeStep?>(fix.Step);
                    case RenameWindow rename:
                        rename.FindControl<TextBox>("PatternBox")!.Text = "%artist% - %title%";
                        rename.Use();
                        return Task.FromResult<RecipeStep?>(rename.Step);
                    default:
                        return Task.FromResult<RecipeStep?>(null);   // Cancel
                }
            };
            recipes.New();
            recipes.FindControl<TextBox>("NameBox")!.Text = "Swing night";
            await recipes.AddAsync(StepKind.Rename);
            await recipes.AddAsync(StepKind.FixCase);
            await recipes.AddAsync(StepKind.Covers);   // canceled: no step
            recipes.New();
            Assert.Null(recipes.SaveProblem);
        };
        window.Show();
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;

        await window.MakeRecipesAsync();
        Assert.Equal(3, shown.Count);
        Assert.Equal(["Swing night", "New recipe"], window.Recipes.Select(r => r.Name));
        var saved = RecipeBook.Load(_recipesFile);
        Assert.Equal(["Swing night", "New recipe"], saved.Select(r => r.Name));
        Assert.Equal([StepKind.FixCase, StepKind.Rename], saved[0].Steps.Select(s => s.Kind));   // in the order they run
        Assert.Equal(CaseStyle.Sentence, saved[0].Steps[0].Style);
        Assert.Equal("%artist% - %title%", saved[0].Steps[1].Pattern);
        Assert.Equal(["Swing night", "New recipe", "_Make and change recipes…"],
            ((MenuFlyout)window.FindControl<Button>("RecipesButton")!.Flyout!).Items.OfType<MenuItem>().Select(m => m.Header as string));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Every_tool_gives_a_step_with_no_songs_selected()
    {
        var recipes = new List<Recipe>();
        var editor = new RecipesWindow(recipes, _recipesFile, [], []);
        editor.ShowTool = tool =>
        {
            RecipeStep? step = tool switch
            {
                CaseWindow w => Take(w.Use, () => w.Step),
                ReplaceWindow w => Take(() => { w.FindControl<TextBox>("FindBox")!.Text = "&"; w.Use(); }, () => w.Step),
                JunkWindow w => Take(w.Use, () => w.Step),
                NamesToTagsWindow w => Take(w.Use, () => w.Step),
                TagKindsWindow w => Take(w.Use, () => w.Step),
                TrackNumbersWindow w => Take(w.Use, () => w.Step),
                CoversWindow w => Take(w.Use, () => w.Step),
                GZJamDataWindow w => Take(w.Use, () => w.Step),
                RenameWindow w => Take(w.Use, () => w.Step),
                _ => null,
            };
            return Task.FromResult(step);
        };
        editor.New();
        foreach (var kind in Enum.GetValues<StepKind>())
            await editor.AddAsync(kind);

        Assert.Equal(Enum.GetValues<StepKind>(), recipes[0].Steps.Select(s => s.Kind));
        Assert.Equal(Enum.GetValues<StepKind>(), RecipeBook.Load(_recipesFile)[0].Steps.Select(s => s.Kind));
    }

    private static RecipeStep Take(Action use, Func<RecipeStep> step)
    {
        use();
        return step();
    }
}
