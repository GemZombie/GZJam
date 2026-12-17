using Avalonia.Controls;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Replace in tags (#76): words found in the selected songs' tags replaced, every change shown
/// before it's taken. Closes with the changes to take, or null for Cancel.
/// </summary>
public partial class ReplaceWindow : Window
{
    // Kept while GZCrate is open, offered again next time.
    private static string s_find = "", s_with = "";
    private static bool s_matchCase, s_wholeWords, s_regex;
    private static readonly HashSet<string> s_fields = [SongFields.Title, SongFields.Artist, SongFields.Album, SongFields.AlbumArtist];

    private readonly IReadOnlyList<SongRow> _songs = [];
    private readonly FieldChoice _fields = new(s_fields);
    private readonly bool _forRecipe;

    public ReplaceWindow() => InitializeComponent();

    /// <summary>On these songs; with <paramref name="recipe"/>, choosing a recipe's step (its choices to start from).</summary>
    internal ReplaceWindow(IReadOnlyList<SongRow> songs, RecipeStep? recipe = null) : this()
    {
        _songs = songs;
        if (recipe is not null)
            _fields = new FieldChoice(recipe.Fields);
        Title = songs.Count == 1 ? "Replace in 1 song's tags" : $"Replace in {songs.Count:N0} songs' tags";
        FieldBoxes.ItemsSource = _fields.Boxes(ShowChanges);
        FindBox.Text = s_find;
        WithBox.Text = s_with;
        MatchCase.IsChecked = s_matchCase;
        WholeWords.IsChecked = s_wholeWords;
        UseRegex.IsChecked = s_regex;
        if (recipe is not null)
        {
            FindBox.Text = recipe.Find;
            WithBox.Text = recipe.With;
            MatchCase.IsChecked = recipe.MatchCase;
            WholeWords.IsChecked = recipe.WholeWords;
            UseRegex.IsChecked = recipe.Regex;
            _forRecipe = true;
            TakeButton.Content = "Use in recipe";
        }
        FindBox.TextChanged += (_, _) => ShowChanges();
        WithBox.TextChanged += (_, _) => ShowChanges();
        MatchCase.IsCheckedChanged += (_, _) => ShowChanges();
        WholeWords.IsCheckedChanged += (_, _) => ShowChanges();
        UseRegex.IsCheckedChanged += (_, _) => ShowChanges();
        CancelButton.Click += (_, _) => Close(null);
        TakeButton.Click += (_, _) => Use();
        ShowChanges();
        Opened += (_, _) =>
        {
            FindBox.Focus();
            FindBox.SelectAll();
        };
    }

    /// <summary>The changes for the choices as they are (tests read them).</summary>
    internal IReadOnlyList<TagChange> Changes { get; private set; } = [];

    internal void ShowChanges()
    {
        string find = FindBox.Text ?? "";
        bool regex = UseRegex.IsChecked == true;
        Changes = TagTools.Replace(_songs, _fields.Chosen, find, WithBox.Text ?? "", MatchCase.IsChecked == true, WholeWords.IsChecked == true, regex);
        Preview.ItemsSource = Previews.Grouped(Changes, c => c.Song.Path);
        string? problem = TagTools.FindProblem(find, regex) ?? (_fields.Chosen.Count == 0 ? "Tick the tags to look in." : null);
        SummaryText.Text = FieldChoice.Summary(Changes, _songs.Count, problem);
        TakeButton.IsEnabled = _forRecipe ? CanUseInRecipe : Changes.Count > 0;
    }

    private bool CanUseInRecipe => _fields.Chosen.Count > 0 && (FindBox.Text ?? "").Length > 0
        && TagTools.FindProblem(FindBox.Text ?? "", UseRegex.IsChecked == true) is null;

    /// <summary>The choices as a recipe's step.</summary>
    internal RecipeStep Step => new()
    {
        Kind = StepKind.Replace,
        Fields = TagTools.TextFields.Where(_fields.Chosen.Contains).ToList(),
        Find = FindBox.Text ?? "",
        With = WithBox.Text ?? "",
        MatchCase = MatchCase.IsChecked == true,
        WholeWords = WholeWords.IsChecked == true,
        Regex = UseRegex.IsChecked == true,
    };

    internal void Use()
    {
        if (_forRecipe)
        {
            if (CanUseInRecipe)
                Close(Step);
            return;
        }
        if (Changes.Count == 0)
            return;
        s_find = FindBox.Text ?? "";
        s_with = WithBox.Text ?? "";
        s_matchCase = MatchCase.IsChecked == true;
        s_wholeWords = WholeWords.IsChecked == true;
        s_regex = UseRegex.IsChecked == true;
        s_fields.Clear();
        s_fields.UnionWith(_fields.Chosen);
        Close(Changes);
    }
}
