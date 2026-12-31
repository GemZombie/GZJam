using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Trims a song the DJ already has (#526): START and END dragged in the picture, or placed exactly
/// close up (#589), and fades. It opens with the silence at its ends left out, or the start and end
/// the DJ set in GZJam. <i>Crop</i> closes it with what to save, over an MP3 itself (#590) or as a copy;
/// Cancel with null. It makes no sound and saves nothing while GZJam is open: the room's sound is GZJam's.
/// </summary>
public partial class TrimWindow : Window
{
    private const int Second = RecordedSound.FramesPerSecond;

    /// <summary>What's seen close up, in frames.</summary>
    private const double CloseUp = 20 * Second;

    /// <summary>How much of the start or end is played to check it, past its fade.</summary>
    private const int Check = 5 * Second;

    /// <summary>The fade for an end that fades in GZJam, in seconds: GZJam's usual.</summary>
    private const int UsualFade = 5;

    private static readonly int[] FadeTimes = [0, 1, 2, 3, 5, 10];
    private static readonly SongEdge Start = new(0, IsEnd: false), End = new(0, IsEnd: true);

    /// <summary>Kept while GZCrate is open: an MP3 is cropped itself, or a copy is saved.</summary>
    private static bool s_over = true;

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
    private bool _showing, _dragging, _over;
    private readonly bool _hasMarks;
    private readonly Func<string?>? _whyNotOver;

    public TrimWindow() => InitializeComponent();

    /// <param name="cues">The song's cues in GZJam, to show where they are.</param>
    /// <param name="set">Where the DJ set it to start and end in GZJam.</param>
    /// <param name="marks">The song's heart, energy and labels, to offer to move to the copy.</param>
    /// <param name="whyNotOver">Why an MP3 can't be cropped itself, read off the window's thread; null from it: it can.</param>
    internal TrimWindow(SongRow song, IReadOnlyList<SongCue> cues, ManualTrim set, SongMarks marks, IComparePlayer player, Func<bool> isGZJamOpen,
        Func<string?>? whyNotOver = null) : this()
    {
        _hasMarks = !marks.IsEmpty;
        bool isMp3 = song.Path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase);
        _whyNotOver = isMp3 ? whyNotOver : null;
        ShowSaves();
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
        Wave.EdgeChosen += edge =>
        {
            _dragging = true;
            ChooseEdge(edge);
        };
        Wave.EdgeMoved += (edge, to) => MoveEdge(edge, to);
        Wave.PlaceChosen += ChoosePlace;
        Wave.Dropped += () => _dragging = false;
        WholeKey.Click += (_, _) => LookAt(null);
        StartKey.Click += (_, _) => LookAt(Start);
        EndKey.Click += (_, _) => LookAt(End);
        foreach (var (key, edge, by) in ((RepeatButton, SongEdge, int)[])[(StartEarlier, Start, -1), (StartLater, Start, 1), (EndEarlier, End, -1), (EndLater, End, 1)])
            key.Click += (_, _) => Nudge(edge, by * Second / 10.0);
        OverKey.Click += (_, _) => SaveOver(true);
        CopyKey.Click += (_, _) => SaveOver(false);
        PlayButton.Click += (_, _) => PlayOrStop();
        StartButton.Click += (_, _) => PlayEdge(Start);
        EndButton.Click += (_, _) => PlayEdge(End);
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
        string? whyNotOver = null;
        try
        {
            (_song, _picture, _splits) = await Task.Run(() =>
            {
                var song = SongReader.Read(path, stop, SongTrim.Longest);
                var picture = SoundPicture.Of(song, stop);
                whyNotOver = _whyNotOver?.Invoke();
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
        (Wave.Sound, Wave.Splits) = (_picture, _splits);
        Wave.Cues = _cues.Select(q => (q.At.TotalSeconds * Second, q.Number)).ToList();
        Tools.IsEnabled = LookKeys.IsEnabled = true;
        if (_whyNotOver is not null)
        {
            OverPart.IsVisible = true;
            OverKey.IsEnabled = whyNotOver is null;
            _whyCopy = whyNotOver;
            _over = s_over && whyNotOver is null;
            ShowSaves();
        }
        LookAt(null);
        ChooseEdge(Start);
        Show(changed: true);
    }

    private string? _whyCopy;

    // ───────────── Over the MP3, or a copy ─────────────

    /// <summary>An MP3 is cropped itself, or a FLAC copy is saved.</summary>
    internal void SaveOver(bool over)
    {
        s_over = over;
        _over = over && OverKey.IsEnabled;
        ShowSaves();
        Show(changed: true);
    }

    /// <summary>What Crop will do with the DJ's file, said before it's pressed.</summary>
    private void ShowSaves()
    {
        OverKey.IsChecked = _over;
        CopyKey.IsChecked = !_over;
        MoveCheck.IsVisible = _hasMarks && !_over;
        SavesText.Text = _over ? $"Saved over the MP3, with no loss of quality. The MP3 as it was goes to the {RecycleBin.Name}, and Undo brings it back."
            : (_whyCopy is { } why ? why + ". " : "") + "Saved as a new FLAC beside the song. Your own file never changes.";
    }

    private static int FrameAt(TimeSpan at) => (int)Math.Round(at.TotalSeconds * Second);

    // ───────────── Its start, end and fades ─────────────

    /// <summary>Goes to the song's start or end, and takes hold of it for the arrow keys.</summary>
    internal void ChooseEdge(SongEdge edge)
    {
        if (_splits is not { } splits)
            return;
        _player!.Stop();
        Wave.ChosenEdge = edge;
        Wave.At = splits.PlaceOf(edge);
        InSight(Wave.At);
        Show();
    }

    internal void MoveEdge(SongEdge edge, int to)
    {
        if (_splits is not { } splits)
            return;
        _player!.Stop();
        splits.MoveEdge(edge, to);
        Wave.At = splits.PlaceOf(edge);
        InSight(Wave.At);
        Show(changed: true);
    }

    /// <summary>A little earlier or later.</summary>
    private void Nudge(SongEdge edge, double by)
    {
        if (_splits is not { } splits)
            return;
        Wave.ChosenEdge = edge;
        MoveEdge(edge, splits.PlaceOf(edge) + (int)Math.Round(by, MidpointRounding.AwayFromZero));
    }

    internal void Fade(SongEdge edge, int frames)
    {
        _splits?.Fade(edge, frames);
        ChooseEdge(edge);
        Show(changed: true);
    }

    internal void Reset()
    {
        _splits?.Uncrop(0);
        ChooseEdge(Wave.ChosenEdge ?? Start);
        Show(changed: true);
    }

    // ───────────── The picture ─────────────

    private bool SeesWhole => WholeKey.IsChecked == true;

    /// <summary>All of the song (null), or the seconds around its start or end.</summary>
    internal void LookAt(SongEdge? edge)
    {
        (WholeKey.IsChecked, StartKey.IsChecked, EndKey.IsChecked) = (edge is null, edge == Start, edge == End);
        if (_picture is null)
            return;
        if (edge is not { } close)
        {
            Wave.View = (0, _picture.Frames);
            Show();
            return;
        }
        double at = _splits!.PlaceOf(close);
        Wave.View = (at - CloseUp / 2, at + CloseUp / 2);
        ChooseEdge(close);
    }

    /// <summary>Close up, a place out of the picture is brought into it; not under a finger that's dragging.</summary>
    private void InSight(double at)
    {
        if (!SeesWhole && !_dragging && (at < Wave.View.From || at > Wave.View.To))
            Wave.View = (at - CloseUp / 2, at + CloseUp / 2);
    }

    // ───────────── Listening ─────────────

    /// <summary>Somewhere in the song: it's played from there, at once if it's playing.</summary>
    internal void ChoosePlace(int at)
    {
        if (_picture is null)
            return;
        bool playing = _player!.Playing;
        _player.Stop();
        Wave.ChosenEdge = null;
        Wave.At = at;
        InSight(at);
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
        else if (Wave.ChosenEdge == End)
        {
            PlayEdge(End);   // from there on is what isn't saved
            return;
        }
        else
        {
            if (Wave.At >= _picture!.Frames - Second / 2)
                Wave.At = 0;
            Play(song, 0, Wave.At);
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
            Wave.At = at;
            if (!SeesWhole && !_dragging && (at < Wave.View.From || at > Wave.View.To - Second))
                Wave.View = (at - 2 * Second, at - 2 * Second + CloseUp);   // on to the next page
        }
        Show();
    }

    // ───────────── What's shown ─────────────

    /// <param name="changed">What's kept changed, not only where it's playing.</param>
    private void Show(bool changed = false)
    {
        SaveButton.IsEnabled = Trim is { IsWhole: false } && !_isGZJamOpen();
        if (_splits is not { } splits || Trim is not { } trim)
            return;
        Wave.InvalidateVisual();
        PlayButton.Content = _player!.Playing ? "Stop" : "Play";
        PlaceText.Text = $"{Time(Wave.At)} / {Time(trim.Frames)}";
        if (!changed)
            return;
        _showing = true;
        FadeInBox.SelectedIndex = Array.IndexOf(FadeTimes, splits.FadeOf(Start) / Second);
        FadeOutBox.SelectedIndex = Array.IndexOf(FadeTimes, splits.FadeOf(End) / Second);
        _showing = false;
        ResetButton.IsEnabled = splits.IsCropped(0);
        (StartText.Text, EndText.Text) = (Time(trim.Start), Time(trim.End));
        SummaryText.Text = Describe(trim);
        CuesText.Text = DescribeCues(trim, _cues, _over);
        CuesText.IsVisible = CuesText.Text.Length > 0;
    }

    /// <summary>What's cut, in a DJ's words.</summary>
    internal static string Describe(SongTrim trim)
    {
        if (trim.IsWhole)
            return "Nothing is cut yet: drag START or END.";
        var cuts = new List<string>();
        if (trim.Start > 0)
            cuts.Add($"{Time(trim.Start)} off the start");
        if (trim.End < trim.Frames)
            cuts.Add($"{Time(trim.Frames - trim.End)} off the end");
        return cuts.Count == 0 ? $"Nothing is cut, only faded: {Time(trim.Frames)}." : $"Cuts {string.Join(" and ", cuts)}. The song will be {Time(trim.End - trim.Start)}.";
    }

    /// <summary>What becomes of the song's cues; empty if it has none.</summary>
    /// <param name="over">The song itself is cropped, rather than a copy.</param>
    internal static string DescribeCues(SongTrim trim, IReadOnlyList<SongCue> cues, bool over = false)
    {
        TimeSpan cut = TimeSpan.FromSeconds((double)trim.Start / Second), length = TimeSpan.FromSeconds((double)(trim.End - trim.Start) / Second);
        var gone = cues.Where(q => LibraryDatabase.InTrimmed(q.At, cut, length) is not { } at || at >= length).Select(q => q.Number).Order().ToList();
        if (cues.Count == 0)
            return "";
        if (gone.Count == 0 && over)
            return cues.Count == 1 ? "Its cue stays at the same place in the music." : "Its cues stay at the same places in the music.";
        if (gone.Count == 0)
            return cues.Count == 1 ? "Its cue goes along, at the same place in the music." : "Its cues go along, at the same places in the music.";
        string which = gone.Count == 1 ? $"Cue {gone[0]} is" : $"Cues {string.Join(", ", gone.SkipLast(1))} and {gone[^1]} are";
        return $"{which} in a part that's cut off, {(over ? $"and {(gone.Count == 1 ? "goes" : "go")} with it" : $"so the copy won't have {(gone.Count == 1 ? "it" : "them")}")}."
            + (gone.Count == cues.Count ? "" : over ? " The others stay at the same places in the music." : " The others go along, at the same places in the music.");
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

    private static string Time(double frames) => Time(TimeSpan.FromSeconds(frames / Second));

    /// <summary>"3:09.8".</summary>
    internal static string Time(TimeSpan at)
    {
        return string.Create(CultureInfo.CurrentCulture, $"{(int)at.TotalMinutes}:{at.Seconds:00}{CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator}{at.Milliseconds / 100}");
    }

    internal void Save()
    {
        if (_row is null || Trim is not { IsWhole: false } trim || _isGZJamOpen())
            return;
        Result = new TrimOrder(_row.Path, trim, MoveCheck is { IsVisible: true, IsChecked: true }, _over);
        Close(Result);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (_splits is null || e.Source is ComboBox or ComboBoxItem || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift))
            return;
        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None && e.Source is not CheckBox)
            PlayOrStop();
        else if (e.Key is Key.Left or Key.Right && e.Source is SplitWave)
        {
            double step = (e.KeyModifiers == KeyModifiers.Shift ? Second : Second / 10.0) * (e.Key == Key.Left ? -1 : 1);
            if (Wave.ChosenEdge is { } edge)
                Nudge(edge, step);
            else
                ChoosePlace(Math.Clamp((int)(Wave.At + step), 0, _picture!.Frames));
        }
        else
            return;
        e.Handled = true;
    }
}
