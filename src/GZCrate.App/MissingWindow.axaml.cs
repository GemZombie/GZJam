using Avalonia.Controls;
using Avalonia.Platform.Storage;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Find missing files (#490): the songs GZJam lost, what it keeps for each, and the file each
/// seems to be now, the sure ones ticked. More folders can be looked in, and a file chosen by
/// hand. Closes with where each ticked song is now, or null for Cancel.
/// </summary>
public partial class MissingWindow : Window
{
    private readonly IReadOnlyList<MissingSong> _missing = [];
    private readonly int _away;
    private string? _said;   // about the last folder looked in, until something is ticked

    public MissingWindow() => InitializeComponent();

    /// <param name="away">How many more are in a music folder that isn't there now.</param>
    internal MissingWindow(IReadOnlyList<MissingSong> missing, int away) : this()
    {
        (_missing, _away) = (missing, away);
        foreach (var song in missing)
            song.PropertyChanged += (_, _) => { _said = null; ShowSummary(); };
        PlayedOnly.IsVisible = missing.Any(m => !m.Song.IsMissed) && missing.Any(m => m.Song.IsMissed);
        PlayedOnly.IsChecked = !missing.Any(m => m.Song.IsMissed);
        PlayedOnly.IsCheckedChanged += (_, _) => ShowSongs();
        Preview.SelectionChanged += (_, _) => FileButton.IsEnabled = Preview.SelectedItem is MissingSong;
        FolderButton.Click += async (_, _) => await ChooseFolderAsync();
        FileButton.Click += async (_, _) => await ChooseFileAsync();
        CancelButton.Click += (_, _) => Close(null);
        PointButton.Click += (_, _) => Use();
        ShowSongs();
    }

    /// <summary>The songs listed: found ones first, the sure ones above.</summary>
    internal IReadOnlyList<MissingSong> Shown { get; private set; } = [];

    /// <summary>What it closed with; null until then.</summary>
    internal IReadOnlyList<(string From, string To)>? Result { get; private set; }

    private void ShowSongs()
    {
        Shown = _missing.Where(m => m.Song.IsMissed || PlayedOnly.IsChecked == true)
            .OrderBy(m => m.Sure ? 0 : m.IsFound ? 1 : 2).ThenBy(m => m.Song.Path, StringComparer.OrdinalIgnoreCase).ToList();
        Preview.ItemsSource = Shown;
        ShowSummary();
    }

    private void ShowSummary()
    {
        int use = Shown.Count(m => m.Use), unsure = Shown.Count(m => m.IsFound && !m.Use), not = Shown.Count(m => !m.IsFound);
        var parts = new List<string> { $"{use:N0} ticked" };
        if (unsure > 0)
            parts.Add($"{unsure:N0} to look over");
        if (not > 0)
            parts.Add($"{not:N0} not found");
        if (_away > 0)
            parts.Add($"{_away:N0} more in a music folder that isn't connected");
        SummaryText.Text = (_said is null ? "" : _said + " ") + string.Join(" · ", parts);
        PointButton.Content = use == 1 ? "Point 1 song there" : $"Point {use:N0} songs there";
        PointButton.IsEnabled = use > 0;
    }

    private async Task ChooseFolderAsync()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Look for them in" });
        if (picked is [var folder, ..] && folder.TryGetLocalPath() is { } path)
            await LookInAsync(path);
    }

    /// <summary>Reads a folder's songs, and looks among them for the ones not found yet.</summary>
    internal async Task LookInAsync(string folder)
    {
        FolderButton.IsEnabled = false;
        SummaryText.Text = $"Reading {folder}…";
        using var stop = new CancellationTokenSource();
        var progress = new Progress<(int Read, int Of)>(p =>
        {
            if (!FolderButton.IsEnabled)
                SummaryText.Text = $"Reading: {p.Read:N0} of {p.Of:N0} songs…";
        });
        void StopReading(object? sender, EventArgs e) => stop.Cancel();
        Closed += StopReading;
        try
        {
            if (await Task.Run(() => new FolderSongs().List(null, folder, below: true, progress, stop.Token)) is not { } listed)
            {
                _said = "It isn't there.";
                ShowSummary();
                return;
            }
            var songs = listed.Select(s => s.Song).ToList();
            var missing = _missing;
            var found = await Task.Run(() =>
            {
                // Matched on copies, off the window's thread, then shown.
                var copies = missing.Where(m => !m.IsFound).Select(m => new MissingSong(m.Song)).ToList();
                MissingFiles.Match(copies, songs);
                return copies.Where(m => m.IsFound).ToDictionary(m => m.Song.Path, StringComparer.Ordinal);
            });
            foreach (var song in missing.Where(m => found.ContainsKey(m.Song.Path)))
                song.Found(found[song.Song.Path].Now!, found[song.Song.Path].Why, found[song.Song.Path].Sure);
            _said = found.Count == 0 ? "None of them are there." : $"Found {found.Count:N0} there.";
            ShowSongs();
        }
        catch (OperationCanceledException)
        {
            // Closed as it read.
        }
        finally
        {
            Closed -= StopReading;
            FolderButton.IsEnabled = true;
        }
    }

    private async Task ChooseFileAsync()
    {
        if (Preview.SelectedItem is not MissingSong song)
            return;
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = $"Which file is {song.FileName} now?",
            FileTypeFilter = [new FilePickerFileType("Songs") { Patterns = LibraryScanner.AudioExtensions.Select(e => "*" + e).ToList() }],
        });
        if (picked is [var file, ..] && file.TryGetLocalPath() is { } path)
            Choose(song, path);
    }

    /// <summary>The DJ says which file a song is.</summary>
    internal void Choose(MissingSong song, string path)
    {
        song.Found(path, "You chose it", sure: true);
        ShowSummary();
    }

    internal void Use()
    {
        var use = Shown.Where(m => m.Use).Select(m => (m.Song.Path, m.Now!)).ToList();
        if (use.Count == 0)
            return;
        Result = use;
        Close(use);
    }
}
