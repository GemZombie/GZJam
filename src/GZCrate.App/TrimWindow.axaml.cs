using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Trims a song the DJ already has (#526): its start and end dragged in the picture, and fades, as
/// for a recording's songs (<see cref="RecordView"/>). It opens with the start and end the DJ set in
/// GZJam, if any. Closes with the copy to save, or null for Cancel. It makes no sound and saves
/// nothing while GZJam is open: the room's sound is GZJam's.
/// </summary>
public partial class TrimWindow : Window
{
    private const int Second = RecordedSound.FramesPerSecond;

    /// <summary>What the closer look shows, in frames.</summary>
    private const double CloseUp = 20 * Second;

    /// <summary>How much of the start or end is played to check it, past its fade.</summary>
    private const int Check = 5 * Second;

    /// <summary>The fade for an end that fades in GZJam, in seconds: GZJam's usual.</summary>
    private const int UsualFade = 5;

    private static readonly int[] FadeTimes = [0, 1, 2, 3, 5, 10];
    private static readonly SongEdge Start = new(0, IsEnd: false), End = new(0, IsEnd: true);

    private readonly SongRow? _row;
    private readonly IReadOnlyList<SongCue> _cues = [];
    private readonly ManualTrim _set;
    private readonly IComparePlayer? _player;
    private readonly Func<bool> _isGZJamOpen = () => false;
    private readonly CancellationTokenSource _stop = new();
    private Recording? _song;
    private SoundPicture? _picture;
    private SongSplits? _splits;
    private double _playedFrom;   // where in the song what's loaded in the player starts, in frames
    private bool _showing, _dragging;

    public TrimWindow() => InitializeComponent();

    /// <param name="cues">The song's cues in GZJam, to show where they are.</param>
    /// <param name="set">Where the DJ set it to start and end in GZJam.</param>
    /// <param name="marks">The song's heart, energy and labels, to offer to move to the copy.</param>
    internal TrimWindow(SongRow song, IReadOnlyList<SongCue> cues, ManualTrim set, SongMarks marks, IComparePlayer player, Func<bool> isGZJamOpen) : this()
    {
        MoveCheck.IsVisible = !marks.IsEmpty;
        MoveCheck.Content = $"Move its {DescribeMarks(marks)} to the copy, off this song";
        (_row, _cues, _set, _player, _isGZJamOpen) = (song, cues, set, player, isGZJamOpen);
        NameText.Text = string.Join(" · ", new[] { song.Title ?? song.FileName, song.Artist }.Where(t => !string.IsNullOrEmpty(t)));
        SummaryText.Text = "Reading the song…";

        foreach (var box in (ComboBox[])[FadeInBox, FadeOutBox])
        {
            box.ItemsSource = FadeTimes.Select(t => t == 0 ? "Off" : $"{t} s").ToList();
            box.SelectedIndex = 0;
            box.SelectionChanged += (_, _) =>
            {
                if (!_showing && box.SelectedIndex >= 0)
                    Fade(ReferenceEquals(box, FadeOutBox) ? End : Start, FadeTimes[box.SelectedIndex] * Second);
            };
        }
        foreach (var wave in (SplitWave[])[Whole, Closer])
        {
            wave.EdgeChosen += edge =>
            {
                _dragging = true;
                ChooseEdge(edge, look: ReferenceEquals(wave, Whole));
            };
            wave.EdgeMoved += (edge, to) => MoveEdge(edge, to, look: ReferenceEquals(wave, Whole));
            wave.PlaceChosen += at => ChoosePlace(at, look: ReferenceEquals(wave, Whole));
            wave.Dropped += () => _dragging = false;
        }
        PlayButton.Click += (_, _) => PlayOrStop();
        StartButton.Click += (_, _) => PlayEdge(Start);
        EndButton.Click += (_, _) => PlayEdge(End);
        SilenceCheck.IsCheckedChanged += (_, _) => LeaveOutSilence();
        ResetButton.Click += (_, _) => Reset();
        CancelButton.Click += (_, _) => Close(null);
        SaveButton.Click += (_, _) => Save();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);   // before a button takes Space for itself

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) => Tick();
        Opened += (_, _) => timer.Start();
        Closed += (_, _) =>
        {
            timer.Stop();
            _stop.Cancel();
            _player.Dispose();
        };
        Loaded = OpenAsync(song.Path);
    }

    /// <summary>Done when the song is ready to trim, or can't be (tests wait on it).</summary>
    internal new Task Loaded { get; } = Task.CompletedTask;

    /// <summary>What the window closed with; null until Save.</summary>
    internal TrimOrder? Result { get; private set; }

    /// <summary>What's kept now; null until the song is read.</summary>
    internal SongTrim? Trim => _splits is { } splits
        ? new SongTrim(splits.Songs[0].Start, splits.Songs[0].End, splits.Fades[0].In, splits.Fades[0].Out, _picture!.Frames) : null;

    private async Task OpenAsync(string path)
    {
        var stop = _stop.Token;
        try
        {
            (_song, _picture, _splits) = await Task.Run(() =>
            {
                var song = SongReader.Read(path, stop, SongTrim.Longest);
                var picture = SoundPicture.Of(song, stop);
                return (song, picture, SongSplits.One(picture.Levels(), trims: true));
            }, stop);
        }
        catch (OperationCanceledException)
        {
            return;   // the window closed
        }
        catch (Exception e) when (e is SongReadException or OutOfMemoryException)
        {
            SummaryText.Text = "";
            ProblemText.Text = $"This song can't be trimmed: {(e is OutOfMemoryException ? "there isn't enough memory free" : e.Message)}.";
            return;
        }
        if (stop.IsCancellationRequested)
            return;
        // Where it already starts and ends in GZJam, when the DJ said.
        if (_set.End is { } end)
            _splits.MoveEdge(End, FrameAt(end));
        if (_set.Start is { } start)
            _splits.MoveEdge(Start, FrameAt(start));
        if (_set is { End: not null, FadeOut: true })
            _splits.Fade(End, UsualFade * Second);
        foreach (var wave in (SplitWave[])[Whole, Closer])
        {
            (wave.Sound, wave.Splits) = (_picture, _splits);
            wave.Cues = _cues.Select(q => (q.At.TotalSeconds * Second, q.Number)).ToList();
        }
        Whole.View = (0, _picture.Frames);
        Tools.IsEnabled = true;
        ChooseEdge(Start, look: true);
        Show(changed: true);
    }

    private static int FrameAt(TimeSpan at) => (int)Math.Round(at.TotalSeconds * Second);

    // ───────────── Its start, end and fades ─────────────

    /// <summary>Goes to the song's start or end, and takes hold of it for the arrow keys.</summary>
    internal void ChooseEdge(SongEdge edge, bool look = true)
    {
        if (_splits is not { } splits)
            return;
        _player!.Stop();
        Whole.ChosenEdge = Closer.ChosenEdge = edge;
        GoTo(splits.PlaceOf(edge));
        if (look)
            LookAt(edge);
        Show();
    }

    internal void MoveEdge(SongEdge edge, int to, bool look = false)
    {
        if (_splits is not { } splits)
            return;
        _player!.Stop();
        splits.MoveEdge(edge, to);
        GoTo(splits.PlaceOf(edge));
        if (look)
            LookAt(edge);
        Show(changed: true);
    }

    internal void Fade(SongEdge edge, int frames)
    {
        _splits?.Fade(edge, frames);
        ChooseEdge(edge);
        Show(changed: true);
    }

    private void LeaveOutSilence()
    {
        if (_splits is not { } splits)
            return;
        splits.Trims = SilenceCheck.IsChecked == true;
        ChooseEdge(Closer.ChosenEdge ?? Start);
        Show(changed: true);
    }

    internal void Reset()
    {
        _splits?.Uncrop(0);
        ChooseEdge(Closer.ChosenEdge ?? Start);
        Show(changed: true);
    }

    // ───────────── Listening ─────────────

    /// <summary>Somewhere in the song: it's played from there, at once if it's playing.</summary>
    internal void ChoosePlace(int at, bool look = true)
    {
        if (_picture is null)
            return;
        bool playing = _player!.Playing;
        _player.Stop();
        Whole.ChosenEdge = Closer.ChosenEdge = null;
        GoTo(at);
        if (look)
            Closer.View = (at - CloseUp / 2, at + CloseUp / 2);
        if (playing)
            PlayOrStop();
        Show();
    }

    internal void PlayOrStop()
    {
        if (_song is not { } song || _player is not { } player)
            return;
        if (player.Playing)
            player.Stop();
        else if (Closer.ChosenEdge == End)
        {
            PlayEdge(End);   // from there on is what isn't saved
            return;
        }
        else
        {
            if (Whole.At >= _picture!.Frames - Second / 2)
                GoTo(0);
            Play(song, 0, Whole.At);
        }
        Show();
    }

    /// <summary>Plays the first seconds of what's kept, or its last, just as they'll be saved, and stops there.</summary>
    internal void PlayEdge(SongEdge edge)
    {
        if (_song is not { } song || Trim is not { } trim)
            return;
        ChooseEdge(edge);
        int length = trim.End - trim.Start, most = Math.Min(length, Check + (edge.IsEnd ? trim.FadeOut : trim.FadeIn)), skip = edge.IsEnd ? length - most : 0;
        Play(trim.Of(song, skip, most), trim.Start + skip, trim.Start + skip);
        Show();
    }

    /// <param name="starts">Where in the song this sound starts, in frames.</param>
    /// <param name="at">Where in the song to play from.</param>
    private void Play(Recording sound, double starts, double at)
    {
        ProblemText.Text = "";
        if (_isGZJamOpen())
        {
            ProblemText.Text = GZJamIsOpen;
            return;
        }
        _playedFrom = starts;
        _player!.Load(sound);
        _player.Position = TimeSpan.FromSeconds((at - starts) / Second);
        ProblemText.Text = _player.Play() ?? "";
    }

    private const string GZJamIsOpen = "GZJam is open, and the sound is its own: close it to listen here, or to save a copy.";

    /// <summary>What the timer does twenty times a second; tests call it, as timers don't run in them.</summary>
    internal void Tick()
    {
        if (_isGZJamOpen())
        {
            _player!.Release();   // at once: it must never be heard in the room
            ProblemText.Text = GZJamIsOpen;
        }
        else if (ProblemText.Text == GZJamIsOpen)
            ProblemText.Text = "";
        if (_player!.Playing)
        {
            double at = _playedFrom + _player.Position.TotalSeconds * Second;
            GoTo(at);
            if (!_dragging && (at < Closer.View.From || at > Closer.View.To - Second))
                Closer.View = (at - 2 * Second, at - 2 * Second + CloseUp);   // on to the next page
        }
        Show();
    }

    // ───────────── What's shown ─────────────

    private void GoTo(double at) => Whole.At = Closer.At = at;

    /// <summary>The closer look at the start or end: more of the song than of what's cut off.</summary>
    private void LookAt(SongEdge edge)
    {
        double from = _splits!.PlaceOf(edge) - CloseUp * (edge.IsEnd ? 0.8 : 0.2);
        Closer.View = (from, from + CloseUp);
    }

    /// <param name="changed">What's kept changed, not only where it's playing.</param>
    private void Show(bool changed = false)
    {
        SaveButton.IsEnabled = Trim is { IsWhole: false } && !_isGZJamOpen();
        if (_splits is not { } splits || Trim is not { } trim)
            return;
        Whole.InvalidateVisual();
        Closer.InvalidateVisual();
        PlayButton.Content = _player!.Playing ? "Stop" : "Play";
        PlaceText.Text = $"{Time(Whole.At)} / {Time(trim.Frames)}";
        if (!changed)
            return;
        _showing = true;
        FadeInBox.SelectedIndex = Array.IndexOf(FadeTimes, splits.FadeOf(Start) / Second);
        FadeOutBox.SelectedIndex = Array.IndexOf(FadeTimes, splits.FadeOf(End) / Second);
        _showing = false;
        ResetButton.IsEnabled = splits.IsCropped(0);
        SummaryText.Text = Describe(trim);
        CuesText.Text = DescribeCues(trim, _cues);
        CuesText.IsVisible = CuesText.Text.Length > 0;
    }

    /// <summary>What's cut, in a DJ's words.</summary>
    internal static string Describe(SongTrim trim)
    {
        if (trim.IsWhole)
            return "Nothing is cut yet: drag the song's start or end.";
        var cuts = new List<string>();
        if (trim.Start > 0)
            cuts.Add($"{Time(trim.Start)} off the start");
        if (trim.End < trim.Frames)
            cuts.Add($"{Time(trim.Frames - trim.End)} off the end");
        return cuts.Count == 0 ? $"Nothing is cut, only faded: {Time(trim.Frames)}." : $"Cuts {string.Join(" and ", cuts)}. The copy is {Time(trim.End - trim.Start)}.";
    }

    /// <summary>What becomes of the song's cues on the copy; empty if it has none.</summary>
    internal static string DescribeCues(SongTrim trim, IReadOnlyList<SongCue> cues)
    {
        TimeSpan cut = TimeSpan.FromSeconds((double)trim.Start / Second), length = TimeSpan.FromSeconds((double)(trim.End - trim.Start) / Second);
        var gone = cues.Where(q => LibraryDatabase.InTrimmed(q.At, cut, length) is not { } at || at >= length).Select(q => q.Number).Order().ToList();
        if (cues.Count == 0)
            return "";
        if (gone.Count == 0)
            return cues.Count == 1 ? "Its cue goes along, at the same place in the music." : "Its cues go along, at the same places in the music.";
        string which = gone.Count == 1 ? $"Cue {gone[0]} is" : $"Cues {string.Join(", ", gone.SkipLast(1))} and {gone[^1]} are";
        return $"{which} in a part that's cut off, so the copy won't have {(gone.Count == 1 ? "it" : "them")}."
            + (gone.Count < cues.Count ? " The others go along, at the same places in the music." : "");
    }

    /// <summary>What the song is marked with: "heart, energy and labels".</summary>
    internal static string DescribeMarks(SongMarks marks)
    {
        var has = new List<string>();
        if (marks.Rating != Rating.Unrated)
            has.Add("heart");
        if (marks.Energy != Energy.Unset)
            has.Add("energy");
        if (marks.Labels.Count > 0)
            has.Add(marks.Labels.Count == 1 ? "label" : "labels");
        return has.Count < 2 ? string.Concat(has) : $"{string.Join(", ", has.SkipLast(1))} and {has[^1]}";
    }

    private static string Time(double frames)
    {
        var at = TimeSpan.FromSeconds(frames / Second);
        return string.Create(CultureInfo.CurrentCulture, $"{(int)at.TotalMinutes}:{at.Seconds:00}{CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator}{at.Milliseconds / 100}");
    }

    internal void Save()
    {
        if (_row is null || Trim is not { IsWhole: false } trim || _isGZJamOpen())
            return;
        Result = new TrimOrder(_row.Path, trim, MoveCheck is { IsVisible: true, IsChecked: true });
        Close(Result);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (_splits is not { } splits || e.Source is ComboBox or ComboBoxItem || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift))
            return;
        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None && e.Source is not CheckBox)
            PlayOrStop();
        else if (e.Key is Key.Left or Key.Right && e.Source is SplitWave)
        {
            int step = (e.KeyModifiers == KeyModifiers.Shift ? Second : Second / 10) * (e.Key == Key.Left ? -1 : 1);
            if (Closer.ChosenEdge is { } edge)
                MoveEdge(edge, splits.PlaceOf(edge) + step, look: splits.PlaceOf(edge) + step < Closer.View.From || splits.PlaceOf(edge) + step > Closer.View.To);
            else
                ChoosePlace(Math.Clamp((int)Whole.At + step, 0, _picture!.Frames), look: false);
        }
        else
            return;
        e.Handled = true;
    }
}
