using Avalonia.Controls;

namespace GZCrate.App;

/// <summary>
/// Tags from file names (#76): the selected songs' file and folder names read by a pattern into
/// their tags, every change shown before it's taken. Closes with the changes to take, or null for
/// Cancel.
/// </summary>
public partial class NamesToTagsWindow : Window
{
    // Kept while GZCrate is open, offered again next time.
    private static string? s_pattern;
    private static bool s_keepTags;

    private readonly IReadOnlyList<SongRow> _songs = [];
    private readonly bool _forRecipe;

    public NamesToTagsWindow() => InitializeComponent();

    /// <summary>On these songs; with <paramref name="recipe"/>, choosing a recipe's step (its choices to start from).</summary>
    internal NamesToTagsWindow(IReadOnlyList<SongRow> songs, RecipeStep? recipe = null) : this()
    {
        _songs = songs;
        Title = songs.Count == 1 ? "Tags from 1 song's file name" : $"Tags from {songs.Count:N0} songs' file names";
        var presets = ((MenuFlyout)PresetsButton.Flyout!).Items;
        foreach (string preset in TagsFromNames.NamePresets)
            presets.Add(Preset(preset));
        presets.Add(new Separator());
        foreach (string preset in TagsFromNames.FolderPresets)
            presets.Add(Preset(preset));
        TagButtons.ItemsSource = TagsFromNames.Tags.Select(t =>
        {
            var button = new Button { Content = t.Label, Margin = new Avalonia.Thickness(0, 0, 4, 0), Padding = new Avalonia.Thickness(8, 2) };
            ToolTip.SetTip(button, t.Tag == "%skip%" ? "Put %skip% in the pattern: anything there is passed over" : $"Put {t.Tag} in the pattern");
            button.Click += (_, _) => Insert(t.Tag);
            return button;
        }).ToList();
        PatternBox.Text = TagsFromNames.Best(songs.Select(s => s.Path).ToList(), s_pattern);
        KeepTags.IsChecked = s_keepTags;
        if (recipe is not null)
        {
            if (recipe.Pattern.Length > 0)
                PatternBox.Text = recipe.Pattern;
            KeepTags.IsChecked = recipe.KeepTags;
            _forRecipe = true;
            TakeButton.Content = "Use in recipe";
        }
        PatternBox.TextChanged += (_, _) => ShowChanges();
        KeepTags.IsCheckedChanged += (_, _) => ShowChanges();
        CancelButton.Click += (_, _) => Close(null);
        TakeButton.Click += (_, _) => Use();
        ShowChanges();
        Opened += (_, _) => PatternBox.Focus();
    }

    /// <summary>The changes for the pattern as it is (tests read them).</summary>
    internal IReadOnlyList<TagChange> Changes { get; private set; } = [];

    /// <summary>The songs whose names don't fit the pattern (tests read them).</summary>
    internal IReadOnlyList<SongRow> NotFit { get; private set; } = [];

    private MenuItem Preset(string pattern)
    {
        var item = new MenuItem { Header = pattern };
        item.Click += (_, _) => PatternBox.Text = pattern;
        return item;
    }

    private void Insert(string tag)
    {
        string text = PatternBox.Text ?? "";
        int at = Math.Clamp(PatternBox.CaretIndex, 0, text.Length);
        PatternBox.Text = text.Insert(at, tag);
        PatternBox.CaretIndex = at + tag.Length;
        PatternBox.Focus();
    }

    internal void ShowChanges()
    {
        string pattern = PatternBox.Text ?? "";
        (Changes, NotFit) = TagsFromNames.Changes(_songs, pattern, KeepTags.IsChecked == true);
        Preview.ItemsSource = Previews.Grouped(Changes, c => c.Song.Path);
        SummaryText.Text = Summary(TagsFromNames.Problem(pattern));
        TakeButton.IsEnabled = _forRecipe ? CanUseInRecipe : Changes.Count > 0;
    }

    private bool CanUseInRecipe => TagsFromNames.Problem(PatternBox.Text ?? "") is null;

    /// <summary>The choices as a recipe's step.</summary>
    internal RecipeStep Step => new()
    {
        Kind = StepKind.TagsFromNames,
        Pattern = PatternBox.Text ?? "",
        KeepTags = KeepTags.IsChecked == true,
    };

    /// <summary>"6 tags in 3 songs will change · 1 already right · 2 names don't fit the pattern, like "Bonus.mp3"".</summary>
    private string Summary(string? problem)
    {
        if (problem is not null)
            return problem;
        int changed = Changes.Select(c => c.Song).Distinct().Count();
        int right = _songs.Count - changed - NotFit.Count;
        var parts = new List<string>
        {
            Changes.Count == 0 ? "Nothing to change"
                : Changes.Count == 1 ? "1 tag will change"
                : $"{Changes.Count:N0} tags in {(changed == 1 ? "1 song" : $"{changed:N0} songs")} will change",
        };
        if (right > 0 && changed > 0)
            parts.Add(right == 1 ? "1 already right" : $"{right:N0} already right");
        if (NotFit.Count > 0)
            parts.Add((NotFit.Count == 1 ? "1 name doesn't fit the pattern" : $"{NotFit.Count:N0} names don't fit the pattern")
                + $", like “{NotFit[0].FileName}”");
        return string.Join(" · ", parts) + (Changes.Count > 0 || NotFit.Count > 0 ? ""
            : KeepTags.IsChecked == true ? ": the songs have these tags already." : ": the tags already say what the names do.");
    }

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
        s_pattern = PatternBox.Text;
        s_keepTags = KeepTags.IsChecked == true;
        Close(Changes);
    }
}
