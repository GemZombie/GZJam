using System.Diagnostics;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using GZJam.Audio;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// The songs' BPM (#597), put right while they're heard: tapped along with the song in the player,
/// halved or doubled, typed, or listened for again in a range. Kept in GZJam's library at once, with
/// Undo, and never in the files (Tags › BPM and hearts into the files does that).
/// </summary>
public partial class MainWindow
{
    private const double SlowestBpm = 20, FastestBpm = 500;

    private readonly TapTempo _tap = new();
    private readonly Stopwatch _tapClock = Stopwatch.StartNew();
    private string? _tapped;   // the song the taps are for
    private bool _tapHeld;
    private IInputElement? _beforeTapping;

    private Flyout BpmPanel => (Flyout)BpmKey.Flyout!;

    /// <summary>Listens to a song for its BPM; tests have one that needs no sound.</summary>
    internal Func<string, BpmRange?, CancellationToken, StoredAnalysis> ListenForBpm { get; set; } = ListenWith;

    internal static StoredAnalysis ListenWith(string path, BpmRange? range, CancellationToken stop)
    {
        var found = new TrackAnalyzer(SongReader.Engine).Analyze(path, bpmRange: range is { } r ? (r.Min, r.Max) : null, cancellationToken: stop);
        return new StoredAnalysis(TrackAnalyzer.Version, found.Length, found.AudibleStart, found.AudibleEnd, found.Bpm, found.Waveform.ToBytes())
        {
            Lufs = found.Lufs, PeakDb = found.PeakDb, LoudnessRange = found.LoudnessRange,
        };
    }

    private void SetUpBpm()
    {
        TapPad.Click += (_, _) => Tap(_tapClock.Elapsed);
        TapPad.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            e.Handled = true;   // Enter takes the BPM tapped; it's Space that taps
            SetTapped();
        }, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => _tapHeld &= e.Key != Key.T, RoutingStrategies.Tunnel, handledEventsToo: true);
        TapSetButton.Click += (_, _) => SetTapped();
        HalveKey.Click += (_, _) => FromPanel(row => TimesBpm([row], 0.5));
        DoubleKey.Click += (_, _) => FromPanel(row => TimesBpm([row], 2));
        TypeBpmKey.Click += (_, _) => FromPanel(row => _ = TypeBpmAsync([row]));
        FillAsWanted(FindBpmKey, items =>
        {
            items.Clear();
            AddRanges(items, InPlayer, BpmPanel.Hide);
        });
        BpmPanel.Opened += (_, _) =>
        {
            ShowTaps();
            TapPad.Focus();
        };
        BpmPanel.Closed += (_, _) =>
        {
            ForgetTaps();
            _beforeTapping?.Focus();
            _beforeTapping = null;
        };
    }

    private void FromPanel(Action<SongRow> give)
    {
        BpmPanel.Hide();
        if (HeardToMark() is { } row)
            give(row);
    }

    // ───────────── Tapping ─────────────

    /// <summary>T: taps along with the song heard. The first opens the panel that says what it comes to.</summary>
    private void TapKey()
    {
        if (_tapHeld || HeardToMark() is null)
            return;
        _tapHeld = true;   // held down it's one tap
        if (!BpmPanel.IsOpen)
        {
            _beforeTapping = FocusManager?.GetFocusedElement();
            BpmPanel.ShowAt(_listenLow ? MarksKey : BpmKey);
        }
        Tap(_tapClock.Elapsed);
    }

    internal void Tap(TimeSpan at)
    {
        if (_tapped != _heard)
            _tap.Reset();
        _tapped = _heard;
        _tap.Tap(at);
        ShowTaps();
    }

    private void ForgetTaps()
    {
        _tap.Reset();
        _tapped = null;
        ShowTaps();
    }

    /// <summary>The BPM tapped is the song's.</summary>
    internal void SetTapped()
    {
        if (_tap.Bpm is not { } bpm || _tapped != _heard)
            return;
        bpm = Math.Round(bpm, 1);
        FromPanel(row => GiveBpm([row], _ => bpm));
    }

    private void ShowTaps()
    {
        TapBpm.Text = _tap.Bpm is { } bpm ? Bpm(Math.Round(bpm, 1)) : "–";
        TapDetail.Text = _tap.Count switch
        {
            0 => "Tap along to the beat: here, or the T key",
            < TapTempo.TapsNeeded => $"{Count(_tap.Count, "tap")}: keep going",
            _ => $"{_tap.Count} taps · {(_tap.IsSteady ? "steady" : "keep tapping")}",
        };
        TapSetButton.IsEnabled = _tap.Bpm is not null;
        ShowBpm(HeardRow);
    }

    /// <summary>The song heard has this BPM; and another song's taps aren't for it.</summary>
    private void ShowBpm(SongRow? row)
    {
        if (_tapped is not null && _tapped != _heard)
            ForgetTaps();
        double? bpm = row?.Track.Bpm;
        BpmText.Text = bpm is { } now ? Bpm(now) : "–";
        HalveKey.Content = bpm is { } slow ? $"Halve: {Bpm(slow / 2)}" : "Halve";
        DoubleKey.Content = bpm is { } fast ? $"Double: {Bpm(fast * 2)}" : "Double";
        HalveKey.IsEnabled = CanTake(bpm / 2);
        DoubleKey.IsEnabled = CanTake(bpm * 2);
    }

    private static bool CanTake(double? bpm) => bpm is > SlowestBpm and < FastestBpm;

    /// <summary>"142", or "128.5".</summary>
    private static string Bpm(double bpm) => bpm.ToString("0.#", CultureInfo.CurrentCulture);

    // ───────────── The menu ─────────────

    private void FillBpm(ItemCollection into, List<SongRow> songs)
    {
        into.Clear();
        double? one = songs is [var only] ? only.Track.Bpm : null;
        Add(one is { } slow ? $"_Halve it: {Bpm(slow)} to {Bpm(slow / 2)}" : "_Halve it", songs.Any(s => CanTake(s.Track.Bpm / 2)), () => TimesBpm(songs, 0.5));
        Add(one is { } fast ? $"_Double it: {Bpm(fast)} to {Bpm(fast * 2)}" : "_Double it", songs.Any(s => CanTake(s.Track.Bpm * 2)), () => TimesBpm(songs, 2));
        Add("_Type it…", songs.Count > 0, () => _ = TypeBpmAsync(songs));
        into.Add(new Separator());
        into.Add(new MenuItem { Header = "Listen for it again", IsEnabled = false });
        AddRanges(into, songs);

        void Add(string header, bool enabled, Action choose)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => choose();
            into.Add(item);
        };
    }

    /// <summary>As GZJam finds it by itself, or in a range, which puts half and double time right.</summary>
    private void AddRanges(ItemCollection into, List<SongRow> songs, Action? first = null)
    {
        bool typed = songs.Any(s => s.Track.ManualBpm is not null);
        var ranges = songs.Select(s => s.Track.BpmRange).Distinct().ToList();
        foreach (var (range, name) in BpmRange.Named.Select(r => ((BpmRange?)r.Range, r.Name)).Prepend((null, "Automatic")))
        {
            var item = new MenuItem
            {
                Header = name, ToggleType = MenuItemToggleType.Radio, GroupName = "bpm-range",
                IsChecked = !typed && ranges is [var now] && now == range,
            };
            item.Click += (_, _) =>
            {
                first?.Invoke();
                FindBpm(songs, range);
            };
            into.Add(item);
        }
    }

    // ───────────── Setting it ─────────────

    /// <summary>Halves or doubles each song's BPM, but for those it would make no BPM of.</summary>
    internal void TimesBpm(IReadOnlyList<SongRow> rows, double times)
    {
        var songs = rows.Where(r => CanTake(r.Track.Bpm * times)).ToList();
        if (songs.Count > 0)
            GiveBpm(songs, was => Math.Round(was!.Value * times, 2), times < 1 ? "half the BPM" : "twice the BPM");
    }

    internal async Task TypeBpmAsync(IReadOnlyList<SongRow> rows)
    {
        var shown = rows.Select(r => r.Track.Bpm).Distinct().ToList();
        if (rows.Count == 0 || await AskName(MoveDialogs.Words("BPM", $"For {Those(rows)}", shown is [{ } now] ? Bpm(now) : "", "Set")) is not { } text)
            return;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double bpm) && CanTake(bpm))
            GiveBpm(rows, _ => Math.Round(bpm, 2));
        else
            StatusText.Text = $"“{text}” isn't a BPM: type a number like 156 or {Bpm(128.5)}.";
    }

    /// <summary>Gives each song a BPM, worked out from the one it has when it's given: twice Halve is a quarter.</summary>
    private void GiveBpm(IReadOnlyList<SongRow> rows, Func<double?, double> to, string? what = null)
    {
        var paths = Paths(rows);
        string those = Those(rows);
        Mark(library =>
        {
            var now = library.FindTracks(paths);
            var songs = paths.Where(now.ContainsKey).Select(p => (Path: p, Bpm: (double?)to(now[p].Bpm))).ToList();
            return MarkJob.SetBpm(library, songs, $"{those}: {(songs is [{ Bpm: { } one }] ? $"{Bpm(one)} BPM" : what ?? $"{Bpm(songs.FirstOrDefault().Bpm ?? 0)} BPM")}.");
        });
    }

    /// <summary>Listens to songs again for their BPM, in a range or (null) as GZJam does by itself.</summary>
    internal void FindBpm(IReadOnlyList<SongRow> rows, BpmRange? range)
    {
        if (!_busy && rows.Count > 0)
            Working = FindBpmAsync(rows, range);
    }

    private async Task FindBpmAsync(IReadOnlyList<SongRow> rows, BpmRange? range)
    {
        await Marking;
        if (_busy || _database is not { } library)
            return;
        var songs = rows.Where(r => r.InLibrary).ToList();
        if (WhyNotMark(songs) is { } why)
        {
            StatusText.Text = why;
            return;
        }
        var (paths, listen) = (Paths(songs), ListenForBpm);
        await Run(async () =>
        {
            try
            {
                var job = await Writing("Listening for the BPM of", songs.Count, (progress, stop) => MarkJob.FindBpm(library, paths, range, listen, progress, stop,
                    (done, failed) => (done == 1 && songs.Count == 1 ? $"{Those(songs)}: {(library.FindTrack(paths[0])?.Bpm is { } bpm ? $"{Bpm(bpm)} BPM" : "no BPM found")}."
                            : $"Listened for the BPM of {Count(done, "song")} again.")
                        + (failed > 0 ? $" {Count(failed, "song")} couldn't be read." : "")
                        + StoppedText(stop.IsCancellationRequested)), noun: "song");
                if (job.Changed)
                    _marks.Push(job);
                await ShowMarkedAsync(job);
                StatusText.Text = job.Said;
            }
            catch (Microsoft.Data.Sqlite.SqliteException e)
            {
                StatusText.Text = $"GZJam's library didn't take it: {e.Message.TrimEnd('.')}.";
            }
        }, onFiles: false);
    }
}
