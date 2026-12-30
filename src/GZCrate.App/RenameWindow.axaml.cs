using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>The pattern last renamed with, and where its folders were made (#332).</summary>
internal sealed record RenameSettings
{
    public string Pattern { get; init; } = FileNamePattern.Presets[0];

    /// <summary>The folder in the music; empty for the music folder each song is in.</summary>
    public string Into { get; init; } = "";

    public static string DefaultFile => Path.Combine(GZJamPaths.SettingsDirectory, "gzcrate-rename.json");
}

/// <summary>
/// Rename files from tags (#332): a pattern, and every song's new name shown before anything
/// changes. Closes with the plan to carry out, or null for Cancel.
/// </summary>
public partial class RenameWindow : Window
{
    /// <summary>A place the pattern's folders can be made: null for the music folder each song is in.</summary>
    internal sealed record Target(string? Folder, string Name)
    {
        public Target(string folder) : this(folder, folder) { }

        public override string ToString() => Name;
    }

    private readonly IReadOnlyList<SongRow> _songs = [];
    private readonly IReadOnlyList<LibraryRoot> _roots = [];
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly PlanWork<RenameStep> _work = new();
    private string? _planned;   // the pattern the plan is for
    private readonly bool _forRecipe;
    private readonly string _settingsFile = "";
    private readonly RenameSettings _kept = new();
    private readonly IReadOnlySet<string>? _downloads;

    public RenameWindow() => InitializeComponent();

    /// <summary>On these songs; with <paramref name="recipe"/>, choosing a recipe's step (its choices to start from).</summary>
    /// <param name="settingsFile">Where the pattern is kept from one time to the next.</param>
    /// <param name="downloads">A server's songs, which stay in GZJam's downloads folder.</param>
    internal RenameWindow(IReadOnlyList<SongRow> songs, IReadOnlyList<LibraryRoot> roots, string settingsFile, IReadOnlySet<string>? downloads = null,
        RecipeStep? recipe = null) : this()
    {
        _songs = songs;
        _roots = roots;
        _settingsFile = settingsFile;
        _downloads = downloads;
        _kept = KeptSettings.Load<RenameSettings>(settingsFile);
        Title = songs.Count == 1 ? "Rename 1 file from its tags" : $"Rename {songs.Count:N0} files from their tags";
        foreach (string preset in FileNamePattern.Presets)
        {
            var item = new MenuItem { Header = preset };
            item.Click += (_, _) => PatternBox.Text = preset;
            ((MenuFlyout)PresetsButton.Flyout!).Items.Add(item);
        }
        TagButtons.ItemsSource = FileNamePattern.Tags.Select(t =>
        {
            var button = new Button { Content = t.Label, Classes = { "word" }, Margin = new Avalonia.Thickness(0, 0, 5, 4) };
            ToolTip.SetTip(button, $"Put {t.Tag} in the pattern");
            button.Click += (_, _) => Insert(t.Tag);
            return button;
        }).ToList();
        _typing.Tick += (_, _) => { _typing.Stop(); ShowPlan(); };
        PatternBox.TextChanged += (_, _) => { _typing.Stop(); _typing.Start(); };
        OnlyChanges.IsCheckedChanged += (_, _) => ShowSteps();
        CancelButton.Click += (_, _) => Close(null);
        RenameButton.Click += (_, _) => Use();
        PatternBox.Text = _kept.Pattern;
        if (recipe is not null)
        {
            if (recipe.Pattern.Length > 0)
                PatternBox.Text = recipe.Pattern;
            _forRecipe = true;
            RenameButton.Content = "Use in recipe";
        }
        else if (_kept.Into.Length > 0 && IsInMusic(_kept.Into) && Directory.Exists(_kept.Into))
            Choose(_kept.Into);
        if (IntoBox.ItemsSource is null)
            Choose(null);
        IntoBox.SelectionChanged += (_, _) =>
        {
            if (IntoBox.SelectedItem is not null)
                ShowPlan();
        };
        FolderButton.Click += async (_, _) => await ChooseFolderAsync();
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

    /// <summary>Where the pattern's folders are made; null for the music folder each song is in.</summary>
    internal string? Into => _forRecipe ? null : (IntoBox.SelectedItem as Target)?.Folder;

    private bool IsInMusic(string folder) => _roots.Any(r => FileSources.IsIn(folder, r.Path));

    /// <summary>Picks where the folders are made: one of the music folders, or a folder inside one, listed with them.</summary>
    internal void Choose(string? folder)
    {
        if (folder is not null && !IsInMusic(folder))
        {
            _work.Stop();
            SummaryText.Text = "That folder isn't in your music folders, so GZJam wouldn't show the songs. Choose one inside them.";
            RenameButton.IsEnabled = false;
            return;
        }
        var roots = _roots.Select(r => new Target(Path.TrimEndingDirectorySeparator(r.Path))).ToList();
        List<Target> all = roots.Count == 1 ? [new(null, roots[0].Name)] : [new(null, "The music folder each song is in"), .. roots];
        Target? chosen = folder is null ? all[0]
            : _roots.Count == 1 && Folders.Same(folder, _roots[0].Path) ? all[0]
            : all.Find(t => t.Folder is { } listed && Folders.Same(listed, folder));
        if (chosen is null)
            all.Insert(1, chosen = new Target(Path.TrimEndingDirectorySeparator(folder!)));
        IntoBox.ItemsSource = all;
        IntoBox.SelectedItem = chosen;
    }

    private async Task ChooseFolderAsync()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "The folder in your music",
            SuggestedStartLocation = (Into ?? _roots.FirstOrDefault()?.Path) is { } start ? await StorageProvider.TryGetFolderFromPathAsync(start) : null,
        });
        if (picked is [var folder, ..] && folder.TryGetLocalPath() is { } path)
            Choose(path);
    }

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
        _planned = pattern;
        IntoBox.IsVisible = !_forRecipe && FileNamePattern.MakesFolders(pattern);
        if (FileNamePattern.Problem(pattern) is { } problem)
        {
            _work.Stop();
            Plan = [];
            SplitText.IsVisible = false;
            ShowSteps();
            SummaryText.Text = problem;
            RenameButton.IsEnabled = false;
            return;
        }
        RenameButton.IsEnabled = _forRecipe;
        var roots = _roots;
        string? into = Into;
        var downloads = _downloads;
        // In one piece: two songs from different folders may be going to the same new name.
        _work.Start(_songs, songs => FileRename.Plan(pattern, songs, roots, into, downloads), Show, working => SummaryText.Text = working, byFolder: false);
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
        var split = FileRename.SplitAlbums(Plan);
        SplitText.IsVisible = split.Count > 0;
        SplitText.Text = split.Count == 0 ? ""
            : (split.Count == 1 ? $"“{split[0]}” will be split up: it has several artists and no album artist."
                : $"{split.Count:N0} albums will be split up, “{split[0]}” for one: they have several artists and no album artist.")
              + " To keep an album together, fill in its album artist first (Various Artists, say).";
        RenameButton.IsEnabled = _forRecipe || moves > 0;
        if (!_forRecipe)
            RenameButton.Content = moves == 0 ? "Rename" : moves == 1 ? "Rename 1 file" : $"Rename {moves:N0} files";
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
        if (_planned != (PatternBox.Text ?? ""))
        {
            ShowPlan();   // typed just now: shown first, as every change is
            return;
        }
        if (_work.Busy || !Plan.Any(s => s.Moves))
            return;
        // A folder kept from My music isn't forgotten for a rename in a folder outside it.
        string kept = IntoBox.IsVisible && (_kept.Into.Length == 0 || IsInMusic(_kept.Into)) ? Into ?? "" : _kept.Into;
        KeptSettings.Save(new RenameSettings { Pattern = PatternBox.Text ?? "", Into = kept }, _settingsFile);
        Result = Plan;
        Close(Plan);
    }
}
