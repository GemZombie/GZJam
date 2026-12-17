using Avalonia.Controls;
using Avalonia.Threading;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Rename files from tags (#332): a pattern, and every song's new name shown before anything
/// changes. Closes with the plan to carry out, or null for Cancel.
/// </summary>
public partial class RenameWindow : Window
{
    /// <summary>The last pattern used, offered again next time (while GZCrate is open).</summary>
    internal static string LastPattern { get; set; } = FileNamePattern.Presets[0];

    private readonly IReadOnlyList<SongRow> _songs = [];
    private readonly IReadOnlyList<LibraryRoot> _roots = [];
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly PlanWork<RenameStep> _work = new();
    private readonly bool _forRecipe;

    public RenameWindow() => InitializeComponent();

    /// <summary>On these songs; with <paramref name="recipe"/>, choosing a recipe's step (its choices to start from).</summary>
    internal RenameWindow(IReadOnlyList<SongRow> songs, IReadOnlyList<LibraryRoot> roots, RecipeStep? recipe = null) : this()
    {
        _songs = songs;
        _roots = roots;
        Title = songs.Count == 1 ? "Rename 1 file from its tags" : $"Rename {songs.Count:N0} files from their tags";
        foreach (string preset in FileNamePattern.Presets)
        {
            var item = new MenuItem { Header = preset };
            item.Click += (_, _) => PatternBox.Text = preset;
            ((MenuFlyout)PresetsButton.Flyout!).Items.Add(item);
        }
        TagButtons.ItemsSource = FileNamePattern.Tags.Select(t =>
        {
            var button = new Button { Content = t.Label, Margin = new Avalonia.Thickness(0, 0, 4, 0), Padding = new Avalonia.Thickness(8, 2) };
            ToolTip.SetTip(button, $"Put {t.Tag} in the pattern");
            button.Click += (_, _) => Insert(t.Tag);
            return button;
        }).ToList();
        _typing.Tick += (_, _) => { _typing.Stop(); ShowPlan(); };
        PatternBox.TextChanged += (_, _) => { _typing.Stop(); _typing.Start(); };
        OnlyChanges.IsCheckedChanged += (_, _) => ShowSteps();
        CancelButton.Click += (_, _) => Close(null);
        RenameButton.Click += (_, _) => Use();
        PatternBox.Text = LastPattern;
        if (recipe is not null)
        {
            if (recipe.Pattern.Length > 0)
                PatternBox.Text = recipe.Pattern;
            _forRecipe = true;
            RenameButton.Content = "Use in recipe";
        }
        Closed += (_, _) => _work.Stop();
        ShowPlan();
        Opened += (_, _) => PatternBox.Focus();
    }

    /// <summary>Done when the plan is shown (tests wait on it).</summary>
    internal Task Planned => _work.Ready;

    /// <summary>The plan for the pattern as it is (tests read it).</summary>
    internal IReadOnlyList<RenameStep> Plan { get; private set; } = [];

    /// <summary>The plan the window closed with; null until Rename.</summary>
    internal IReadOnlyList<RenameStep>? Result { get; private set; }

    private void Insert(string tag)
    {
        string text = PatternBox.Text ?? "";
        int at = Math.Clamp(PatternBox.CaretIndex, 0, text.Length);
        PatternBox.Text = text.Insert(at, tag);
        PatternBox.CaretIndex = at + tag.Length;
        PatternBox.Focus();
    }

    /// <summary>Works out the plan for the pattern now in the box, and shows it.</summary>
    internal void ShowPlan()
    {
        string pattern = PatternBox.Text ?? "";
        if (FileNamePattern.Problem(pattern) is { } problem)
        {
            _work.Stop();
            Plan = [];
            ShowSteps();
            SummaryText.Text = problem;
            RenameButton.IsEnabled = false;
            return;
        }
        RenameButton.IsEnabled = _forRecipe;
        var roots = _roots;
        // In one piece: two songs from different folders may be going to the same new name.
        _work.Start(_songs, songs => FileRename.Plan(pattern, songs, roots), Show, working => SummaryText.Text = working, byFolder: false);
    }

    private void Show(IReadOnlyList<RenameStep> plan)
    {
        Plan = plan;
        ShowSteps();
        int moves = Plan.Count(s => s.Moves), right = Plan.Count(s => s.AlreadyRight);
        var stays = Plan.Where(s => s.To is null).ToList();
        var parts = new List<string> { moves == 1 ? "1 will be renamed" : $"{moves:N0} will be renamed" };
        if (right > 0)
            parts.Add($"{right:N0} already right");
        if (stays.Count > 0)
            parts.Add($"{stays.Count:N0} stay ({Previews.Reasons(stays.Select(s => s.Why!))})");
        SummaryText.Text = string.Join(" · ", parts);
        RenameButton.IsEnabled = _forRecipe || moves > 0;
    }

    private bool CanUseInRecipe => FileNamePattern.Problem(PatternBox.Text ?? "") is null;

    /// <summary>The choices as a recipe's step.</summary>
    internal RecipeStep Step => new() { Kind = StepKind.Rename, Pattern = PatternBox.Text ?? "" };

    private void ShowSteps() =>
        Preview.ItemsSource = Previews.Grouped(OnlyChanges.IsChecked == true ? Plan.Where(s => !s.AlreadyRight).ToList() : Plan, s => s.Song.Path);

    internal void Use()
    {
        if (_forRecipe)
        {
            if (CanUseInRecipe)
                Close(Step);
            return;
        }
        if (_work.Busy || !Plan.Any(s => s.Moves))
            return;
        LastPattern = PatternBox.Text ?? LastPattern;
        Result = Plan;
        Close(Plan);
    }
}
