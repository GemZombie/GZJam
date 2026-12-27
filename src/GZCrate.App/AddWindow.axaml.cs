using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>What Add to my music closed with: every song's place, and whether they're moved there or copied.</summary>
internal sealed record AddChoice(IReadOnlyList<AddStep> Steps, string Into, bool Move);

/// <summary>
/// Add to my music (#515): the music folder, the names, moved or copied, and where every song will
/// be before anything happens. Closes with an <see cref="AddChoice"/>, or null for Cancel.
/// </summary>
public partial class AddWindow : Window
{
    private readonly IReadOnlyList<SongRow> _songs = [];
    private readonly IReadOnlyList<string> _roots = [];
    private readonly string _from = "", _settingsFile = "";
    private readonly string? _album;
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly PlanWork<AddStep> _work = new();
    private List<string> _folders = [];

    public AddWindow() => InitializeComponent();

    /// <param name="from">The folder opened, which the songs are in.</param>
    /// <param name="album">Its name when it's an album of its own, to keep around the songs right in it.</param>
    /// <param name="copies">Copy unless the DJ says otherwise: they're on a drive that comes and goes.</param>
    internal AddWindow(IReadOnlyList<SongRow> songs, string from, string? album, bool copies, IReadOnlyList<LibraryRoot> roots, string settingsFile) : this()
    {
        (_songs, _from, _album, _settingsFile) = (songs, from, album, settingsFile);
        _roots = roots.Select(r => Path.TrimEndingDirectorySeparator(r.Path)).ToList();
        Title = songs.Count == 1 ? "Add 1 song to my music" : $"Add {songs.Count:N0} songs to my music";
        var kept = KeptSettings.Load<AddSettings>(settingsFile);
        foreach (string preset in (string[])[RipSettings.DefaultPattern, .. FileNamePattern.Presets.Where(p => p != RipSettings.DefaultPattern)])
        {
            var item = new MenuItem { Header = preset };
            item.Click += (_, _) =>
            {
                PatternBox.Text = preset;
                ByTags.IsChecked = true;
            };
            ((MenuFlyout)PatternButton.Flyout!).Items.Add(item);
        }
        PatternBox.Text = kept.Pattern;
        (ByTags.IsChecked, AsTheyAre.IsChecked) = (kept.ByTags, !kept.ByTags);
        (CopyThem.IsChecked, MoveThem.IsChecked) = (copies, !copies);
        _folders = [.. _roots];
        Choose(IsInMusic(kept.Into) && Directory.Exists(kept.Into) ? kept.Into : _roots.FirstOrDefault());

        IntoBox.SelectionChanged += (_, _) => ShowPlan();
        FolderButton.Click += async (_, _) => await ChooseFolderAsync();
        ByTags.IsCheckedChanged += (_, _) => ShowPlan();
        PatternBox.GotFocus += (_, _) => ByTags.IsChecked = true;   // the obvious way to choose it
        _typing.Tick += (_, _) => { _typing.Stop(); ShowPlan(); };
        PatternBox.TextChanged += (_, _) => { _typing.Stop(); _typing.Start(); };
        MoveThem.IsCheckedChanged += (_, _) => ShowSummary();
        CancelButton.Click += (_, _) => Close(null);
        AddButton.Click += (_, _) => Add();
        Closed += (_, _) => { _typing.Stop(); _work.Stop(); };
        ShowPlan();
    }

    /// <summary>Done when the plan is shown (tests wait on it).</summary>
    internal Task Planned => _work.Ready;

    internal IReadOnlyList<AddStep> Plan { get; private set; } = [];

    /// <summary>What it closed with; null until Add.</summary>
    internal AddChoice? Result { get; private set; }

    internal string? Into => IntoBox.SelectedItem as string;

    private bool IsInMusic(string folder) => folder.Length > 0 && _roots.Any(r => FileSources.IsIn(folder, r));

    /// <summary>Picks a folder, listing it beside the music folders if it's inside one.</summary>
    internal void Choose(string? folder)
    {
        if (folder is null)
            return;
        folder = Path.TrimEndingDirectorySeparator(folder);
        if (!IsInMusic(folder))
        {
            _work.Stop();
            SummaryText.Text = "That folder isn't in your music folders, so GZJam wouldn't show the songs. Choose one inside them.";
            return;
        }
        if (_folders.FirstOrDefault(f => SongPlace.SameFolder(f, folder)) is { } listed)
            folder = listed;
        else
            _folders = [folder, .. _roots];
        IntoBox.ItemsSource = _folders;
        IntoBox.SelectedItem = folder;
    }

    private async Task ChooseFolderAsync()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "The folder in your music",
            SuggestedStartLocation = Into is { } into ? await StorageProvider.TryGetFolderFromPathAsync(into) : null,
        });
        if (picked is [var folder, ..] && folder.TryGetLocalPath() is { } path)
            Choose(path);
    }

    internal void ShowPlan()
    {
        string pattern = PatternBox.Text ?? "";
        bool byTags = ByTags.IsChecked == true;
        string? problem = Into is null ? "Add a music folder in GZJam first: there's nowhere to put them yet."
            : byTags ? FileNamePattern.Problem(pattern) : null;
        AddButton.IsEnabled = false;
        if (problem is not null)
        {
            _work.Stop();
            Plan = [];
            Preview.ItemsSource = Plan;
            SummaryText.Text = problem;
            return;
        }
        string into = Into!, from = _from;
        string? album = _album;
        // In one piece: two songs from different folders may be going to the same place.
        _work.Start(_songs, songs => AddToMusic.Plan(songs, from, into, byTags ? pattern : null, album), plan =>
        {
            Plan = plan;
            Preview.ItemsSource = Previews.Grouped(plan, s => s.Song.Path);
            ShowSummary();
        }, working => SummaryText.Text = working, byFolder: false);
    }

    private void ShowSummary()
    {
        if (_work.Busy || Plan.Count == 0)
            return;
        int adds = Plan.Count(s => s.Adds), there = Plan.Count(s => s.IsThere);
        var stays = Plan.Where(s => s.To is null).ToList();
        string how = MoveThem.IsChecked == true ? "moved" : "copied";
        var parts = new List<string> { $"{adds:N0} will be {how}" };
        if (there > 0)
            parts.Add($"{there:N0} there already");
        if (stays.Count > 0)
            parts.Add($"{stays.Count:N0} {(stays.Count == 1 ? "stays" : "stay")} ({Previews.Reasons(stays.Select(s => s.Why!))})");
        SummaryText.Text = string.Join(" · ", parts);
        AddButton.Content = adds == 1 ? "Add 1 song" : $"Add {adds:N0} songs";
        AddButton.IsEnabled = adds > 0;
    }

    internal void Add()
    {
        if (_typing.IsEnabled)
        {
            _typing.Stop();   // typed just now: shown first, as every change is
            ShowPlan();
            return;
        }
        if (_work.Busy || !Plan.Any(s => s.Adds) || Into is not { } into)
            return;
        KeptSettings.Save(new AddSettings { Into = into, ByTags = ByTags.IsChecked == true, Pattern = PatternBox.Text ?? "" }, _settingsFile);
        Result = new AddChoice(Plan, into, MoveThem.IsChecked == true);
        Close(Result);
    }
}
