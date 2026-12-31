using Avalonia.Controls;

namespace GZCrate.App;

/// <summary>A way to number songs (#588).</summary>
internal enum NumberWay
{
    /// <summary>1, 2, 3 as they're listed: changes to check and save.</summary>
    InOrder,

    /// <summary>What their file names start with: changes to check and save.</summary>
    FromNames,

    /// <summary>The numbers they have, as 01, 02 in the files.</summary>
    TwoDigits,
}

/// <summary>What Track numbers closed with: the way, and every song's step.</summary>
internal sealed record NumberChoice(NumberWay Way, IReadOnlyList<TrackStep> Plan);

/// <summary>
/// Track numbers (#76, #588): the songs numbered as they're listed or from their file names, as changes
/// to save, or the numbers they have written with two digits; every song's change shown first.
/// Closes with the choice to carry out, or null for Cancel.
/// </summary>
public partial class TrackNumbersWindow : Window
{
    // Kept while GZCrate is open, offered again next time.
    private static bool s_fillIn = true;

    private readonly IReadOnlyList<SongRow> _songs = [];
    private readonly PlanWork<TrackStep> _work = new();
    private readonly bool _forRecipe;
    private readonly string? _whyNotWrite;
    private NumberWay _way;

    public TrackNumbersWindow() => InitializeComponent();

    /// <summary>On these songs, in this order; with <paramref name="recipe"/>, choosing a recipe's step (its choices to start from).</summary>
    /// <param name="whyNotWrite">Why the files can't be written now, so two digits can't be; null: they can.</param>
    internal TrackNumbersWindow(IReadOnlyList<SongRow> songs, RecipeStep? recipe = null, string? whyNotWrite = null) : this()
    {
        (_songs, _whyNotWrite) = (songs, whyNotWrite);
        Title = songs.Count == 1 ? "Track number of 1 song" : $"Track numbers of {songs.Count:N0} songs";
        FillInBox.IsChecked = s_fillIn;
        if (recipe is not null)
        {
            // A recipe numbers and pads in the files, in one step.
            TwoDigitsBox.IsChecked = recipe.TwoDigits;
            FillInBox.IsChecked = recipe.FillIn;
            _forRecipe = true;
            InOrder.IsVisible = FromNames.IsVisible = TwoDigits.IsVisible = false;
            TwoDigitsBox.IsVisible = true;
            WriteButton.Content = "Use in recipe";
        }
        else
            FillInBox.Margin = new(26, 0, 0, 0);   // under the way it belongs to
        foreach (var (way, key) in ((NumberWay, RadioButton)[])[(NumberWay.InOrder, InOrder), (NumberWay.FromNames, FromNames), (NumberWay.TwoDigits, TwoDigits)])
        {
            key.IsCheckedChanged += (_, _) =>
            {
                if (key.IsChecked != true)
                    return;
                _way = way;   // the one before may still be on
                ShowPlan();
            };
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

    /// <summary>What the window closed with; null until it's used.</summary>
    internal NumberChoice? Result { get; private set; }

    /// <summary>How the songs are numbered; choosing another shows what it does.</summary>
    internal NumberWay Way
    {
        get => _forRecipe ? NumberWay.TwoDigits : _way;
        set => (value switch { NumberWay.InOrder => InOrder, NumberWay.FromNames => FromNames, _ => TwoDigits }).IsChecked = true;
    }

    /// <summary>Works out what each song's number would become, and shows it.</summary>
    internal void ShowPlan()
    {
        var way = Way;
        bool twoDigits = !_forRecipe || TwoDigitsBox.IsChecked == true, fillIn = FillInBox.IsChecked == true;
        FillInBox.IsVisible = way == NumberWay.TwoDigits;
        WhatText.Text = way switch
        {
            NumberWay.InOrder => "Each folder starts from 1. To number them another way, sort the songs first: click a column’s heading. Nothing is saved yet: check the numbers, then Save.",
            NumberWay.FromNames => "Songs with no number in their file name keep the one they have. Nothing is saved yet: check the numbers, then Save.",
            _ => (_forRecipe ? "" : "For players that sort by text, and put 10 before 2. It’s written into the files at once, and Undo puts them back. ")
                + "A number another song in the folder has is never given twice. M4A and WMA files keep plain numbers.",
        };
        if (!_forRecipe)
            WriteButton.Content = way == NumberWay.TwoDigits ? "Write" : "Number them";
        WriteButton.IsEnabled = _forRecipe && CanUseInRecipe;
        string? why = _forRecipe && !CanUseInRecipe ? "Choose two digits, numbering the songs that have none, or both." : way == NumberWay.TwoDigits ? _whyNotWrite : null;
        if (why is not null)
        {
            _work.Stop();
            Plan = [];
            ShowSteps();
            SummaryText.Text = why;
            return;
        }
        if (way == NumberWay.TwoDigits)
        {
            _work.Start(_songs, part => TrackNumberJob.Plan(part.Select(s => s.Path).ToList(), twoDigits, fillIn), Show, working => SummaryText.Text = working);
            return;
        }
        _work.Stop();   // no file is read for these
        Show(way == NumberWay.InOrder ? TrackNumberJob.InOrder(_songs) : TrackNumberJob.FromNames(_songs));
    }

    private void Show(IReadOnlyList<TrackStep> plan)
    {
        Plan = plan;
        ShowSteps();
        int changes = Plan.Count(s => s.Outcome == StepOutcome.Changes), right = Plan.Count(s => s.Outcome == StepOutcome.AlreadyRight), stays = Plan.Count - changes - right;
        var parts = new List<string>
        {
            Way == NumberWay.TwoDigits ? changes == 1 ? "1 file will change" : $"{changes:N0} files will change"
                : changes == 1 ? "1 song gets a new number" : $"{changes:N0} songs get a new number",
        };
        if (right > 0)
            parts.Add($"{right:N0} already right");
        if (stays > 0)
            parts.Add($"{stays:N0} stay");
        SummaryText.Text = string.Join(" · ", parts);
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
        s_fillIn = FillInBox.IsChecked == true;
        Result = new NumberChoice(Way, Plan);
        Close(Result);
    }
}
