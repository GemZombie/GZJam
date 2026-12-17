using Avalonia.Controls;

namespace GZCrate.App;

/// <summary>
/// BPM and hearts into the files (#76): GZJam's BPM and hearts written into the songs' tags, for
/// other players and DJ tools; every file's change shown before anything is written. Closes with
/// the plan to carry out, or null for Cancel.
/// </summary>
public partial class GZJamDataWindow : Window
{
    // Kept while GZCrate is open, offered again next time.
    private static bool s_bpm = true, s_hearts = true;

    private readonly IReadOnlyList<SongRow> _songs = [];

    public GZJamDataWindow() => InitializeComponent();

    internal GZJamDataWindow(IReadOnlyList<SongRow> songs) : this()
    {
        _songs = songs;
        Title = songs.Count == 1 ? "BPM and hearts into 1 file" : $"BPM and hearts into {songs.Count:N0} files";
        BpmBox.IsChecked = s_bpm;
        HeartsBox.IsChecked = s_hearts;
        BpmBox.IsCheckedChanged += (_, _) => ShowPlan();
        HeartsBox.IsCheckedChanged += (_, _) => ShowPlan();
        OnlyChanges.IsCheckedChanged += (_, _) => ShowSteps();
        CancelButton.Click += (_, _) => Close(null);
        WriteButton.Click += (_, _) => Use();
        ShowPlan();
    }

    /// <summary>The plan for the choices as they are (tests read it).</summary>
    internal IReadOnlyList<DataStep> Plan { get; private set; } = [];

    /// <summary>The plan the window closed with; null until Write.</summary>
    internal IReadOnlyList<DataStep>? Result { get; private set; }

    /// <summary>Works out what each file would become, and shows it.</summary>
    internal void ShowPlan()
    {
        bool bpm = BpmBox.IsChecked == true, hearts = HeartsBox.IsChecked == true;
        Plan = bpm || hearts ? GZJamDataJob.Plan(_songs.Select(s => s.Track).ToList(), bpm, hearts) : [];
        ShowSteps();
        int changes = Plan.Count(s => s.Outcome == StepOutcome.Changes), right = Plan.Count(s => s.Outcome == StepOutcome.AlreadyRight);
        var stays = Plan.Where(s => s.Outcome == StepOutcome.Stays).ToList();
        var parts = new List<string> { changes == 1 ? "1 file will change" : $"{changes:N0} files will change" };
        if (right > 0)
            parts.Add($"{right:N0} already right");
        if (stays.Count > 0)
            parts.Add($"{stays.Count:N0} stay ({string.Join(", ", stays.SelectMany(s => s.WillBe.Replace("Stays: ", "", StringComparison.Ordinal).Split(", ")).Distinct())})");
        SummaryText.Text = bpm || hearts ? string.Join(" · ", parts) : "Choose the BPM, the hearts or both.";
        WriteButton.IsEnabled = changes > 0;
    }

    private void ShowSteps() =>
        Preview.ItemsSource = OnlyChanges.IsChecked == true ? Plan.Where(s => s.Outcome == StepOutcome.Changes).ToList() : Plan;

    internal void Use()
    {
        if (!Plan.Any(s => s.Outcome == StepOutcome.Changes))
            return;
        s_bpm = BpmBox.IsChecked == true;
        s_hearts = HeartsBox.IsChecked == true;
        Result = Plan;
        Close(Result);
    }
}
