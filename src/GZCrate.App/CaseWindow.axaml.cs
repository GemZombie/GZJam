using Avalonia.Controls;

namespace GZCrate.App;

/// <summary>
/// Fix case (#76): ALL CAPS and all-lowercase tags of the selected songs written properly, every
/// change shown before it's taken. Closes with the changes to take, or null for Cancel.
/// </summary>
public partial class CaseWindow : Window
{
    // Kept while GZCrate is open, offered again next time.
    private static CaseStyle s_style = CaseStyle.Title;
    private static string s_keep = TagTools.KeepWords;
    private static bool s_onlyShouting = true;
    private static readonly HashSet<string> s_fields =
        [GZJam.Library.SongFields.Title, GZJam.Library.SongFields.Artist, GZJam.Library.SongFields.Album, GZJam.Library.SongFields.AlbumArtist];

    private readonly IReadOnlyList<SongRow> _songs = [];
    private readonly FieldChoice _fields = new(s_fields);
    private readonly bool _forRecipe;

    public CaseWindow() => InitializeComponent();

    /// <summary>On these songs; with <paramref name="recipe"/>, choosing a recipe's step (its choices to start from).</summary>
    internal CaseWindow(IReadOnlyList<SongRow> songs, RecipeStep? recipe = null) : this()
    {
        _songs = songs;
        if (recipe is not null)
            _fields = new FieldChoice(recipe.Fields);
        Title = songs.Count == 1 ? "Fix case of 1 song's tags" : $"Fix case of {songs.Count:N0} songs' tags";
        FieldBoxes.ItemsSource = _fields.Boxes(ShowChanges);
        StyleBox.SelectedIndex = (int)s_style;
        KeepBox.Text = s_keep;
        OnlyShouting.IsChecked = s_onlyShouting;
        if (recipe is not null)
        {
            StyleBox.SelectedIndex = (int)recipe.Style;
            KeepBox.Text = recipe.KeepWords;
            OnlyShouting.IsChecked = recipe.OnlyShouting;
            _forRecipe = true;
            TakeButton.Content = "Use in recipe";
        }
        StyleBox.SelectionChanged += (_, _) => ShowChanges();
        KeepBox.TextChanged += (_, _) => ShowChanges();
        OnlyShouting.IsCheckedChanged += (_, _) => ShowChanges();
        CancelButton.Click += (_, _) => Close(null);
        TakeButton.Click += (_, _) => Use();
        ShowChanges();
    }

    /// <summary>The changes for the choices as they are (tests read them).</summary>
    internal IReadOnlyList<TagChange> Changes { get; private set; } = [];

    internal CaseStyle Style => StyleBox.SelectedIndex is >= 0 and <= 3 ? (CaseStyle)StyleBox.SelectedIndex : CaseStyle.Title;

    internal void ShowChanges()
    {
        Changes = TagTools.FixCase(_songs, _fields.Chosen, Style, OnlyShouting.IsChecked == true, KeepBox.Text ?? "");
        Preview.ItemsSource = Previews.Grouped(Changes, c => c.Song.Path);
        SummaryText.Text = FieldChoice.Summary(Changes, _songs.Count, _fields.Chosen.Count == 0 ? "Tick the tags to fix." : null);
        TakeButton.IsEnabled = _forRecipe ? CanUseInRecipe : Changes.Count > 0;
    }

    private bool CanUseInRecipe => _fields.Chosen.Count > 0;

    /// <summary>The choices as a recipe's step.</summary>
    internal RecipeStep Step => new()
    {
        Kind = StepKind.FixCase,
        Fields = TagTools.TextFields.Where(_fields.Chosen.Contains).ToList(),
        Style = Style,
        OnlyShouting = OnlyShouting.IsChecked == true,
        KeepWords = KeepBox.Text ?? "",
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
        s_style = Style;
        s_keep = KeepBox.Text ?? TagTools.KeepWords;
        s_onlyShouting = OnlyShouting.IsChecked == true;
        s_fields.Clear();
        s_fields.UnionWith(_fields.Chosen);
        Close(Changes);
    }
}

/// <summary>The tags a tool works on, as check boxes, and what the preview's summary says.</summary>
internal sealed class FieldChoice(IEnumerable<string> ticked)
{
    private readonly HashSet<string> _chosen = new(ticked);

    public IReadOnlyCollection<string> Chosen => _chosen;

    public IReadOnlyList<CheckBox> Boxes(Action changed) => TagTools.TextFields.Select(field =>
    {
        var box = new CheckBox
        {
            Content = GZJam.Library.SongFields.Describe(field),
            IsChecked = _chosen.Contains(field),
            Margin = new Avalonia.Thickness(0, 0, 14, 0),
        };
        box.IsCheckedChanged += (_, _) =>
        {
            if (box.IsChecked == true)
                _chosen.Add(field);
            else
                _chosen.Remove(field);
            changed();
        };
        return box;
    }).ToList();

    /// <summary>"12 tags in 9 songs will change · 31 songs stay as they are".</summary>
    public static string Summary(IReadOnlyList<TagChange> changes, int songs, string? problem)
    {
        if (problem is not null)
            return problem;
        if (changes.Count == 0)
            return "Nothing to change.";
        int changed = changes.Select(c => c.Song).Distinct().Count();
        string said = changes.Count == 1 ? "1 tag will change" : $"{changes.Count:N0} tags in {(changed == 1 ? "1 song" : $"{changed:N0} songs")} will change";
        return songs > changed ? $"{said} · {(songs - changed == 1 ? "1 song stays as it is" : $"{songs - changed:N0} songs stay as they are")}" : said;
    }
}
