using Avalonia.Controls;

namespace GZCrate.App;

/// <summary>What the Covers window closes with: the job, and the plan for it.</summary>
internal sealed record CoverChoice(CoverTask Task, int Longest, IReadOnlyList<CoverStep> Steps);

/// <summary>
/// Covers (#76): the folder's picture put into every song chosen, or a song's cover saved as the
/// folder's picture, or covers too big made smaller; every file's change shown before anything
/// is written. Closes with the choice to carry out, or null for Cancel.
/// </summary>
public partial class CoversWindow : Window
{
    // Kept while GZCrate is open, offered again next time.
    private static CoverTask s_task = CoverTask.IntoSongs;
    private static bool s_replace;
    private static int s_longest = 1000;

    private readonly IReadOnlyList<SongRow> _songs = [];
    private readonly PlanWork<CoverStep> _work = new();
    private readonly bool _forRecipe;

    public CoversWindow() => InitializeComponent();

    /// <summary>On these songs; with <paramref name="recipe"/>, choosing a recipe's step (its choices to start from).</summary>
    internal CoversWindow(IReadOnlyList<SongRow> songs, RecipeStep? recipe = null) : this()
    {
        _songs = songs;
        Title = songs.Count == 1 ? "Covers of 1 song" : $"Covers of {songs.Count:N0} songs";
        SizeBox.ItemsSource = CoverImages.Sizes.Select(s => $"{s:N0} px").ToList();
        SizeBox.SelectedIndex = Math.Max(0, CoverImages.Sizes.ToList().IndexOf(s_longest));
        TaskBox.SelectedIndex = (int)s_task;
        ReplaceCovers.IsChecked = s_replace;
        if (recipe is not null)
        {
            SizeBox.SelectedIndex = Math.Max(0, CoverImages.Sizes.ToList().IndexOf(recipe.Longest));
            TaskBox.SelectedIndex = (int)recipe.CoverTask;
            ReplaceCovers.IsChecked = recipe.ReplaceCovers;
            _forRecipe = true;
        }
        TaskBox.SelectionChanged += (_, _) => ShowPlan();
        ReplaceCovers.IsCheckedChanged += (_, _) => ShowPlan();
        SizeBox.SelectionChanged += (_, _) => ShowPlan();
        OnlyChanges.IsCheckedChanged += (_, _) => ShowSteps();
        CancelButton.Click += (_, _) => Close(null);
        ChangeButton.Click += (_, _) => Use();
        Closed += (_, _) => _work.Stop();
        ShowPlan();
    }

    /// <summary>Done when the plan is shown (tests wait on it).</summary>
    internal Task Planned => _work.Ready;

    internal CoverTask Job => TaskBox.SelectedIndex is >= 0 and <= 2 ? (CoverTask)TaskBox.SelectedIndex : CoverTask.IntoSongs;

    internal int Longest => CoverImages.Sizes[Math.Clamp(SizeBox.SelectedIndex, 0, CoverImages.Sizes.Count - 1)];

    /// <summary>The plan for the choices as they are (tests read it).</summary>
    internal IReadOnlyList<CoverStep> Plan { get; private set; } = [];

    /// <summary>The choice the window closed with; null until Change.</summary>
    internal CoverChoice? Result { get; private set; }

    /// <summary>Works out what each file would become, and shows it.</summary>
    internal void ShowPlan()
    {
        var task = Job;
        ReplaceCovers.IsVisible = task == CoverTask.IntoSongs;
        SizeRow.IsVisible = task == CoverTask.Shrink;
        NoteText.Text = task switch
        {
            CoverTask.IntoSongs => "The picture is the one GZJam shows for the folder: cover.jpg, folder.jpg or front.jpg. Only the songs' pictures change, never the music.",
            CoverTask.ToFolder => "Saved as folder.jpg beside the songs, where GZJam and other players look for it. The songs don't change.",
            _ => "Each song's pictures are swapped for smaller copies, which a screen shows just as well. Only the pictures change, never the music.",
        };
        ChangeButton.Content = task == CoverTask.ToFolder ? "Save" : "Change";
        bool replace = ReplaceCovers.IsChecked == true;
        int longest = Longest;
        ChangeButton.IsEnabled = _forRecipe;
        if (_forRecipe)
            ChangeButton.Content = "Use in recipe";
        _work.Start(_songs, part => CoverJob.Plan(part.Select(s => s.Path).ToList(), task, replace, longest),
            plan => Show(plan, task), working => SummaryText.Text = working);
    }

    private void Show(IReadOnlyList<CoverStep> plan, CoverTask task)
    {
        Plan = plan;
        ShowSteps();
        int changes = Plan.Count(s => s.Outcome == CoverOutcome.Changes), right = Plan.Count(s => s.Outcome == CoverOutcome.AlreadyRight);
        var stays = Plan.Where(s => s.Outcome == CoverOutcome.Stays).ToList();
        string what = task == CoverTask.ToFolder ? "folder picture" : "file";
        var parts = new List<string> { changes == 1 ? $"1 {what} will {(task == CoverTask.ToFolder ? "be saved" : "change")}"
            : $"{changes:N0} {what}s will {(task == CoverTask.ToFolder ? "be saved" : "change")}" };
        if (right > 0)
            parts.Add(task == CoverTask.ToFolder ? $"{right:N0} {(right == 1 ? "folder has" : "folders have")} one" : $"{right:N0} already right");
        if (stays.Count > 0)
            parts.Add($"{stays.Count:N0} stay ({Previews.Reasons(stays.Select(s => s.WillBe.Replace("Stays: ", "", StringComparison.Ordinal)))})");
        SummaryText.Text = string.Join(" · ", parts);
        ChangeButton.IsEnabled = _forRecipe || changes > 0;
    }

    private static bool CanUseInRecipe => true;

    /// <summary>The choices as a recipe's step.</summary>
    internal RecipeStep Step => new() { Kind = StepKind.Covers, CoverTask = Job, ReplaceCovers = ReplaceCovers.IsChecked == true, Longest = Longest };

    private void ShowSteps() =>
        Preview.ItemsSource = Previews.Grouped(OnlyChanges.IsChecked == true ? Plan.Where(s => s.Outcome == CoverOutcome.Changes).ToList() : Plan, s => s.Path);

    internal void Use()
    {
        if (_forRecipe)
        {
            if (CanUseInRecipe)
                Close(Step);
            return;
        }
        if (_work.Busy || !Plan.Any(s => s.Outcome == CoverOutcome.Changes))
            return;
        s_task = Job;
        s_replace = ReplaceCovers.IsChecked == true;
        s_longest = Longest;
        Result = new CoverChoice(Job, Longest, Plan);
        Close(Result);
    }
}
