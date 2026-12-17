using Avalonia.Controls;

namespace GZCrate.App;

/// <summary>
/// Track numbers (#76): written with two digits, and songs with none numbered; every file's
/// change shown before anything is written. Closes with the plan to carry out, or null for Cancel.
/// </summary>
public partial class TrackNumbersWindow : Window
{
    // Kept while GZCrate is open, offered again next time.
    private static bool s_twoDigits = true, s_fillIn = true;

    private readonly IReadOnlyList<SongRow> _songs = [];
    private readonly PlanWork<TrackStep> _work = new();
    private readonly bool _forRecipe;

    public TrackNumbersWindow() => InitializeComponent();

    /// <summary>On these songs; with <paramref name="recipe"/>, choosing a recipe's step (its choices to start from).</summary>
    internal TrackNumbersWindow(IReadOnlyList<SongRow> songs, RecipeStep? recipe = null) : this()
    {
        _songs = songs;
        Title = songs.Count == 1 ? "Track number of 1 song" : $"Track numbers of {songs.Count:N0} songs";
        TwoDigitsBox.IsChecked = s_twoDigits;
        FillInBox.IsChecked = s_fillIn;
        if (recipe is not null)
        {
            TwoDigitsBox.IsChecked = recipe.TwoDigits;
            FillInBox.IsChecked = recipe.FillIn;
            _forRecipe = true;
            WriteButton.Content = "Use in recipe";
        }
        TwoDigitsBox.IsCheckedChanged += (_, _) => ShowPlan();
        FillInBox.IsCheckedChanged += (_, _) => ShowPlan();
        OnlyChanges.IsCheckedChanged += (_, _) => ShowSteps();
        CancelButton.Click += (_, _) => Close(null);
        WriteButton.Click += (_, _) => Use();
        Closed += (_, _) => _work.Stop();
        ShowPlan();
    }

    /// <summary>Done when the plan is shown (tests wait on it).</summary>
    internal Task Planned => _work.Ready;

    /// <summary>The plan for the choices as they are (tests read it).</summary>
    internal IReadOnlyList<TrackStep> Plan { get; private set; } = [];

    /// <summary>The plan the window closed with; null until Write.</summary>
    internal IReadOnlyList<TrackStep>? Result { get; private set; }

    /// <summary>Works out what each file would become, and shows it.</summary>
    internal void ShowPlan()
    {
        bool twoDigits = TwoDigitsBox.IsChecked == true, fillIn = FillInBox.IsChecked == true;
        WriteButton.IsEnabled = _forRecipe && CanUseInRecipe;
        if (!twoDigits && !fillIn)
        {
            _work.Stop();
            Show([], false);
            return;
        }
        _work.Start(_songs, part => TrackNumberJob.Plan(part.Select(s => s.Path).ToList(), twoDigits, fillIn),
            plan => Show(plan, true), working => SummaryText.Text = working);
    }

    private void Show(IReadOnlyList<TrackStep> plan, bool chosen)
    {
        Plan = plan;
        ShowSteps();
        int changes = Plan.Count(s => s.Outcome == StepOutcome.Changes), right = Plan.Count(s => s.Outcome == StepOutcome.AlreadyRight);
        var stays = Plan.Where(s => s.Outcome == StepOutcome.Stays).ToList();
        var parts = new List<string> { changes == 1 ? "1 file will change" : $"{changes:N0} files will change" };
        if (right > 0)
            parts.Add($"{right:N0} already right");
        if (stays.Count > 0)
            parts.Add($"{stays.Count:N0} stay");
        SummaryText.Text = chosen ? string.Join(" · ", parts) : "Choose two digits, numbering the songs that have none, or both.";
        WriteButton.IsEnabled = _forRecipe ? CanUseInRecipe : changes > 0;
    }

    private bool CanUseInRecipe => TwoDigitsBox.IsChecked == true || FillInBox.IsChecked == true;

    /// <summary>The choices as a recipe's step.</summary>
    internal RecipeStep Step => new() { Kind = StepKind.TrackNumbers, TwoDigits = TwoDigitsBox.IsChecked == true, FillIn = FillInBox.IsChecked == true };

    private void ShowSteps() =>
        Preview.ItemsSource = Previews.Grouped(OnlyChanges.IsChecked == true ? Plan.Where(s => s.Outcome == StepOutcome.Changes).ToList() : Plan, s => s.Path);

    internal void Use()
    {
        if (_forRecipe)
        {
            if (CanUseInRecipe)
                Close(Step);
            return;
        }
        if (_work.Busy || !Plan.Any(s => s.Outcome == StepOutcome.Changes))
            return;
        s_twoDigits = TwoDigitsBox.IsChecked == true;
        s_fillIn = FillInBox.IsChecked == true;
        Result = Plan;
        Close(Result);
    }
}
