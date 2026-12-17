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

    public TrackNumbersWindow() => InitializeComponent();

    internal TrackNumbersWindow(IReadOnlyList<SongRow> songs) : this()
    {
        _songs = songs;
        Title = songs.Count == 1 ? "Track number of 1 song" : $"Track numbers of {songs.Count:N0} songs";
        TwoDigitsBox.IsChecked = s_twoDigits;
        FillInBox.IsChecked = s_fillIn;
        TwoDigitsBox.IsCheckedChanged += (_, _) => ShowPlan();
        FillInBox.IsCheckedChanged += (_, _) => ShowPlan();
        OnlyChanges.IsCheckedChanged += (_, _) => ShowSteps();
        CancelButton.Click += (_, _) => Close(null);
        WriteButton.Click += (_, _) => Use();
        ShowPlan();
    }

    /// <summary>The plan for the choices as they are (tests read it).</summary>
    internal IReadOnlyList<TrackStep> Plan { get; private set; } = [];

    /// <summary>The plan the window closed with; null until Write.</summary>
    internal IReadOnlyList<TrackStep>? Result { get; private set; }

    /// <summary>Works out what each file would become, and shows it.</summary>
    internal void ShowPlan()
    {
        bool twoDigits = TwoDigitsBox.IsChecked == true, fillIn = FillInBox.IsChecked == true;
        Plan = twoDigits || fillIn ? TrackNumberJob.Plan(_songs.Select(s => s.Path).ToList(), twoDigits, fillIn) : [];
        ShowSteps();
        int changes = Plan.Count(s => s.Outcome == StepOutcome.Changes), right = Plan.Count(s => s.Outcome == StepOutcome.AlreadyRight);
        var stays = Plan.Where(s => s.Outcome == StepOutcome.Stays).ToList();
        var parts = new List<string> { changes == 1 ? "1 file will change" : $"{changes:N0} files will change" };
        if (right > 0)
            parts.Add($"{right:N0} already right");
        if (stays.Count > 0)
            parts.Add($"{stays.Count:N0} stay");
        SummaryText.Text = twoDigits || fillIn ? string.Join(" · ", parts) : "Choose two digits, numbering the songs that have none, or both.";
        WriteButton.IsEnabled = changes > 0;
    }

    private void ShowSteps() =>
        Preview.ItemsSource = OnlyChanges.IsChecked == true ? Plan.Where(s => s.Outcome == StepOutcome.Changes).ToList() : Plan;

    internal void Use()
    {
        if (!Plan.Any(s => s.Outcome == StepOutcome.Changes))
            return;
        s_twoDigits = TwoDigitsBox.IsChecked == true;
        s_fillIn = FillInBox.IsChecked == true;
        Result = Plan;
        Close(Result);
    }
}
