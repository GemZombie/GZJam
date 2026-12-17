using Avalonia.Controls;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Remove junk (#76): web addresses, download notes, encoder notes, stand-in names and the like
/// taken out of the selected songs' tags, every change shown before it's taken. Closes with the
/// changes to take, or null for Cancel.
/// </summary>
public partial class JunkWindow : Window
{
    // Kept while GZCrate is open, offered again next time.
    private static Junk s_junk = Junk.Usual;
    private static readonly HashSet<string> s_fields =
        [SongFields.Title, SongFields.Artist, SongFields.Album, SongFields.AlbumArtist, SongFields.Genre, SongFields.Comment];

    private readonly IReadOnlyList<SongRow> _songs = [];
    private readonly FieldChoice _fields = new(s_fields);
    private readonly bool _forRecipe;
    private Junk _junk = s_junk;

    public JunkWindow() => InitializeComponent();

    /// <summary>On these songs; with <paramref name="recipe"/>, choosing a recipe's step (its choices to start from).</summary>
    internal JunkWindow(IReadOnlyList<SongRow> songs, RecipeStep? recipe = null) : this()
    {
        _songs = songs;
        if (recipe is not null)
        {
            _fields = new FieldChoice(recipe.Fields);
            _junk = recipe.Junk;
            _forRecipe = true;
            TakeButton.Content = "Use in recipe";
        }
        Title = songs.Count == 1 ? "Remove junk from 1 song's tags" : $"Remove junk from {songs.Count:N0} songs' tags";
        KindBoxes.ItemsSource = JunkTools.Kinds.Select(kind =>
        {
            var box = new CheckBox { Content = kind.Label, IsChecked = _junk.HasFlag(kind.Kind), Margin = new Avalonia.Thickness(0, 0, 14, 0) };
            ToolTip.SetTip(box, kind.Tip);
            box.IsCheckedChanged += (_, _) =>
            {
                _junk = box.IsChecked == true ? _junk | kind.Kind : _junk & ~kind.Kind;
                ShowChanges();
            };
            return box;
        }).ToList();
        FieldBoxes.ItemsSource = _fields.Boxes(ShowChanges);
        CancelButton.Click += (_, _) => Close(null);
        TakeButton.Click += (_, _) => Use();
        ShowChanges();
    }

    /// <summary>The changes for the choices as they are (tests read them).</summary>
    internal IReadOnlyList<TagChange> Changes { get; private set; } = [];

    /// <summary>The kinds of junk ticked.</summary>
    internal Junk Chosen => _junk;

    internal void ShowChanges()
    {
        Changes = JunkTools.Remove(_songs, _fields.Chosen, _junk);
        Preview.ItemsSource = Previews.Grouped(Changes, c => c.Song.Path);
        string? problem = _junk == Junk.None ? "Tick the junk to take out." : _fields.Chosen.Count == 0 ? "Tick the tags to look in." : null;
        SummaryText.Text = FieldChoice.Summary(Changes, _songs.Count, problem);
        TakeButton.IsEnabled = _forRecipe ? CanUseInRecipe : Changes.Count > 0;
    }

    private bool CanUseInRecipe => _fields.Chosen.Count > 0 && _junk != Junk.None;

    /// <summary>The choices as a recipe's step.</summary>
    internal RecipeStep Step => new()
    {
        Kind = StepKind.RemoveJunk,
        Fields = TagTools.TextFields.Where(_fields.Chosen.Contains).ToList(),
        Junk = _junk,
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
        s_junk = _junk;
        s_fields.Clear();
        s_fields.UnionWith(_fields.Chosen);
        Close(Changes);
    }
}
