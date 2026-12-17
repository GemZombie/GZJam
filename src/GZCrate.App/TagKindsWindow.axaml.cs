using Avalonia.Controls;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>One file in the preview: its name, its kinds of tag now, and what they'll be.</summary>
internal sealed record TagKindRow(TagKindStep Step)
{
    public string File => Path.GetFileName(Step.Path);
    public string Folder => Previews.FolderOf(Step.Path);
    public string Now => Step.Now;
    public string WillBe => Step.WillBe;
}

/// <summary>
/// Make MP3 tags the same kind (#76): one ID3 version in every MP3 selected, the old ID3v1 and
/// APE tags taken off, and every file's change shown before anything is written. Closes with
/// the choice to carry out, or null for Cancel.
/// </summary>
public partial class TagKindsWindow : Window
{
    // Kept while GZCrate is open, offered again next time.
    private static int s_version = 3;
    private static bool s_takeOffOld = true;

    private readonly IReadOnlyList<SongRow> _songs = [];
    private readonly PlanWork<TagKindStep> _work = new();
    private readonly bool _forRecipe;

    public TagKindsWindow() => InitializeComponent();

    /// <summary>On these songs; with <paramref name="recipe"/>, choosing a recipe's step (its choices to start from).</summary>
    internal TagKindsWindow(IReadOnlyList<SongRow> songs, RecipeStep? recipe = null) : this()
    {
        _songs = songs;
        Title = songs.Count == 1 ? "Make 1 song's tags the same kind" : $"Make {songs.Count:N0} songs' tags the same kind";
        VersionBox.SelectedIndex = s_version == 4 ? 1 : 0;
        TakeOffOld.IsChecked = s_takeOffOld;
        if (recipe is not null)
        {
            VersionBox.SelectedIndex = recipe.Version == 4 ? 1 : 0;
            TakeOffOld.IsChecked = recipe.TakeOffOld;
            _forRecipe = true;
            ChangeButton.Content = "Use in recipe";
        }
        VersionBox.SelectionChanged += (_, _) => ShowPlan();
        TakeOffOld.IsCheckedChanged += (_, _) => ShowPlan();
        OnlyChanges.IsCheckedChanged += (_, _) => ShowSteps();
        CancelButton.Click += (_, _) => Close(null);
        ChangeButton.Click += (_, _) => Use();
        Closed += (_, _) => _work.Stop();
        ShowPlan();
    }

    /// <summary>Done when the plan is shown (tests wait on it).</summary>
    internal Task Planned => _work.Ready;

    /// <summary>The ID3v2 version chosen: 3 or 4.</summary>
    internal int Version => VersionBox.SelectedIndex == 1 ? 4 : 3;

    /// <summary>The plan for the choices as they are (tests read it).</summary>
    internal IReadOnlyList<TagKindStep> Plan { get; private set; } = [];

    /// <summary>The choice the window closed with; null until Change.</summary>
    internal TagKindChoice? Result { get; private set; }

    /// <summary>Works out what each file would become, and shows it.</summary>
    internal void ShowPlan()
    {
        bool takeOff = TakeOffOld.IsChecked == true;
        int version = Version;
        ChangeButton.IsEnabled = _forRecipe;
        _work.Start(_songs, part => part.Select(s => Mp3TagKinds.Plan(s.Path, version, takeOff)).ToList(), Show, working => SummaryText.Text = working);
    }

    private void Show(IReadOnlyList<TagKindStep> plan)
    {
        Plan = plan;
        ShowSteps();
        int changes = Plan.Count(s => s.Outcome == TagKindOutcome.Changes), right = Plan.Count(s => s.Outcome == TagKindOutcome.AlreadyRight);
        var stays = Plan.Where(s => s.Outcome == TagKindOutcome.Stays).ToList();
        var parts = new List<string> { changes == 1 ? "1 file will change" : $"{changes:N0} files will change" };
        if (right > 0)
            parts.Add($"{right:N0} already right");
        if (stays.Count > 0)
            parts.Add($"{stays.Count:N0} stay ({Previews.Reasons(stays.Select(s => s.WillBe.Replace("Stays: ", "", StringComparison.Ordinal)))})");
        SummaryText.Text = string.Join(" · ", parts);
        ChangeButton.IsEnabled = _forRecipe || changes > 0;
    }

    private static bool CanUseInRecipe => true;

    /// <summary>The choices as a recipe's step.</summary>
    internal RecipeStep Step => new() { Kind = StepKind.TagKinds, Version = Version, TakeOffOld = TakeOffOld.IsChecked == true };

    private void ShowSteps() =>
        Preview.ItemsSource = Previews.Grouped((OnlyChanges.IsChecked == true ? Plan.Where(s => s.Outcome == TagKindOutcome.Changes) : Plan)
            .Select(s => new TagKindRow(s)).ToList(), r => r.Step.Path);

    internal void Use()
    {
        if (_forRecipe)
        {
            if (CanUseInRecipe)
                Close(Step);
            return;
        }
        if (_work.Busy || !Plan.Any(s => s.Outcome == TagKindOutcome.Changes))
            return;
        s_version = Version;
        s_takeOffOld = TakeOffOld.IsChecked == true;
        Result = new TagKindChoice(Version, s_takeOffOld, Plan);
        Close(Result);
    }
}
