using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GZJam.Audio;
using GZJam.Library;
using Microsoft.Data.Sqlite;

namespace GZCrate.App;

/// <summary>
/// The player under the songs (#593): to hear a song, decide where it goes, and hear the next. It
/// plays through the list it was started in, whatever is looked at meanwhile, and a song plays on
/// while it's tagged, renamed or moved. Only while GZJam is closed: it stops and lets the output go
/// the moment GZJam opens, so it's never heard at a dance.
/// </summary>
public partial class MainWindow
{
    private static readonly TimeSpan Hop = TimeSpan.FromSeconds(10), NearStart = TimeSpan.FromSeconds(3);

    private ListenSettings _listen = new();
    private string _listenFile = "";
    private ISongPlayer? _player;
    private DispatcherTimer? _listenTimer;
    private string? _heard;   // the song in the player, by path
    private List<string> _playOrder = [];   // the list it's in, as it was last seen there
    private int _listenAsked;
    private bool _playWanted, _showingListen;   // _playWanted: it plays as soon as it's loaded
    private string? _listenProblem;
    private CancellationTokenSource? _drawing;

    /// <summary>Makes the player when it's first needed; tests have one that makes no sound.</summary>
    internal Func<ISongPlayer>? NewSongPlayer { get; set; }

    private ISongPlayer Player => _player ??= NewSongPlayer?.Invoke() ?? new SongPlayer(Output);

    /// <summary>Where GZCrate plays, in every window: out loud or in the headphones, as chosen beside the player.</summary>
    private (AudioDevice? Device, string? Why) Output() => PlayOutput.Find(SettingsFile, _listen.Phones);

    /// <summary>Done when the song last asked for is loaded and its picture is there (tests wait on it).</summary>
    internal Task Listening { get; private set; } = Task.CompletedTask;

    /// <summary>The path of the song in the player; null for none.</summary>
    internal string? Heard => _heard;

    internal ListenSettings Listen => _listen;

    /// <summary>Where how the DJ listens is kept (tests use their own); set, it's read.</summary>
    internal string ListenSettingsFile
    {
        get => _listenFile;
        set
        {
            _listenFile = value;
            _listen = KeptSettings.Load<ListenSettings>(value);
            ShowListening();
        }
    }

    private void Keep(ListenSettings listen)
    {
        _listen = listen;
        if (_listenFile.Length > 0)
            KeptSettings.Save(listen, _listenFile);
        ShowListening();
    }

    private void SetUpListening()
    {
        PlayKey.Click += (_, _) => PlayOrPause();
        NextSongKey.Click += (_, _) => Skip(1);
        PreviousSongKey.Click += (_, _) => Skip(-1);
        PlayOnKey.Click += (_, _) => Keep(_listen with { PlayOn = PlayOnKey.IsChecked == true });
        PlayOnMenu.Click += (_, _) => Keep(_listen with { PlayOn = PlayOnMenu.IsChecked });
        SpeakersKey.Click += (_, _) => PlayThrough(phones: false);
        PhonesKey.Click += (_, _) => PlayThrough(phones: true);
        ListenVolume.ValueChanged += (_, _) =>
        {
            if (_showingListen)
                return;
            _listen = _listen with { Volume = ListenVolume.Value / 100 };
            if (_player is { } player)
                player.Volume = _listen.Volume;
        };
        // Kept once it's let go, not at every step of the way.
        ListenVolume.AddHandler(PointerReleasedEvent, (_, _) => Keep(_listen), RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        ListenVolume.LostFocus += (_, _) => Keep(_listen);
        ListenSeek.SeekRequested += (_, at) => SeekTo(Player.Length * at);
        PlaySongMenu.Click += (_, _) => PlaySelected();
        PauseMenu.Click += (_, _) => PlayOrPause();
        NextSongMenu.Click += (_, _) => Skip(1);
        PreviousSongMenu.Click += (_, _) => Skip(-1);
        SongsPlayItem.Click += (_, _) => PlaySelected();
        SongGrid.AddHandler(DoubleTappedEvent, (_, e) =>
        {
            var at = e.Source as Avalonia.Visual;
            if (at?.FindAncestorOfType<Button>(includeSelf: true) is null   // a heart or an energy, tapped twice
                && at?.FindAncestorOfType<DataGridRow>(includeSelf: true) is { DataContext: SongRow row })
                Listening = ListenAsync(row);
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnListenKey, RoutingStrategies.Tunnel);   // before the table moves down on Enter, or a key pressed last takes the space bar
        SizeChanged += (_, e) => LayOutListening(e.NewSize.Height < LowWindow);
        LayOutListening(low: false);
        ListenKeys.SizeChanged += (_, _) => KeepWordsClear();
        _listenTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _listenTimer.Tick += (_, _) => ListenTick();
    }

    private void OnListenKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || _recordOpen || !Editor.IsVisible || e.Source is TextBox || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift))
            return;
        var at = e.Source as Avalonia.Visual;
        bool inTable = SongGrid.IsKeyboardFocusWithin && at?.FindAncestorOfType<ContextMenu>(includeSelf: true) is null;
        bool inPlayer = ListenPane.IsKeyboardFocusWithin;
        bool elsewhere = at?.FindAncestorOfType<MenuBase>(includeSelf: true) is not null || at is ComboBox or ComboBoxItem or MenuItem;
        bool shift = e.KeyModifiers == KeyModifiers.Shift;
        switch (e.Key)
        {
            // A key elsewhere in the window that has the focus keeps its space bar.
            case Key.Space when !shift && !elsewhere && at != TapPad && (inTable || inPlayer || at is not (Button or CheckBox or ListBoxItem { DataContext: LibraryItem { Folds: true } })): PlayOrPause(); break;
            case Key.N when !elsewhere: Skip(shift ? -1 : 1); break;
            case >= Key.D1 and <= Key.D9 when !shift && !elsewhere: PressKey(e.Key - Key.D0); break;
            case >= Key.NumPad1 and <= Key.NumPad9 when !shift && !elsewhere: PressKey(e.Key - Key.NumPad0); break;
            case Key.H when !shift && !elsewhere: GiveHeard(Rating.Loved); break;
            case Key.X when !shift && !elsewhere: GiveHeard(Rating.Rejected); break;
            case Key.E when !shift && !elsewhere: NextEnergyOfHeard(); break;
            case Key.C when !shift && !elsewhere: CueHere(); break;
            case Key.T when !shift && !elsewhere: TapKey(); break;
            case Key.Enter when !shift && inTable && _selected.Count > 0: PlaySelected(); break;
            case Key.Left or Key.Right when !shift && inTable && _heard is not null && _player?.IsLoaded == true:
                SeekTo(Player.Position + (e.Key == Key.Right ? Hop : -Hop));
                break;
            default: return;
        }
        e.Handled = true;
    }

    // ───────────── Playing ─────────────

    /// <summary>Why nothing can be played now; null when it can.</summary>
    private string? WhyNotListen() => _isGZJamOpen() ? "GZJam is open, and the sound is its own: close it to listen here."
        : RecordPane.IsRecording ? "GZCrate is recording: stop that first to listen." : null;

    /// <summary>Plays the selected song from its start; of several, the first.</summary>
    internal void PlaySelected()
    {
        if (FirstSelected() is { } row)
            Listening = ListenAsync(row);
    }

    private SongRow? FirstSelected() => _selected.Count switch
    {
        0 => null,
        1 => _selected[0],
        _ => _selected.ToHashSet() is var chosen ? Songs.FirstOrDefault(chosen.Contains) : null,
    };

    /// <summary>PLAY: on from where it was, or with no song in the player, the selected one or the list's first.</summary>
    internal void PlayOrPause()
    {
        if (_player is { IsLoaded: true } player && _heard is not null)
        {
            if (player.Playing)
            {
                player.Pause();
                _playWanted = false;
            }
            else
                StartSound();
            ShowListening();
        }
        else
        {
            var row = (_heard is { } path ? RowAt(path) : null) ?? FirstSelected() ?? Songs.FirstOrDefault();
            if (row is not null)
                Listening = ListenAsync(row);
        }
    }

    private void StartSound()
    {
        _listenProblem = WhyNotListen() ?? Player.Play();
        _playWanted = _listenProblem is null;
        if (_playWanted)
            _listenTimer?.Start();
    }

    /// <summary>Plays a song from its start, in place of the one before.</summary>
    internal async Task ListenAsync(SongRow row)
    {
        int asked = ++_listenAsked;
        _listenProblem = WhyNotListen();
        if (_listenProblem is not null)
        {
            ShowListening();
            return;
        }
        bool again = _heard == row.Path && _player is { IsLoaded: true };
        if (again)
        {
            Player.Position = TimeSpan.Zero;
            StartSound();
            ShowListening();
            return;
        }
        _drawing?.Cancel();
        var stop = (_drawing = new CancellationTokenSource()).Token;
        SetHeard(row);
        TakeOrder();
        _playWanted = true;
        ListenSeek.Waveform = null;
        string path = row.Path;
        _player?.Unload();
        ShowListening();

        var (picture, gain) = await Task.Run(() => Known(path, _database, SettingsFile));
        if (asked != _listenAsked)
            return;
        var player = Player;
        player.Volume = _listen.Volume;
        string? why = await player.LoadAsync(path, gain);
        if (asked != _listenAsked)
            return;
        if (why is not null)
        {
            _playWanted = false;
            _listenProblem = $"“{Path.GetFileName(path)}” can't be played: {why}.";
            ShowListening();
            return;
        }
        ListenSeek.Waveform = picture;
        if (_playWanted)
            StartSound();
        _listenTimer?.Start();
        ShowListening();
        if (_listen.PlayOn && Beside(1) is { } next)
            player.ReadAhead(next.Path);
        if (picture is null && !player.HoldsFile && await player.DrawAsync(path, stop) is { } drawn && asked == _listenAsked)
            ListenSeek.Waveform = drawn;
    }

    /// <summary>What GZJam knows of a song from analyzing it: its picture, and how far to turn it up or down, as GZJam does.</summary>
    private static (Waveform? Picture, double GainDb) Known(string path, LibraryDatabase? library, string settingsFile)
    {
        try
        {
            if (library is null || FileVersion.Of(path) is not { } version || library.GetAnalysis(path, version) is not { } analysis)
                return (null, 0);
            return (Waveform.FromBytes(analysis.Waveform),
                analysis.Lufs is { } lufs && PlayOutput.MatchesLoudness(settingsFile) ? LoudnessMatch.GainDb(lufs, analysis.PeakDb) : 0);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            return (null, 0);
        }
    }

    internal void SeekTo(TimeSpan to)
    {
        if (_player is not { IsLoaded: true } player)
            return;
        // Not quite the end: the song would be over, and the next one on, at a slip of the finger.
        var last = player.Length - TimeSpan.FromSeconds(1);
        player.Position = to < TimeSpan.Zero ? TimeSpan.Zero : to > last && last > TimeSpan.Zero ? last : to;
        ShowListening();
    }

    /// <summary>The next song in the list, or the one before; a song well under way goes back to its start first.</summary>
    internal void Skip(int step)
    {
        if (step < 0 && _player is { IsLoaded: true } player && player.Position > NearStart)
        {
            SeekTo(TimeSpan.Zero);
            return;
        }
        if (_heard is null)
        {
            PlayOrPause();
            return;
        }
        if (Beside(step) is { } row)
            GoTo(row);
    }

    /// <summary>
    /// Plays a song next to the one heard. If that one alone was selected, the selection goes along, so
    /// the tags shown are those of the song heard; but not from under a tag being typed.
    /// </summary>
    private void GoTo(SongRow row)
    {
        bool follow = _selected is [var one] && one.Path == _heard && FocusManager?.GetFocusedElement() is not TextBox;
        Listening = ListenAsync(row);
        if (!follow || _songs?.Contains(row) != true)
            return;
        SelectSongs(new HashSet<string>(StringComparer.Ordinal) { row.Path });
        SongGrid.ScrollIntoView(row, null);
    }

    /// <summary>The list the song is played in: the table's, in its order, while the song is in it.</summary>
    private void TakeOrder()
    {
        var paths = Songs.Select(r => r.Path).ToList();
        if (_heard is { } heard && paths.Contains(heard, StringComparer.Ordinal))
            _playOrder = paths;
    }

    /// <summary>The song so many places on in the list being played, past any that are gone; null at its end.</summary>
    private SongRow? Beside(int step, IReadOnlyCollection<string>? gone = null)
    {
        TakeOrder();
        int at = _heard is { } heard ? _playOrder.IndexOf(heard) : -1;
        for (int i = at + step; at >= 0 && i >= 0 && i < _playOrder.Count; i += step)
            if (gone?.Contains(_playOrder[i]) != true && RowAt(_playOrder[i]) is { } row)
                return row;
        return null;
    }

    /// <summary>A song's row, if GZCrate has listed the song and it's still there.</summary>
    private SongRow? RowAt(string path) => _rows.GetValueOrDefault(path)
        ?? (AlbumIn(Path.GetDirectoryName(path) ?? "")?.Songs.FirstOrDefault(s => s.Path == path) is { } song ? RowOf(song, inLibrary: true) : null);

    private void PlayThrough(bool phones)
    {
        bool playing = _player?.Playing == true;
        if (phones != _listen.Phones)
        {
            _player?.Release();
            Keep(_listen with { Phones = phones });
            if (playing)
                StartSound();
        }
        ShowListening();
    }

    /// <summary>Another window is about to play, or a recording to be made: the sound is theirs, and the song waits where it was.</summary>
    private void RestListening()
    {
        _playWanted = false;
        _player?.Release();
        ShowListening();
    }

    /// <summary>What the timer does ten times a second; tests call it, as timers don't run in them.</summary>
    internal void ListenTick()
    {
        if (_player is not { } player || _heard is null)
        {
            _listenTimer?.Stop();
            return;
        }
        if (WhyNotListen() is { } why)
        {
            _playWanted = false;
            player.Release();   // at once: it must never be heard at a dance
            _listenProblem = why;
        }
        else if (_playWanted && player.IsLoaded && !player.Playing)
        {
            if (!player.Ended)
            {
                _playWanted = false;
                player.Release();
                _listenProblem = "The sound stopped: is the output still plugged in?";
            }
            else if (_listen.PlayOn && Beside(1) is { } next)
                GoTo(next);
            else
            {
                _playWanted = false;
                player.Pause();
                player.Position = TimeSpan.Zero;
            }
        }
        ShowListening();
    }

    // ───────────── The song's file ─────────────

    /// <summary>The song in the player, marked wherever it's listed.</summary>
    private void SetHeard(SongRow? row)
    {
        if (_heard is { } was && _rows.TryGetValue(was, out var old))
            old.IsHeard = false;
        _heard = row?.Path;
        if (row is not null)
            row.IsHeard = true;
        ReadHeardIn();
        ReadCues();
    }

    /// <summary>Files were moved or renamed: the song plays on, and so does its list.</summary>
    private void ListeningFollows(IReadOnlyList<(string From, string To)> moved)
    {
        if (_heard is null || moved.Count == 0)
            return;
        var to = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (from, now) in moved)
            to[from] = now;
        _heard = to.GetValueOrDefault(_heard, _heard);
        for (int i = 0; i < _playOrder.Count; i++)
            _playOrder[i] = to.GetValueOrDefault(_playOrder[i], _playOrder[i]);
    }

    /// <summary>Songs were deleted: if one is the song heard, the next is played instead.</summary>
    private void ListeningLeaves(IReadOnlyCollection<string> deleted)
    {
        if (_heard is not { } heard || !deleted.Contains(heard))
            return;
        if (_playWanted && Beside(1, deleted) is { } next)
        {
            GoTo(next);
            return;
        }
        _listenAsked++;
        _playWanted = false;
        _player?.Unload();
        _player?.Release();
        SetHeard(null);
        ListenSeek.Waveform = null;
        ShowListening();
    }

    /// <summary>A song's sound is another now (cropped, or put back): it's read again when it's next played.</summary>
    private void ListenAfresh(string path)
    {
        if (_heard != path)
            return;
        _listenAsked++;
        _playWanted = false;
        _player?.Unload();
        ListenSeek.Waveform = null;
        ReadCues();   // they moved by what was cut
        ShowListening();
    }

    // ───────────── What's shown ─────────────

    /// <summary>A window lower than this has the player in one row, to leave the lists their room.</summary>
    private const double LowWindow = 640;

    private bool _listenLow;

    /// <summary>
    /// Two rows: the waveform, then the song and the keys. In a low window one: the keys go beside the
    /// waveform, and the song's name to its tip (it's green in the list too).
    /// </summary>
    private void LayOutListening(bool low)
    {
        _listenLow = low;
        Grid.SetRow(ListenKeys, low ? 0 : 1);
        Grid.SetColumn(ListenKeys, low ? 5 : 3);
        Grid.SetColumnSpan(ListenKeys, low ? 1 : 3);
        ListenKeys.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
        Grid.SetRow(ListenWords, low ? 0 : 1);
        Grid.SetColumn(ListenWords, low ? 3 : 0);
        Grid.SetColumnSpan(ListenWords, low ? 1 : 6);
        ListenKeys.Margin = new Avalonia.Thickness(0, low ? 0 : 8, 0, 0);
        ListenSeek.Height = low ? 30 : 42;
        ListenVolume.Width = low ? 72 : 110;
        VolumeLabel.IsVisible = !low;
        // The marks are a row of their own, or in a low window behind a key.
        PlayOnKey.IsVisible = CueKeys.IsVisible = !low;   // the cues are in the waveform's menu too
        MarksKey.IsVisible = low;
        var flyout = (Flyout)MarksKey.Flyout!;
        if (low != ReferenceEquals(flyout.Content, MarksRow))
        {
            flyout.Hide();
            if (low)
            {
                ListenGrid.Children.Remove(MarksRow);
                flyout.Content = MarksRow;
            }
            else
            {
                flyout.Content = null;
                ListenGrid.Children.Add(MarksRow);
            }
        }
        MarksRow.Margin = new Avalonia.Thickness(0, low ? 0 : 8, 0, 0);
        MarksRow.MaxWidth = low ? 740 : double.PositiveInfinity;   // in the flyout it goes on in a second row
        KeepWordsClear();
        ShowListening();
    }

    /// <summary>The song's name ends before the keys at the right of its row.</summary>
    private void KeepWordsClear() =>
        ListenWords.Margin = _listenLow ? new Avalonia.Thickness(8, 0) : new Avalonia.Thickness(0, 8, ListenKeys.Bounds.Width + 14, 0);

    private void ShowListening()
    {
        ListenPane.IsVisible = !_recordOpen;
        var row = _heard is { } heard ? _rows.GetValueOrDefault(heard) : null;
        if (row is { IsHeard: false })
            row.IsHeard = true;   // its row was made again
        string? why = WhyNotListen();
        if (why is null && _listenProblem is { } said && (said.StartsWith("GZJam is open", StringComparison.Ordinal) || said.StartsWith("GZCrate is recording", StringComparison.Ordinal)))
            _listenProblem = null;   // it isn't so any more
        bool playing = why is null && _playWanted, loaded = _player?.IsLoaded == true;
        PlayKey.IsChecked = playing;
        PlayKeyText.Text = playing ? "PAUSE" : "PLAY";
        PlayKey.IsEnabled = why is null && (_heard is not null || _songs is { Count: > 0 });
        PauseMenu.IsEnabled = PlayKey.IsEnabled;
        PlaySongMenu.IsEnabled = SongsPlayItem.IsEnabled = why is null && _selected.Count > 0;
        NextSongKey.IsEnabled = PreviousSongKey.IsEnabled = NextSongMenu.IsEnabled = PreviousSongMenu.IsEnabled = why is null && _heard is not null;
        ListenSeek.IsEnabled = why is null && loaded;

        string? problem = why ?? _listenProblem;
        ListenTitle.Text = problem is not null || _heard is null ? null : row?.Title ?? Path.GetFileNameWithoutExtension(_heard);
        ListenArtist.Text = problem ?? (_heard is null ? "Double-click a song to hear it." : row?.Artist);
        bool says = problem is not null || _heard is null;
        ListenWords.IsVisible = says || !_listenLow;
        ListenSeek.IsVisible = !says || !_listenLow;
        ToolTip.SetTip(ListenSeek, _listenLow ? $"{ListenTitle.Text} · {ListenArtist.Text}" : null);
        ListenArtist.Classes.Set("problem", why is null && _listenProblem is not null);
        ListenArtist.Margin = new Avalonia.Thickness(ListenTitle.Text is null ? 0 : 9, 0, 0, 0);
        var (at, length) = loaded ? (_player!.Position, _player.Length) : (TimeSpan.Zero, row?.Track.Duration ?? TimeSpan.Zero);
        ListenSeek.Progress = length > TimeSpan.Zero ? at / length : 0;
        ListenTime.Text = _heard is null ? "" : $"{Clock(at)} / {Clock(length)}";

        _showingListen = true;
        PlayOnKey.IsChecked = PlayOnMenu.IsChecked = _listen.PlayOn;
        SpeakersKey.IsChecked = !_listen.Phones;
        PhonesKey.IsChecked = _listen.Phones;
        ListenVolume.Value = _listen.Volume * 100;
        _showingListen = false;
        ShowMarks(row);
        ShowCues(why is null && loaded, row is { InLibrary: true }, length);
    }

    private static string Clock(TimeSpan at) => at.TotalHours >= 1 ? $"{(int)at.TotalHours}:{at.Minutes:00}:{at.Seconds:00}" : $"{at.Minutes}:{at.Seconds:00}";
}
