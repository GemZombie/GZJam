using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Records a turntable, a cassette deck or what the computer plays (#523), where an album's songs
/// are: a source and its level first, then Record. Stopped, the recording is split into songs at
/// the gaps, the splits shown to be moved, and its songs are named and saved as a CD's are
/// (<see cref="CdView"/>). A song's own start, end and fades can be set too (#526). It makes no sound and records nothing while GZJam is open; a recording
/// GZJam's opening stops is kept, as is one not saved when GZCrate closes.
/// </summary>
public partial class RecordView : UserControl
{
    private const int Second = RecordedSound.FramesPerSecond;

    /// <summary>What the closer look shows, in frames.</summary>
    private const double CloseUp = 20 * Second;

    /// <summary>How much of a song's start or end is played to check it, past its fade.</summary>
    private const int Check = 5 * Second;

    /// <summary>The fades to choose from, in seconds.</summary>
    private static readonly int[] FadeTimes = [0, 1, 2, 3, 5, 10];

    private SoundRecorder? _recorder;
    private ISoundSources? _sources;
    private ISoundPlayer? _player;
    private RecordSettings _settings = new();
    private RecordedSound? _sound;
    private SongSplits? _splits;
    private CdAlbum? _album;
    private SoundSource? _source;
    private bool _shown, _working, _starting, _saving, _showing, _gzjamOpen, _finding, _refreshing, _closed, _draggingClose;
    private bool _low;
    private bool _sourceFailed;   // it isn't opened again until the DJ, or plugging it in, says so
    private int _song;   // the one chosen, for its own tools
    private int _from;   // where the part now being recorded starts, in frames
    private string? _problem;

    public RecordView()
    {
        InitializeComponent();
        SourceBox.SelectionChanged += (_, _) =>
        {
            if (!_showing && SourceBox.SelectedItem is SoundSource source)
                Choose(source);
        };
        RecordButton.Click += async (_, _) => await RecordOrStopAsync();
        NewButton.Click += async (_, _) => await NewAsync();
        PlayButton.Click += (_, _) => PlayOrStop();
        SplitButton.Click += (_, _) => Split();
        JoinButton.Click += (_, _) => Join();
        FindButton.Click += (_, _) => FindAgain();
        SilenceCheck.IsCheckedChanged += (_, _) => ShowSilence();
        StartButton.Click += (_, _) => PlayEdge(new SongEdge(_song, IsEnd: false));
        EndButton.Click += (_, _) => PlayEdge(new SongEdge(_song, IsEnd: true));
        UncropButton.Click += (_, _) => Uncrop();
        foreach (var box in (ComboBox[])[FadeInBox, FadeOutBox])
        {
            box.ItemsSource = FadeTimes.Select(t => t == 0 ? "Off" : $"{t} s").ToList();
            box.SelectedIndex = 0;
            box.SelectionChanged += (_, _) =>
            {
                if (!_showing && box.SelectedIndex >= 0)
                    Fade(new SongEdge(_song, ReferenceEquals(box, FadeOutBox)), FadeTimes[box.SelectedIndex] * Second);
            };
        }
        SongsPane.SongChosen += song =>
        {
            if (_refreshing || song == _song)
                return;
            if (_player?.Playing == true)
                TakeSong(song);   // named while another is heard: that goes on
            else
                ChooseEdge(new SongEdge(song, IsEnd: false));
        };
        foreach (var wave in (SplitWave[])[Whole, Close])
        {
            wave.IsLeftOut = song => _album is { } album && song < album.Songs.Count && !album.Songs[song].Rip;
            wave.MarkChosen += mark =>
            {
                _draggingClose = ReferenceEquals(wave, Close);
                ChooseMark(mark, look: !_draggingClose);
            };
            wave.MarkMoved += (mark, to) => MoveMark(mark, to, look: !_draggingClose);
            wave.EdgeChosen += edge =>
            {
                _draggingClose = true;
                ChooseEdge(edge, look: false);
            };
            wave.EdgeMoved += (edge, to) => MoveEdge(edge, to);
            wave.PlaceChosen += at => ChoosePlace(at, look: !ReferenceEquals(wave, Close));
            wave.Dropped += () =>
            {
                _draggingClose = false;
                if (Close.ChosenEdge is null)
                    LookAt(Whole.At);   // an end is dragged a little at a time: the picture stays put
            };
        }
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        SizeChanged += (_, e) =>
        {
            _low = e.NewSize.Height < 620;   // room for the songs in a low window
            Whole.Height = Close.Height = _low ? 38 : 76;
            Classes.Set("low", _low);
            TopBar.Margin = Waves.Margin = new Thickness(0, 0, 0, _low ? 4 : 8);
            TopBar.Padding = Waves.Padding = new Thickness(12, _low ? 5 : 10);
            SongsPane.SetLow(_low);
            ShowState();
        };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) => Tick();
        AttachedToVisualTree += (_, _) => timer.Start();
        DetachedFromVisualTree += (_, _) => timer.Stop();
    }

    /// <summary>What there is to record from, and how a recording is played; the main window sets them, tests have their own.</summary>
    internal void SetUp(ISoundSources sources, ISoundPlayer player)
    {
        _sources = sources;
        _recorder = new SoundRecorder(sources);
        _player = player;
    }

    /// <summary>Where the recording is, and the choices are kept (tests use their own).</summary>
    internal string RecordingFile { get; set; } = RecordedSound.DefaultFile;

    internal string SettingsFile { get; set; } = RecordSettings.DefaultFile;

    /// <summary>Asks before a recording not saved is let go; the main window sets it, tests answer it.</summary>
    internal Func<string, string, string, Task<bool>> Ask { get; set; } = (_, _, _) => Task.FromResult(false);

    /// <summary>The recording's songs, their names and where they go.</summary>
    internal CdView Songs => SongsPane;

    internal SongSplits? Splits => _splits;

    internal RecordedSound? Sound => _sound;

    internal bool IsRecording => _recorder?.IsRecording == true;

    /// <summary>There's something here to come back to.</summary>
    internal bool HasSomething => _sound is not null || _starting;

    /// <summary>Done when what was last asked is: a source opened, a recording started or split (tests wait on it).</summary>
    internal Task Working { get; private set; } = Task.CompletedTask;

    /// <summary>Its line in the list changed.</summary>
    internal event Action? Changed;

    /// <summary>"Recording", or the album's name once it has one.</summary>
    internal string ListName => _album is { Name: var name } && name.Trim().Length > 0 ? name.Trim() : "Recording";

    internal string ListSummary => _sound is null ? _source?.Name ?? "Choose what to record" : IsRecording ? $"Recording now · {Time(_sound.Length)}"
        : $"{(_splits?.Songs.Count is { } songs ? (songs == 1 ? "1 song · " : $"{songs} songs · ") : "")}{Time(_sound.Length)}{(_sound.IsSaved ? "" : ", not saved")}";

    private static string Time(TimeSpan time) => time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    // ───────────── Coming and going ─────────────

    /// <summary>The DJ opened it: the source used last shows its level, and a recording left from last time is here again.</summary>
    internal Task ShowAsync()
    {
        _shown = true;
        return Working = Show();

        async Task Show()
        {
            if (_source is null && _sound is null)
            {
                _settings = KeptSettings.Load<RecordSettings>(SettingsFile);
                _showing = true;
                SilenceCheck.IsChecked = _settings.LeaveOutSilence;
                _showing = false;
                string file = RecordingFile;
                _working = true;
                ShowState();
                var left = await Task.Run(() => RecordedSound.Open(file));
                _working = false;
                if (_closed)
                {
                    left?.Dispose();
                    return;
                }
                if (left is not null)
                {
                    _sound = left;
                    await SplitAsync();
                }
            }
            await FindSourcesAsync();
            await SettleAsync();
        }
    }

    /// <summary>Another album is opened: a recording goes on, but nothing's listened to or played for show.</summary>
    internal void Leave()
    {
        _shown = false;
        _player?.Stop();
        Working = SettleAsync();
    }

    /// <summary>GZCrate closes. A recording not saved is kept for next time.</summary>
    internal void CloseDown()
    {
        _closed = true;
        _player?.Dispose();
        _recorder?.Dispose();
        _sound?.Dispose();
        _sound = null;
    }

    /// <summary>Looks for sources: a USB turntable comes and goes. Not while recording.</summary>
    internal async Task FindSourcesAsync()
    {
        if (_sources is not { } sources || _finding || !_shown || _starting || IsRecording)
            return;
        _finding = true;
        try
        {
            var found = await Task.Run(sources.Find);
            if (_starting || IsRecording || SourceBox.IsDropDownOpen || SourceBox.ItemsSource is IReadOnlyList<SoundSource> now && now.SequenceEqual(found))
                return;
            var before = _source;
            _source = found.FirstOrDefault(s => s.Key == (_source?.Key ?? _settings.Source));
            _showing = true;
            SourceBox.ItemsSource = found;
            SourceBox.SelectedItem = _source;
            _showing = false;
            if (_sound is null)
            {
                if (before is not null && _source is null)
                    _problem = $"{before.Name} isn't plugged in any more.";
                else if (_sourceFailed)
                    (_sourceFailed, _problem) = (false, null);   // something was plugged in or out: try again
            }
        }
        finally
        {
            _finding = false;
        }
        await SettleAsync();
    }

    private void Choose(SoundSource source)
    {
        _source = source;
        (_sourceFailed, _problem) = (false, null);
        _settings = _settings with { Source = source.Key };
        KeptSettings.Save(_settings, SettingsFile);
        Working = SettleAsync();
    }

    /// <summary>Whether a source should be open: to show its level before a recording, or to record.</summary>
    private SoundSource? Wanted => _closed || _gzjamOpen || _sourceFailed ? null : _starting || _shown && _sound is null ? _source : null;

    /// <summary>Opens or lets go the source, off this thread, until it's the one wanted.</summary>
    private async Task SettleAsync()
    {
        if (_recorder is not { } recorder || _working || IsRecording)
            return;
        _working = true;
        try
        {
            while (!Equals(recorder.Source, Wanted))
            {
                ShowState();
                var wanted = Wanted;
                try
                {
                    await Task.Run(() =>
                    {
                        if (wanted is null)
                            recorder.Stop();
                        else
                            recorder.Listen(wanted);
                    });
                }
                catch (SoundSourceException e)
                {
                    _sourceFailed = true;
                    _problem = $"{wanted!.Name} can't be recorded from: {e.Message}.";
                }
            }
        }
        finally
        {
            _working = false;
        }
        ShowState();
        Changed?.Invoke();
    }

    // ───────────── Recording ─────────────

    private const string GZJamIsOpen = "Close GZJam to record: GZCrate leaves the computer and its sound to GZJam while it's open.";

    internal Task RecordOrStopAsync()
    {
        if (_working || _saving)
            return Task.CompletedTask;
        return Working = IsRecording ? StopAsync() : RecordAsync();
    }

    private async Task RecordAsync()
    {
        if (_recorder is not { } recorder || _source is not { } source || _gzjamOpen)
            return;
        _player?.Stop();
        (_sourceFailed, _problem) = (false, null);
        _starting = true;
        try
        {
            await SettleAsync();
            if (recorder.Source is null || _gzjamOpen)
                return;
            if (_sound is null)
            {
                _sound = RecordedSound.Create(RecordingFile, recorder.Rate);
                _sound.From = source.Note;
                _from = 0;
            }
            else if (_sound.Rate != recorder.Rate)
            {
                _problem = $"{source.Name} records at another rate than this recording has: start a new recording for it.";
                return;
            }
            else
            {
                _from = _sound.Frames;
                _sound.IsSaved = false;
            }
            recorder.Record(_sound);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _problem = File.Exists(RecordingFile + ".lock") ? "Another GZCrate is recording." : $"The recording couldn't be started: {e.Message.TrimEnd('.')}.";
        }
        finally
        {
            _starting = false;
            if (!IsRecording)
                await SettleAsync();
            ShowState();
            Changed?.Invoke();
        }
    }

    /// <summary>Stops, and finds the songs in what was recorded. Why it stopped, if the DJ didn't stop it.</summary>
    private async Task StopAsync(string? why = null)
    {
        if (_recorder is not { } recorder || _sound is not { } sound)
            return;
        _working = true;
        ShowState();
        await Task.Run(recorder.Stop);
        _working = false;
        _problem = why ?? (recorder.Problem is { } failed ? Stopped(failed) : null);
        if (sound.Frames - _from < Second)
        {
            // Nothing came, or it was stopped at once: as it was before.
            if (_from == 0)
            {
                LetGo();
                _problem ??= "Nothing was recorded.";
                await SettleAsync();
                ShowState();
                return;
            }
        }
        else if (_from > 0)
            sound.Joins.Add(_from);
        await SplitAsync();
    }

    private static string Stopped(string why) => $"The recording stopped: {why}. What was recorded before that is here.";

    /// <summary>Finds the songs: in all of it, or in the part just added, the ones before it left as they are.</summary>
    private async Task SplitAsync()
    {
        if (_sound is not { } sound)
            return;
        _working = true;
        ShowState();
        bool trims = SilenceCheck.IsChecked == true;
        if (_splits is { } before && _from > 0)
            await Task.Run(() => before.GoOn(sound.Levels(), _from));
        else
            _splits = await Task.Run(() => new SongSplits(sound.Levels(), sound.Joins) { Trims = trims });
        _working = false;
        if (_closed)
            return;
        if (_album is null)
        {
            var drive = new RecordingDrive(sound);
            drive.Contents = ContentsOf(_splits, []);
            string on = sound.Made.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            _album = new CdAlbum(drive, drive.Contents) { Note = sound.From is { } from ? $"Recorded from {from}, {on}" : $"Recorded {on}" };
            _album.PropertyChanged += OnAlbumChanged;
            SongsPane.Show(_album);
        }
        else
            TakeSplits();
        ChooseMark(Math.Max(0, _splits.Marks.ToList().IndexOf(_from)));
        ShowState();
        Changed?.Invoke();
    }

    /// <summary>Another recording: this one goes, once the DJ says so if it isn't saved.</summary>
    internal async Task NewAsync()
    {
        if (_sound is not { } sound || IsRecording || _working || _saving)
            return;
        if (!sound.IsSaved && !await Ask("New recording", $"This recording ({Time(sound.Length)}) isn't saved. Delete it and start another?", "Delete it"))
            return;
        if (!ReferenceEquals(sound, _sound) || IsRecording || _working || _saving)
            return;
        LetGo();
        await FindSourcesAsync();
        await SettleAsync();
        ShowState();
        Changed?.Invoke();
    }

    private void LetGo()
    {
        _player?.Stop();
        _sound?.Delete();
        _sound?.Dispose();
        if (_album is not null)
            _album.PropertyChanged -= OnAlbumChanged;
        (_sound, _splits, _album, _problem, _from) = (null, null, null, null, 0);
        (_song, Close.ChosenEdge) = (0, null);
    }

    // ───────────── The splits ─────────────

    /// <summary>The songs as a CD's tracks. One left out has no number, so the ones after it follow on.</summary>
    private CdContents ContentsOf(SongSplits splits, IReadOnlyList<bool> saved)
    {
        int number = 0;
        return new CdContents(splits.Songs.Select((s, i) => new CdTrack(i >= saved.Count || saved[i] ? ++number : 0, s.Start, s.End - s.Start, true)
            { FadeIn = splits.Fades[i].In, FadeOut = splits.Fades[i].Out }).ToList()) { Rate = _sound!.Rate };
    }

    private void TakeSplits(int? added = null, int? removed = null)
    {
        if (_album is not { } album || _splits is not { } splits)
            return;
        var saved = album.Songs.Select(s => s.Rip).ToList();
        if (removed is { } gone)
            saved.RemoveAt(gone);
        if (added is { } place)
            saved.Insert(place, true);
        _refreshing = true;
        var contents = ContentsOf(splits, saved);
        ((RecordingDrive)album.Drive).Contents = contents;
        album.TakeSongs(contents, added, removed);
        _refreshing = false;
        ShowWaves();
    }

    private void OnAlbumChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_refreshing)
            return;
        if (e.PropertyName == nameof(CdSong.Rip))
            TakeSplits();
        Changed?.Invoke();
    }

    /// <summary>The DJ changed a split: what was saved isn't this any more.</summary>
    private void SplitsChanged(int? added = null, int? removed = null)
    {
        if (_sound is not null)
            _sound.IsSaved = false;
        TakeSplits(added, removed);
        Changed?.Invoke();
    }

    private bool CanChange => _splits is not null && !_saving && !_working && !IsRecording;

    internal void ChooseMark(int mark, bool look = true)
    {
        if (_splits is not { } splits)
            return;
        mark = Math.Clamp(mark, 0, splits.Marks.Count - 1);
        Whole.Chosen = Close.Chosen = mark;
        Close.ChosenEdge = null;
        TakeSong(Math.Min(mark, splits.Songs.Count - 1));
        GoTo(splits.Marks[mark], look);
    }

    internal void MoveMark(int mark, int to, bool look = true)
    {
        if (!CanChange)
            return;
        _splits!.Move(mark, to);
        SplitsChanged();
        GoTo(_splits.Marks[mark], look);
    }

    internal void ChoosePlace(int at, bool look = true)
    {
        Whole.Chosen = Close.Chosen = -1;
        Close.ChosenEdge = null;
        if (_splits is { } splits)
            TakeSong(Math.Clamp(splits.Marks.Count(m => m <= at) - 1, 0, splits.Songs.Count - 1));
        GoTo(at, look);
    }

    // ───────────── One song's start, end and fades (#526) ─────────────

    /// <summary>The song the tools under the pictures are for, and its row.</summary>
    private void TakeSong(int song)
    {
        _song = song;
        SongsPane.ChooseSong(song);
        ShowWaves();
    }

    /// <summary>Goes to a song's start or end, and takes hold of it for the arrow keys.</summary>
    internal void ChooseEdge(SongEdge edge, bool look = true)
    {
        if (_splits is not { } splits || edge.Song >= splits.Songs.Count)
            return;
        Whole.Chosen = Close.Chosen = -1;
        Close.ChosenEdge = edge;
        TakeSong(edge.Song);
        if (look)
            LookAt(edge);
        GoTo(splits.PlaceOf(edge), look: false);
    }

    internal void MoveEdge(SongEdge edge, int to)
    {
        if (!CanChange || edge.Song >= _splits!.Songs.Count)
            return;
        _player?.Stop();
        _splits.MoveEdge(edge, to);
        SplitsChanged();
        GoTo(_splits.PlaceOf(edge), look: false);
    }

    internal void Fade(SongEdge edge, int frames)
    {
        if (!CanChange || edge.Song >= _splits!.Songs.Count)
            return;
        _player?.Stop();
        _splits.Fade(edge, frames);
        SplitsChanged();
        ChooseEdge(edge);
    }

    /// <summary>The song as it was found.</summary>
    internal void Uncrop()
    {
        if (!CanChange || _song >= _splits!.Songs.Count || !_splits.IsCropped(_song))
            return;
        _player?.Stop();
        _splits.Uncrop(_song);
        SplitsChanged();
        ChooseEdge(new SongEdge(_song, Close.ChosenEdge is { IsEnd: true }));
    }

    /// <summary>Plays a song's first seconds, or its last, just as they'll be saved, and stops there.</summary>
    internal void PlayEdge(SongEdge edge)
    {
        if (_player is not { } player || _sound is not { } sound || _splits is not { } splits || edge.Song >= splits.Songs.Count || IsRecording || _working || _saving)
            return;
        player.Stop();
        ChooseEdge(edge);
        if (_gzjamOpen)
            _problem = NotWhileOpen;
        else
        {
            var (start, end) = splits.Songs[edge.Song];
            var (fadeIn, fadeOut) = splits.Fades[edge.Song];
            var song = new CdTrack(0, start, end - start, true) { FadeIn = fadeIn, FadeOut = fadeOut };
            int most = Math.Min(song.Frames, Check + (edge.IsEnd ? fadeOut : fadeIn));
            try
            {
                _problem = player.Play(sound.Part(song, edge.IsEnd, most), sound.Rate, TimeSpan.FromSeconds((double)(edge.IsEnd ? end - most : start) / Second));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _problem = $"The recording can't be read: {e.Message.TrimEnd('.')}.";
            }
        }
        ShowState();
    }

    /// <summary>The closer look at a song's start or end: more of the song than of what's beside it.</summary>
    private void LookAt(SongEdge edge)
    {
        double at = _splits!.PlaceOf(edge), from = at - CloseUp * (edge.IsEnd ? 0.8 : 0.2);
        Close.View = (from, from + CloseUp);
        ShowWaves();
    }

    /// <summary>Goes to a place: it's played from there, at once if it's playing.</summary>
    private void GoTo(int at, bool look)
    {
        Whole.At = Close.At = at;
        if (look)
            LookAt(at);
        if (_player is { Playing: true } player && _sound is { } sound)
            player.Play(sound.Path, TimeSpan.FromSeconds((double)at / Second));
        ShowWaves();
    }

    private void LookAt(double at)
    {
        Close.View = (at - CloseUp / 2, at + CloseUp / 2);
        ShowWaves();
    }

    internal void Split()
    {
        int at = (int)Whole.At;
        if (!CanChange || !_splits!.CanSplit(at))
            return;
        int mark = _splits.Split(at);
        SplitsChanged(added: mark);
        ChooseMark(mark);
    }

    internal void Join()
    {
        int mark = Whole.Chosen;
        if (!CanChange || !_splits!.IsSplit(mark))
            return;
        int at = _splits.Marks[mark];
        _splits.Join(mark);
        SplitsChanged(removed: mark);
        ChoosePlace(at);
    }

    internal void FindAgain()
    {
        if (!CanChange || _sound is not { } sound)
            return;
        _splits!.FindAgain(sound.Joins);
        SplitsChanged();
        ChooseMark(0);
    }

    private void ShowSilence()
    {
        if (_showing)
            return;
        _settings = _settings with { LeaveOutSilence = SilenceCheck.IsChecked == true };
        KeptSettings.Save(_settings, SettingsFile);
        if (!CanChange)
            return;
        _splits!.Trims = _settings.LeaveOutSilence;
        SplitsChanged();
    }

    private const string NotWhileOpen = "Close GZJam to listen here: while it's open, the sound is its own.";

    internal void PlayOrStop()
    {
        if (_player is not { } player || _sound is not { } sound || IsRecording || _working)
            return;
        _problem = null;
        if (player.Playing)
            player.Stop();
        else if (Close.ChosenEdge is { IsEnd: true } end)
        {
            PlayEdge(end);   // from there on is what isn't saved
            return;
        }
        else if (_gzjamOpen)
            _problem = NotWhileOpen;
        else
        {
            if (Whole.At >= sound.Frames - Second / 2)
                Whole.At = Close.At = 0;
            _problem = player.Play(sound.Path, TimeSpan.FromSeconds(Whole.At / Second));
        }
        ShowState();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (_sound is null || IsRecording || e.Source is TextBox || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox)
            return;
        bool wave = e.Source is SplitWave;
        int step = e.KeyModifiers == KeyModifiers.Shift ? Second : Second / 10;
        if (e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift))
            return;
        switch (e.Key)
        {
            case Key.Space when e.Source is SplitWave or Button { Name: nameof(PlayButton) }: PlayOrStop(); break;
            case Key.Left or Key.Right when wave:
                step = e.Key == Key.Left ? -step : step;
                if (Close.ChosenEdge is { } edge)
                {
                    MoveEdge(edge, _splits!.PlaceOf(edge) + step);
                    if (Whole.At < Close.View.From || Whole.At > Close.View.To)
                        LookAt(edge);
                    break;
                }
                if (Whole.Chosen >= 0)
                    MoveMark(Whole.Chosen, _splits!.Marks[Whole.Chosen] + step);
                else
                    ChoosePlace(Math.Clamp((int)Whole.At + step, 0, _sound.Frames));
                break;
            case Key.Delete when wave: Join(); break;
            default: return;
        }
        e.Handled = true;
    }

    // ───────────── Saving ─────────────

    /// <summary>The songs are being saved, or are done: nothing here changes meanwhile.</summary>
    internal void SetSaving(bool saving)
    {
        _saving = saving;
        if (saving)
            _player?.Stop();
        SongsPane.SetRipping(saving);
        ShowState();
    }

    internal void ShowResult(CdRip saved)
    {
        SongsPane.ShowResult(saved);
        if (_sound is not null && saved is { Stopped: false, GaveUp: null, Failed.Count: 0 })
            _sound.IsSaved = true;
        ShowState();
        Changed?.Invoke();
    }

    // ───────────── What's shown ─────────────

    /// <summary>GZJam opened, or closed: a recording it interrupts is kept.</summary>
    internal void SetGZJamOpen(bool open)
    {
        if (open == _gzjamOpen)
            return;
        _gzjamOpen = open;
        if (open)
            _player?.Stop();   // at once: it must never be heard in the room
        if (open && IsRecording && !_working)
            Working = StopAsync("The recording stopped when GZJam opened. What was recorded before that is here.");
        else
            Working = SettleAsync();
        SongsPane.ShowPlan();
        ShowState();
    }

    /// <summary>What the timer does twenty times a second; tests call it, as timers don't run in them.</summary>
    internal void Tick()
    {
        if (_recorder is not { } recorder || _closed)
            return;
        if (recorder.Source is not null)
        {
            var (left, right) = recorder.TakePeaks();
            Meter.Show(left, right);
            if (!_working && recorder.Problem is { } why)
            {
                if (IsRecording)
                    Working = StopAsync(Stopped(why));
                else
                {
                    _sourceFailed = true;
                    _problem = $"{recorder.Source.Name}: {why}.";
                    Working = SettleAsync();
                }
            }
        }
        if (IsRecording)
        {
            ShowWaves();
            Changed?.Invoke();
        }
        else if (_player is { Playing: true } player)
        {
            double at = player.Position.TotalSeconds * Second;
            Whole.At = Close.At = at;
            if (!_draggingClose && (at < Close.View.From || at > Close.View.To - Second))
                Close.View = (at - 2 * Second, at - 2 * Second + CloseUp);   // on to the next page
            ShowWaves();
        }
        ShowState();
    }

    private void ShowWaves()
    {
        Whole.Sound = Close.Sound = _sound?.Picture;
        Whole.Splits = Close.Splits = IsRecording || _working ? null : _splits;
        Whole.View = (0, Math.Max(IsRecording ? 60 * Second : 1, _sound?.Frames ?? 0));
        Whole.InvalidateVisual();
        Close.InvalidateVisual();
        PlaceText.Text = _sound is null ? "" : At(Whole.At);
        SplitButton.IsEnabled = CanChange && _splits!.CanSplit((int)Whole.At);
        JoinButton.IsEnabled = CanChange && _splits!.IsSplit(Whole.Chosen);
        FindButton.IsEnabled = SilenceCheck.IsEnabled = CanChange;
        ShowSong();

        static string At(double frames)
        {
            var at = TimeSpan.FromSeconds(frames / Second);
            return string.Create(CultureInfo.CurrentCulture, $"{(int)at.TotalMinutes}:{at.Seconds:00}{CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator}{at.Milliseconds / 100}");
        }
    }

    /// <summary>The tools of the song chosen; one left out has nothing to set.</summary>
    private void ShowSong()
    {
        if (_splits is not { } splits || _song >= splits.Songs.Count)
            return;
        SongText.Text = $"Song {_song + 1}";
        bool saved = _album is not { } album || _song >= album.Songs.Count || album.Songs[_song].Rip;
        StartButton.IsEnabled = EndButton.IsEnabled = saved && !_working && !_saving;
        FadeInBox.IsEnabled = FadeOutBox.IsEnabled = saved && CanChange;
        UncropButton.IsEnabled = saved && CanChange && splits.IsCropped(_song);
        bool showing = _showing;
        _showing = true;
        FadeInBox.SelectedIndex = Array.IndexOf(FadeTimes, splits.FadeOf(new SongEdge(_song, IsEnd: false)) / Second);
        FadeOutBox.SelectedIndex = Array.IndexOf(FadeTimes, splits.FadeOf(new SongEdge(_song, IsEnd: true)) / Second);
        _showing = showing;
    }

    private void ShowState()
    {
        bool recording = IsRecording, done = _sound is not null && !recording;
        SourceBox.IsEnabled = !recording && !_working && !_saving;
        Meter.IsVisible = !done;
        if (_recorder?.Source is null)
            Meter.Clear();
        TimeText.Text = _sound is null ? "" : Time(_sound.Length);
        RecordText.Text = recording ? "STOP" : done ? "RECORD MORE" : "RECORD";
        Avalonia.Controls.ToolTip.SetTip(RecordButton, recording ? "Stop recording" : done ? "Go on at the end of this recording, with the record's other side, say" : "Record from the source chosen");
        RecordDot.IsVisible = !recording;
        StopSquare.IsVisible = recording;
        RecordButton.IsEnabled = !_working && !_saving && (recording || !_gzjamOpen && _source is not null);
        NewButton.IsVisible = done;
        NewButton.IsEnabled = !_working && !_saving;
        Waves.IsVisible = _sound is not null;
        Close.IsVisible = SplitTools.IsVisible = SongTools.IsVisible = done && _splits is not null;
        PlayButton.Content = _player?.Playing == true ? "Stop" : "Play";
        PlayButton.IsEnabled = !_working && !_saving;
        SongsPane.IsVisible = done && _album is not null;
        Help.IsVisible = !SongsPane.IsVisible;
        HelpTitle.Text = recording ? "Recording" : "Record";
        HelpText.Text = HelpFor(recording);
        var (said, trouble) = Say(recording, done);
        StateText.Text = said;
        StateText.IsVisible = trouble || !_low || !done || _working || _sound!.IsSaved;
        StateText.Foreground = this.TryFindResource(trouble ? "ProblemBrush" : "MutedBrush", ActualThemeVariant, out var brush) ? brush as IBrush : null;
        ShowWaves();
    }

    private string HelpFor(bool recording)
    {
        if (recording)
            return "You can look at your albums meanwhile: the recording goes on. Press Stop at the end of the side. The songs are found then, for you to name and save.";
        return "Record a turntable, a cassette deck or a mixer plugged into this computer"
            + (OperatingSystem.IsMacOS() ? "" : ", or what the computer itself is playing")
            + ". Choose it above, check that its level moves, and press Record. A whole side of a record is split into its songs, which you then name and save into your music.";
    }

    private (string Text, bool Trouble) Say(bool recording, bool done)
    {
        if (_problem is { } problem)
            return (problem, true);
        if (_working && !recording)
            return (_sound is not null ? "Finding the songs…" : "Opening…", false);
        if (_gzjamOpen)
            return (GZJamIsOpen, true);
        if (done)
            return (_sound!.IsSaved ? "Saved. Record more, or start a new recording."
                : "Drag a split, or a song's start or end below, and play it to check. Then name the songs and save them.", false);
        if (_recorder?.Source is not { } source)
            return (SourceBox.ItemsSource is IReadOnlyList<SoundSource> { Count: 0 } ? "There's nothing to record from: plug in a turntable, a cassette deck or a mixer, by USB or into the line input."
                : "Choose what to record.", false);
        if (!source.IsComputer && _recorder.SinceCutOff < TimeSpan.FromSeconds(4))
            return ("Too loud: the loudest moments are cut off. Turn the input down, on the mixer or in the computer's sound settings.", true);
        var silent = _recorder.SinceSound;
        if (silent > TimeSpan.FromSeconds(recording ? 10 : 4))
            return ($"No sound {(recording ? $"for {(int)silent.TotalSeconds} seconds" : "yet")}. " + (source.IsComputer ? "Is something playing, and on this output?"
                : OperatingSystem.IsLinux() ? "Is it playing, and is this the right input?"
                : "Is it playing, and may GZCrate use the microphone? The computer's privacy settings count every input as one."), recording);
        if (recording)
            return ("Recording." + (_recorder.RoomFor(RecordingFile) is { TotalHours: < 6 } room ? $" There's room for about {(room.TotalHours >= 2 ? $"{(int)room.TotalHours} hours" : $"{(int)room.TotalMinutes} minutes")} more." : ""), false);
        return (source.IsComputer ? "Everything this computer plays is recorded, notification sounds too: turn those off first."
            : "Play a loud part to check the level: it should reach amber, and never stay in red.", false);
    }
}
