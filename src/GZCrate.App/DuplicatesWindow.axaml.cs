using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>What Find duplicates closed with: each copy to put aside with the one that stays, and the folder for them.</summary>
internal sealed record AsideChoice(IReadOnlyList<(string Copy, string Kept)> Songs, string Folder);

/// <summary>
/// Find duplicates (#490): every song there are copies of, the best copy ticked to keep, and each
/// to hear in the headphones, at the same moment as the last one. Closes with the copies to put
/// aside, or null for Cancel. It makes no sound while GZJam is open.
/// </summary>
public partial class DuplicatesWindow : Window
{
    private readonly IReadOnlyList<SongCopies> _songs = [];
    private readonly IReadOnlyList<LibraryRoot> _roots = [];
    private readonly ISoundPlayer? _player;
    private readonly Func<bool> _isGZJamOpen = () => false;
    private string? _said;

    public DuplicatesWindow() => InitializeComponent();

    internal DuplicatesWindow(IReadOnlyList<SongCopies> songs, IReadOnlyList<LibraryRoot> roots, ISoundPlayer player, Func<bool> isGZJamOpen) : this()
    {
        (_songs, _roots, _player, _isGZJamOpen) = (songs, roots, player, isGZJamOpen);
        Folder = DuplicateJob.FolderBeside(roots);
        var all = songs.SelectMany(s => s.Songs).ToList();
        foreach (var copy in all)
            copy.PropertyChanged += (_, _) => ShowSummary();
        // By the song itself, not its name: two songs can have the same.
        var view = new DataGridCollectionView(all);
        view.GroupDescriptions.Add(new BySong());
        Preview.ItemsSource = view;
        Preview.SelectionChanged += (_, _) => Hear();
        PlayButton.Click += (_, _) => PlayOrStop();
        AlbumsCheck.IsCheckedChanged += (_, _) =>
        {
            foreach (var song in _songs)
                song.Suggest(AlbumsCheck.IsChecked == true);
        };
        FolderButton.Click += async (_, _) => await ChooseFolderAsync();
        CancelButton.Click += (_, _) => Close(null);
        AsideButton.Click += (_, _) => Use();
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Space || e.Source is CheckBox)
                return;
            PlayOrStop();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => Tick();
        Opened += (_, _) => timer.Start();
        Closed += (_, _) =>
        {
            timer.Stop();
            _player.Stop();
        };
        ShowSummary();
    }

    private sealed class BySong : DataGridGroupDescription
    {
        public override object GroupKeyFromItem(object item, int level, System.Globalization.CultureInfo culture) => ((SongCopy)item).Copies;
    }

    /// <summary>Where the copies go; null until one is chosen.</summary>
    internal string? Folder { get; private set; }

    /// <summary>What it closed with; null until then.</summary>
    internal AsideChoice? Result { get; private set; }

    private SongCopy? Chosen => Preview.SelectedItem as SongCopy;

    private void ShowSummary()
    {
        var aside = _songs.SelectMany(s => s.Songs).Where(c => !c.Keep).ToList();
        SummaryText.Text = (_said is null ? "" : _said + " ")
            + $"{_songs.Count:N0} {(_songs.Count == 1 ? "song has" : "songs have")} copies · {aside.Count:N0} to put aside, {aside.Sum(c => c.Size) / 1048576.0:N0} MB";
        AsideButton.Content = aside.Count == 1 ? "Put 1 copy aside" : $"Put {aside.Count:N0} copies aside";
        AsideButton.IsEnabled = aside.Count > 0 && Folder is not null;
        FolderText.Text = Folder ?? "Choose a folder outside your music";
        ToolTip.SetTip(FolderText, Folder);
    }

    // ───────────── To hear ─────────────

    internal void PlayOrStop()
    {
        if (_player!.Playing)
            _player.Stop();
        else
            Play(TimeSpan.Zero);
        ShowPlaying();
    }

    /// <summary>Another copy chosen while one plays: that one, from the same moment if it's the same song.</summary>
    private void Hear()
    {
        if (_player!.Playing && Chosen is { } copy)
            Play(ReferenceEquals(copy.Copies, _playing?.Copies) ? _player.Position : TimeSpan.Zero);
        ShowPlaying();
    }

    private SongCopy? _playing;

    private void Play(TimeSpan from)
    {
        if (Chosen is not { } copy)
            return;
        _said = _isGZJamOpen() ? "Close GZJam to listen: the sound is its own while it's open." : _player!.Play(copy.Path, from);
        _playing = copy;
        ShowSummary();
    }

    private void ShowPlaying()
    {
        PlayButton.Content = _player!.Playing ? "Stop" : "Play";
        PlayButton.IsEnabled = Chosen is not null;
    }

    /// <summary>Twice a second; tests call it, as timers don't run in them.</summary>
    internal void Tick()
    {
        if (_player!.Playing && _isGZJamOpen())
            _player.Stop();
        ShowPlaying();
    }

    // ───────────── To put aside ─────────────

    private async Task ChooseFolderAsync()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "A folder for the copies" });
        if (picked is [var folder, ..] && folder.TryGetLocalPath() is { } path)
            Choose(path);
    }

    internal void Choose(string folder)
    {
        if (_roots.Any(r => FileSources.IsIn(folder, r.Path)))
            _said = "That folder is in your music, so the copies would be too: choose one outside it.";
        else
            (Folder, _said) = (folder, null);
        ShowSummary();
    }

    internal void Use()
    {
        if (Folder is not { } folder)
            return;
        var aside = _songs.SelectMany(s => s.Songs.Where(c => !c.Keep).Select(c => (c.Path, s.Songs.First(k => k.Keep).Path))).ToList();
        if (aside.Count == 0)
            return;
        Result = new AsideChoice(aside, folder);
        Close(Result);
    }
}
