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

    public RenameWindow() => InitializeComponent();

    internal RenameWindow(IReadOnlyList<SongRow> songs, IReadOnlyList<LibraryRoot> roots) : this()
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
        ShowPlan();
        Opened += (_, _) => PatternBox.Focus();
    }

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
            Plan = [];
            ShowSteps();
            SummaryText.Text = problem;
            RenameButton.IsEnabled = false;
            return;
        }
        Plan = FileRename.Plan(pattern, _songs, _roots);
        ShowSteps();
        int moves = Plan.Count(s => s.Moves), right = Plan.Count(s => s.AlreadyRight);
        var stays = Plan.Where(s => s.To is null).ToList();
        var parts = new List<string> { moves == 1 ? "1 will be renamed" : $"{moves:N0} will be renamed" };
        if (right > 0)
            parts.Add($"{right:N0} already right");
        if (stays.Count > 0)
            parts.Add($"{stays.Count:N0} stay ({string.Join(", ", stays.Select(s => s.Why).Distinct())})");
        SummaryText.Text = string.Join(" · ", parts);
        RenameButton.IsEnabled = moves > 0;
    }

    private void ShowSteps() =>
        Preview.ItemsSource = OnlyChanges.IsChecked == true ? Plan.Where(s => !s.AlreadyRight).ToList() : Plan;

    internal void Use()
    {
        if (!Plan.Any(s => s.Moves))
            return;
        LastPattern = PatternBox.Text ?? LastPattern;
        Result = Plan;
        Close(Plan);
    }
}
