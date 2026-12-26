using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace GZCrate.App;

/// <summary>A song in the Clean up window: whether to save a cleaned copy of it, and how strongly cleaned.</summary>
internal sealed class CleanSong(SongRow song) : INotifyPropertyChanged
{
    private bool _wanted = true;
    private double _strength = SongCleaner.Usual;
    private string? _problem;

    public SongRow Song { get; } = song;

    public string Name => Song.Title ?? Song.FileName;

    public bool Wanted
    {
        get => _wanted;
        set => Set(ref _wanted, value);
    }

    /// <summary>0 to 1, as <see cref="SongCleaner.Clean"/> takes it.</summary>
    public double Strength
    {
        get => _strength;
        set => Set(ref _strength, value);
    }

    /// <summary>Why it can't be cleaned; null: it can, or hasn't been tried.</summary>
    public string? Problem
    {
        get => _problem;
        set => Set(ref _problem, value);
    }

    /// <summary>Under its name: who plays it, and the strength if it isn't the usual.</summary>
    public string About => Problem is not null ? "Can't be cleaned"
        : string.Join(" · ", new[] { Song.Artist, Describe(Strength) }.Where(t => !string.IsNullOrEmpty(t)));

    private static string? Describe(double strength) =>
        Math.Abs(strength - SongCleaner.Usual) < 0.005 ? null : strength < 0.005 ? "clicks only" : $"strength {strength * 100:0}";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(About)));
    }
}

/// <summary>
/// Cleans up songs from worn records (#275): each heard before and after at the same moment, with
/// the strength to suit it. Closes with the copies to save, or null for Cancel. It makes no sound
/// and saves nothing while GZJam is open: the room's sound is GZJam's.
/// </summary>
public partial class CleanWindow : Window
{
    private readonly IReadOnlyList<CleanSong> _songs = [];
    private readonly IComparePlayer? _player;
    private readonly Func<bool> _isGZJamOpen = () => false;
    private CancellationTokenSource _stop = new();
    private CleanSong? _song;
    private Recording? _original, _cleaned;
    private SongCleaner? _cleaner;
    private double _cleanedAt = -1;   // the strength _cleaned was made with
    private bool _cleaning, _showing, _closed;

    public CleanWindow() => InitializeComponent();

    internal CleanWindow(IReadOnlyList<SongRow> songs, IComparePlayer player, Func<bool> isGZJamOpen) : this()
    {
        _songs = songs.Select(s => new CleanSong(s)).ToList();
        _player = player;
        _isGZJamOpen = isGZJamOpen;
        SongList.ItemsSource = _songs;
        SameButton.IsVisible = _songs.Count > 1;
        foreach (var song in _songs)
            song.PropertyChanged += (_, _) => ShowSummary();
        SongList.SelectionChanged += (_, _) => Loaded = OpenAsync(SongList.SelectedItem as CleanSong);
        PlayButton.Click += (_, _) => PlayOrStop();
        CleanedButton.IsCheckedChanged += (_, _) => Hear();
        StrengthSlider.ValueChanged += (_, _) => Strengthen();
        PositionSlider.ValueChanged += (_, _) => Seek();
        SameButton.Click += (_, _) => SameForAll();
        CancelButton.Click += (_, _) => Close(null);
        SaveButton.Click += (_, _) => Save();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);   // before a button or the list takes Space for itself

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => Tick();
        Opened += (_, _) => timer.Start();
        Closed += (_, _) =>
        {
            timer.Stop();
            _closed = true;
            _stop.Cancel();
            _player.Dispose();
        };
        SongList.SelectedIndex = 0;
        ShowSummary();
    }

    /// <summary>Done when the song chosen is ready to hear, or can't be (tests wait on it).</summary>
    internal new Task Loaded { get; private set; } = Task.CompletedTask;

    /// <summary>Done when the copy at the strength chosen is made (tests wait on it).</summary>
    internal Task Cleaned { get; private set; } = Task.CompletedTask;

    internal IReadOnlyList<CleanSong> Songs => _songs;

    /// <summary>What the window closed with; null until Save.</summary>
    internal IReadOnlyList<CleanOrder>? Result { get; private set; }

    // ───────────── The song ─────────────

    private async Task OpenAsync(CleanSong? song)
    {
        if (ReferenceEquals(song, _song))
            return;
        _stop.Cancel();
        _stop = new CancellationTokenSource();
        var stop = _stop.Token;
        _song = song;
        _player!.Load(null);
        (_original, _cleaned, _cleaner, _cleanedAt) = (null, null, null, -1);
        ProblemText.Text = "";
        NameText.Text = song?.Name ?? "";
        WearText.Text = song is null ? "" : "Listening for clicks and hiss…";
        Listening.IsEnabled = false;
        _showing = true;
        StrengthSlider.Value = (song?.Strength ?? SongCleaner.Usual) * 100;
        _showing = false;
        ShowStrength();
        ShowPosition();
        if (song is null)
            return;
        try
        {
            string path = song.Song.Path;
            double strength = song.Strength;
            var (original, cleaner, cleaned) = await Task.Run(() =>
            {
                var read = SongReader.Read(path, stop);
                var ready = SongCleaner.Listen(read, stop);
                return (read, ready, ready.Clean(strength, stop));
            }, stop);
            if (stop.IsCancellationRequested)
                return;
            (_original, _cleaner, _cleaned, _cleanedAt) = (original, cleaner, cleaned, strength);
            song.Problem = null;
            WearText.Text = Describe(cleaner.Wear);
            Listening.IsEnabled = true;
            _player.Load(ToHear);
            ShowPosition();
            Strengthen();   // moved while it was being read
        }
        catch (OperationCanceledException)
        {
            // Another song was chosen, or the window closed.
        }
        catch (Exception e) when (e is SongReadException or OutOfMemoryException)
        {
            if (stop.IsCancellationRequested)
                return;
            string why = e is OutOfMemoryException ? "there isn't enough memory free" : e.Message;
            song.Problem = why;
            song.Wanted = false;
            WearText.Text = "";
            ProblemText.Text = $"This song can't be cleaned: {why}.";
        }
    }

    /// <summary>What was found, in a DJ's words.</summary>
    internal static string Describe(Wear wear)
    {
        string clicks = wear.ClicksPerSecond switch
        {
            < 0.5 => "Hardly any clicks",
            < 1.5 => "About one click a second",
            _ => $"About {wear.ClicksPerSecond:0} clicks a second",
        };
        string hiss = wear.HissDb switch
        {
            < -58 => "hardly any hiss",
            < -46 => "a little hiss",
            _ => "a lot of hiss",
        };
        bool clean = wear is { ClicksPerSecond: < 0.5, HissDb: < -46 };
        return $"{clicks}, {hiss}." + (clean ? " It may not need cleaning: compare, and trust your ears." : "");
    }

    // ───────────── The strength ─────────────

    private void Strengthen()
    {
        if (_showing || _song is not { } song)
            return;
        song.Strength = Math.Round(StrengthSlider.Value) / 100;
        ShowStrength();
        if (!_cleaning && _cleaner is not null && _cleanedAt != song.Strength)
            Cleaned = CleanAgainAsync();
    }

    /// <summary>Cleans it at the strength now chosen, and again if that moved meanwhile.</summary>
    private async Task CleanAgainAsync()
    {
        _cleaning = true;
        try
        {
            while (_song is { } song && _cleaner is { } cleaner && _cleanedAt != song.Strength && !_closed)
            {
                double strength = song.Strength;
                var stop = _stop.Token;
                try
                {
                    var cleaned = await Task.Run(() => cleaner.Clean(strength, stop), stop);
                    if (!ReferenceEquals(cleaner, _cleaner))
                        continue;
                    (_cleaned, _cleanedAt) = (cleaned, strength);
                    Hear();
                }
                catch (OperationCanceledException)
                {
                    // Another song: its own reading cleans it.
                }
            }
        }
        finally
        {
            _cleaning = false;
        }
    }

    private void ShowStrength()
    {
        double depth = SongCleaner.DepthDb(StrengthSlider.Value / 100);
        StrengthText.Text = depth < 0.5 ? "Takes out the clicks and leaves the hiss" : $"Takes out the clicks, and turns the hiss down by up to {depth:0} dB";
    }

    private void SameForAll()
    {
        if (_song is null)
            return;
        foreach (var song in _songs)
            song.Strength = _song.Strength;
    }

    // ───────────── Listening ─────────────

    private Recording? ToHear => CleanedButton.IsChecked == true ? _cleaned : _original;

    /// <summary>Hears the one chosen, original or cleaned, from the same moment on.</summary>
    private void Hear()
    {
        if (ToHear is { } sound)
            _player!.Switch(sound);
    }

    internal void PlayOrStop()
    {
        if (_player is not { } player || _cleaner is null)
            return;
        ProblemText.Text = "";
        if (player.Playing)
            player.Stop();
        else if (_isGZJamOpen())
            ProblemText.Text = GZJamIsOpen;
        else if (player.Play() is { } why)
            ProblemText.Text = why;
        ShowPosition();
    }

    /// <summary>From the original to the cleaned copy, or back.</summary>
    internal void Compare() => (CleanedButton.IsChecked == true ? OriginalButton : CleanedButton).IsChecked = true;

    private void Seek()
    {
        if (_showing || _original is null)
            return;
        _player!.Position = TimeSpan.FromSeconds(PositionSlider.Value);
        ShowPosition();
    }

    private void ShowPosition()
    {
        var length = _original?.Length ?? TimeSpan.Zero;
        var at = _original is null ? TimeSpan.Zero : _player!.Position;
        _showing = true;
        PositionSlider.Maximum = Math.Max(1, length.TotalSeconds);
        PositionSlider.Value = at.TotalSeconds;
        _showing = false;
        PositionText.Text = _original is null ? "" : $"{(int)at.TotalMinutes}:{at.Seconds:00} / {(int)length.TotalMinutes}:{length.Seconds:00}";
        PlayButton.Content = _player!.Playing ? "Stop" : "Play";
    }

    private const string GZJamIsOpen = "GZJam is open, and the sound is its own: close it to listen here, or to save copies.";

    /// <summary>What the timer does ten times a second; tests call it, as timers don't run in them.</summary>
    internal void Tick()
    {
        if (_isGZJamOpen())
        {
            _player!.Release();   // at once: it must never be heard in the room
            ProblemText.Text = GZJamIsOpen;
        }
        else if (ProblemText.Text == GZJamIsOpen)
            ProblemText.Text = "";
        ShowPosition();
        ShowSummary();
    }

    // ───────────── Saving ─────────────

    private void ShowSummary()
    {
        int copies = _songs.Count(s => s.Wanted);
        SummaryText.Text = copies == 0 ? "No songs ticked" : copies == 1 ? "1 cleaned copy will be saved" : $"{copies:N0} cleaned copies will be saved";
        SaveButton.Content = copies == 1 ? "Save copy" : "Save copies";
        SaveButton.IsEnabled = copies > 0 && !_isGZJamOpen();
    }

    internal void Save()
    {
        var orders = _songs.Where(s => s.Wanted).Select(s => new CleanOrder(s.Song.Path, s.Strength)).ToList();
        if (orders.Count == 0 || _isGZJamOpen())
            return;
        Result = orders;
        Close(Result);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None)
            return;
        if (e.Key == Key.Space)
            PlayOrStop();
        else if (e.Key == Key.C)
            Compare();
        else
            return;
        e.Handled = true;
    }
}
