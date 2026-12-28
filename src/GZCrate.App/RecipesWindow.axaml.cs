using Avalonia.Controls;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Recipes (#76): tools and the choices made in them, saved by name and run in one go on new
/// music, like Mp3tag's action groups without writing them. A step is chosen in its tool's own
/// window, on the songs selected, so its preview shows what the choices do. Every change is
/// saved at once.
/// </summary>
public partial class RecipesWindow : Window
{
    private readonly List<Recipe> _recipes = [];
    private readonly IReadOnlyList<SongRow> _songs = [];
    private readonly IReadOnlyList<LibraryRoot> _roots = [];
    private readonly string _file = "";
    private bool _showing;

    private readonly string _renameFile = "";   // the pattern last renamed with, to start from

    public RecipesWindow() => InitializeComponent();

    /// <summary>The recipes in <paramref name="file"/>; steps are tried on <paramref name="songs"/>.</summary>
    internal RecipesWindow(List<Recipe> recipes, string file, IReadOnlyList<SongRow> songs, IReadOnlyList<LibraryRoot> roots, string renameFile = "") : this()
    {
        _renameFile = renameFile;
        _recipes = recipes;
        _file = file;
        _songs = songs;
        _roots = roots;
        ShowTool = window => window.ShowDialog<RecipeStep?>(this);
        var add = ((MenuFlyout)AddButton.Flyout!).Items;
        foreach (var kind in Enum.GetValues<StepKind>())
        {
            var item = new MenuItem { Header = RecipeStep.NameOf(kind) + "…" };
            item.Click += async (_, _) => await AddAsync(kind);
            add.Add(item);
        }
        RecipeList.ItemsSource = _recipes;
        RecipeList.SelectionChanged += (_, _) => ShowRecipe();
        StepList.SelectionChanged += (_, _) => ShowButtons();
        StepList.DoubleTapped += async (_, _) => await ChangeAsync();
        NameBox.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                Rename();   // at once: TextChanged comes later, after another recipe may be showing
        };
        NewButton.Click += (_, _) => New();
        DeleteButton.Click += (_, _) => Delete();
        ChangeButton.Click += async (_, _) => await ChangeAsync();
        UpButton.Click += (_, _) => Move(-1);
        DownButton.Click += (_, _) => Move(1);
        RemoveButton.Click += (_, _) => Remove();
        CloseButton.Click += (_, _) => Close();
        RecipeList.SelectedIndex = _recipes.Count > 0 ? 0 : -1;
        ShowRecipe();
    }

    /// <summary>Shows a tool's window to choose a step; tests answer it themselves.</summary>
    internal Func<Window, Task<RecipeStep?>> ShowTool { get; set; } = _ => Task.FromResult<RecipeStep?>(null);

    /// <summary>Why the recipes couldn't be saved last, or null.</summary>
    internal string? SaveProblem { get; private set; }

    private Recipe? Chosen => RecipeList.SelectedItem as Recipe;

    /// <summary>The tool's window for a step, its choices filled in.</summary>
    internal Window ToolFor(RecipeStep step) => step.Kind switch
    {
        StepKind.FixCase => new CaseWindow(_songs, step),
        StepKind.Replace => new ReplaceWindow(_songs, step),
        StepKind.RemoveJunk => new JunkWindow(_songs, step),
        StepKind.TagsFromNames => new NamesToTagsWindow(_songs, step),
        StepKind.TagKinds => new TagKindsWindow(_songs, step),
        StepKind.TrackNumbers => new TrackNumbersWindow(_songs, step),
        StepKind.Covers => new CoversWindow(_songs, step),
        StepKind.BpmAndHearts => new GZJamDataWindow(_songs, step),
        _ => new RenameWindow(_songs, _roots, _renameFile, recipe: step),
    };

    /// <summary>A new step's choices to start from: those its tool's window starts with too.</summary>
    private RecipeStep Fresh(StepKind kind) => kind switch
    {
        StepKind.FixCase => new() { Kind = kind, Fields = [SongFields.Title, SongFields.Artist, SongFields.Album, SongFields.AlbumArtist] },
        StepKind.Replace => new() { Kind = kind, Fields = [SongFields.Title, SongFields.Artist, SongFields.Album, SongFields.AlbumArtist] },
        StepKind.RemoveJunk => new() { Kind = kind, Fields = [SongFields.Title, SongFields.Artist, SongFields.Album, SongFields.AlbumArtist, SongFields.Genre, SongFields.Comment] },
        StepKind.Rename => new() { Kind = kind, Pattern = KeptSettings.Load<RenameSettings>(_renameFile).Pattern },
        _ => new() { Kind = kind },
    };

    private void ShowRecipe()
    {
        var recipe = Chosen;
        _showing = true;
        NameBox.Text = recipe?.Name ?? "";
        _showing = false;
        RecipePane.IsEnabled = recipe is not null;
        DeleteButton.IsEnabled = recipe is not null;
        StepList.ItemsSource = recipe?.Steps.ToList();
        ShowButtons();
    }

    private void ShowButtons()
    {
        var recipe = Chosen;
        int at = StepList.SelectedIndex;
        bool step = recipe is not null && at >= 0 && at < recipe.Steps.Count;
        ChangeButton.IsEnabled = RemoveButton.IsEnabled = step;
        UpButton.IsEnabled = step && at > 0 && recipe!.Steps[at - 1].Phase == recipe.Steps[at].Phase;
        DownButton.IsEnabled = step && at < recipe!.Steps.Count - 1 && recipe.Steps[at + 1].Phase == recipe.Steps[at].Phase;
    }

    private void ShowSteps(Recipe recipe, RecipeStep? select)
    {
        StepList.ItemsSource = recipe.Steps.ToList();
        StepList.SelectedIndex = select is null ? -1 : recipe.Steps.IndexOf(select);
        ShowButtons();
        Save();
    }

    internal void New()
    {
        string name = "New recipe";
        for (int n = 2; _recipes.Any(r => r.Name == name); n++)
            name = $"New recipe {n}";
        var recipe = new Recipe { Name = name };
        _recipes.Add(recipe);
        RecipeList.ItemsSource = null;
        RecipeList.ItemsSource = _recipes;
        RecipeList.SelectedItem = recipe;
        Save();
        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void Delete()
    {
        if (Chosen is not { } recipe)
            return;
        int at = _recipes.IndexOf(recipe);
        _recipes.Remove(recipe);
        RecipeList.ItemsSource = null;
        RecipeList.ItemsSource = _recipes;
        RecipeList.SelectedIndex = Math.Min(at, _recipes.Count - 1);
        Save();
    }

    private void Rename()
    {
        if (_showing || Chosen is not { } recipe)
            return;
        recipe.Name = NameBox.Text?.Trim() is { Length: > 0 } name ? name : "Recipe";
        Save();
    }

    /// <summary>Adds a step, chosen in its tool's window (tests call it).</summary>
    internal async Task AddAsync(StepKind kind)
    {
        if (Chosen is not { } recipe || await ShowTool(ToolFor(Fresh(kind))) is not { } step)
            return;
        recipe.Steps.Add(step);
        recipe.Sort();
        ShowSteps(recipe, step);
    }

    /// <summary>Changes the selected step in its tool's window (tests call it).</summary>
    internal async Task ChangeAsync()
    {
        if (Chosen is not { } recipe || StepList.SelectedItem is not RecipeStep old || await ShowTool(ToolFor(old)) is not { } step)
            return;
        recipe.Steps[recipe.Steps.IndexOf(old)] = step;
        ShowSteps(recipe, step);
    }

    private void Move(int by)
    {
        if (Chosen is not { } recipe || StepList.SelectedItem is not RecipeStep step)
            return;
        int at = recipe.Steps.IndexOf(step), to = at + by;
        if (to < 0 || to >= recipe.Steps.Count || recipe.Steps[to].Phase != step.Phase)
            return;
        (recipe.Steps[at], recipe.Steps[to]) = (recipe.Steps[to], recipe.Steps[at]);
        ShowSteps(recipe, step);
    }

    private void Remove()
    {
        if (Chosen is not { } recipe || StepList.SelectedItem is not RecipeStep step)
            return;
        recipe.Steps.Remove(step);
        ShowSteps(recipe, null);
    }

    private void Save() => SaveProblem = RecipeBook.Save(_file, _recipes);
}
