using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GZJam.Audio;
using GZJam.Library;

namespace GZJam.App.ViewModels;

/// <summary>
/// Auto-play: when the song the room is hearing ends (or is faded out), wait the gap, start the
/// next deck and move the crossfader to it, then load the next queued track onto the deck after
/// that. Decks go in number order: 1, 2, 1, 2... or with four, 1, 2, 3, 4, 1... which switches
/// sides of the crossfader every time. Tracks leave the queue as they're loaded.
/// Turning auto-play off never touches the current song; it just won't start another.
/// </summary>
public sealed partial class AutoPlayViewModel : ObservableObject
{
    private readonly MainWindowViewModel _owner;
    private readonly MixEngine _mix;
    private readonly QueueViewModel _queue;
    private readonly AppSettings _settings;

    /// <summary>The deck waiting out the gap, and when it starts.</summary>
    private (DeckViewModel Deck, long Due)? _pending;

    /// <summary>The deck the room heard last, so the next is the one after it.</summary>
    private DeckViewModel? _current;

    /// <summary>With <see cref="WaitAfterEach"/>: the deck lined up and waiting for the DJ to press play.</summary>
    private DeckViewModel? _waiting;

    /// <summary>
    /// One deck's ⏭ (#462): the deck fading out, after which the next song starts after the gap,
    /// as auto-play goes on, whether auto-play is on or not.
    /// </summary>
    private DeckViewModel? _skipFrom;

    /// <summary>
    /// One deck's ⏭ while a song plays (#462): when it has faded out, the next starts after the
    /// gap, as auto-play does (with the countdown and the crossfader's glide), even with auto-play off.
    /// </summary>
    public void PlayNextAfter(DeckViewModel fading) => _skipFrom = fading;

    /// <summary>Loads the next song (the top of the queue) onto a deck that isn't playing. Returns whether it's ready.</summary>
    public bool LoadNext(DeckViewModel deck)
    {
        if (deck.IsPlaying)
            return false;
        LoadNextOnto(deck);
        return deck.IsReady;
    }

    public AutoPlayViewModel(MainWindowViewModel owner, MixEngine mix, QueueViewModel queue, AppSettings settings)
    {
        _owner = owner;
        _mix = mix;
        _queue = queue;
        _settings = settings;
        _queue.Items.CollectionChanged += OnQueueChanged;
        owner.Keys.Changed += (_, _) => OnPropertyChanged(nameof(SwitchTip));
    }

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    /// <summary>The switch works whenever there's something to play: queued tracks or a loaded deck.</summary>
    public bool CanToggle => IsOn || _queue.Items.Count > 0 || _owner.Decks.Any(d => d.HasTrack);

    public string SwitchTip => "Play through the queue automatically, alternating decks" + _owner.Keys.Tip(new(KeyCommand.AutoPlay));

    public double GapSeconds => _settings.GapSeconds;
    public string GapText => $"{_settings.GapSeconds:0.0} s";

    /// <summary>What auto-play is about to do, e.g. "Deck 2 in 0:03".</summary>
    public string Status
    {
        get
        {
            if (!IsOn)
                return "";
            // One deck names no decks (#473): there's only the one, and the next song atop the queue.
            bool single = _owner.SingleDeck;
            if (_waiting is { } waiting)
                return single ? "The next song is ready: press play" : $"Deck {waiting.Label} is ready: press play";
            if (_pending is { } pending)
            {
                double secondsLeft = (pending.Due - TimeProvider.System.GetTimestamp()) / (double)TimeProvider.System.TimestampFrequency;
                string left = Format.Duration(TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0, secondsLeft))));
                return single ? $"Next song in {left}" : $"Deck {pending.Deck.Label} in {left}";
            }
            if (NextDeck is { IsReady: true } next)
                return single ? "" : $"Next: Deck {next.Label}";
            return _queue.Items.Count == 0 ? "Queue is empty" : "";
        }
    }

    [RelayCommand]
    private void GapDown() => SetGap(_settings.GapSeconds - 0.5);

    [RelayCommand]
    private void GapUp() => SetGap(_settings.GapSeconds + 0.5);

    private void SetGap(double seconds)
    {
        _settings.GapSeconds = Math.Clamp(seconds, 0, 15);
        OnPropertyChanged(nameof(GapSeconds));
        OnPropertyChanged(nameof(GapText));
    }

    /// <summary>The shortest and longest limit on each song, and the step between (#98).</summary>
    internal const double FadeAfterMin = 60, FadeAfterMax = 300, FadeAfterStep = 15;

    /// <summary>"Off", or how long each song plays before auto-play fades it out, e.g. "1:30".</summary>
    public string FadeAfterText => _settings.AutoFadeAfterSeconds > 0
        ? Format.Duration(TimeSpan.FromSeconds(_settings.AutoFadeAfterSeconds)) : "Off";

    public bool IsFadeAfterOn => _settings.AutoFadeAfterSeconds > 0;

    [RelayCommand]
    private void FadeAfterDown() => SetFadeAfter(_settings.AutoFadeAfterSeconds <= FadeAfterMin ? 0 : _settings.AutoFadeAfterSeconds - FadeAfterStep);

    [RelayCommand]
    private void FadeAfterUp() => SetFadeAfter(_settings.AutoFadeAfterSeconds <= 0 ? FadeAfterMin : _settings.AutoFadeAfterSeconds + FadeAfterStep);

    private void SetFadeAfter(double seconds)
    {
        _settings.AutoFadeAfterSeconds = seconds <= 0 ? 0 : Math.Clamp(seconds, FadeAfterMin, FadeAfterMax);
        Log.Info(_settings.AutoFadeAfterSeconds > 0 ? $"Auto-play: fade each song out after {FadeAfterText}" : "Auto-play: songs play to their end");
        OnPropertyChanged(nameof(FadeAfterText));
        OnPropertyChanged(nameof(IsFadeAfterOn));
        SetAutoFades();
        Changed();
    }

    /// <summary>
    /// For classes, where the teacher talks between songs (#100): when a song ends, the next is
    /// lined up (the crossfader moves to it) but waits for the DJ or teacher to press play. Not
    /// remembered: auto-play that waits, at a dance next week, would be a silence nobody expected.
    /// </summary>
    [ObservableProperty]
    public partial bool WaitAfterEach { get; set; }

    /// <summary>
    /// The queue goes round (#255): each song taken from it for a deck goes back to its end, so a
    /// playlist plays over and over, for classes, practice nights and background music. Or the
    /// song the room hears plays again and again (#257). Not remembered: a queue that loops, at a
    /// dance next week, would be a surprise.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RepeatChoice))]
    public partial RepeatMode Repeat { get; set; }

    public IReadOnlyList<Choice<RepeatMode>> RepeatChoices { get; } =
        [new(RepeatMode.Off, "Off"), new(RepeatMode.Queue, "The queue"), new(RepeatMode.Song, "This song")];

    public Choice<RepeatMode> RepeatChoice
    {
        get => RepeatChoices.First(c => c.Value == Repeat);
        set
        {
            if (value is not null)
                Repeat = value.Value;
        }
    }

    /// <summary>
    /// Auto-play finishes the song playing at this time, then stops, so the night ends on time
    /// (#100). Null: it doesn't. Not remembered: it's for tonight.
    /// </summary>
    [ObservableProperty]
    public partial DateTime? StopAt { get; set; }

    /// <summary>
    /// Auto-play stops after the song the room hears now, just this once (#270): for an
    /// announcement, a birthday jam, the band setting up. As with <see cref="WaitAfterEach"/>, the
    /// next song is lined up on the other deck and waits for play, so the room goes quiet and
    /// pressing play carries on. Cleared as it happens, or with auto-play off. Not remembered.
    /// </summary>
    [ObservableProperty]
    public partial bool StopAfterThisSong { get; set; }

    /// <summary>The deck the room is hearing is the last before auto-play stops (<see cref="StopAfterThisSong"/>).</summary>
    internal bool StopsAfter(DeckViewModel deck) => IsOn && StopAfterThisSong && deck.IsOnAir;

    partial void OnStopAfterThisSongChanged(bool value)
    {
        Log.Info(value ? "Auto-play: stops after this song" : "Auto-play: goes on after this song");
        Changed();
    }

    /// <summary>The time of day, for <see cref="StopAt"/> (tests set it).</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    /// <summary>How far ahead <see cref="StopChoices"/> reaches, in quarter hours: 8 hours.</summary>
    private const int StopQuarters = 32;

    /// <summary>Off, then every quarter hour from the next one for 8 hours (and the time chosen, if earlier).</summary>
    public IReadOnlyList<Choice<DateTime?>> StopChoices { get; private set; } = [new(null, "Off")];

    public Choice<DateTime?> StopChoice
    {
        get => StopChoices.FirstOrDefault(c => c.Value == StopAt) ?? StopChoices[0];
        set
        {
            if (value is not null)   // null: the list was replaced, not a choice
                StopAt = value.Value;
        }
    }

    /// <summary>Brings the stop times up to date with the clock: called as the options open.</summary>
    public void RefreshStopChoices()
    {
        DateTime now = Now();
        DateTime first = now.Date.AddMinutes((Math.Floor(now.TimeOfDay.TotalMinutes / 15) + 1) * 15);
        var times = Enumerable.Range(0, StopQuarters).Select(i => first.AddMinutes(15 * i)).ToList();
        if (StopAt is { } chosen && !times.Contains(chosen))
            times.Insert(0, chosen);
        StopChoices = [new(null, "Off"), .. times.Select(t => new Choice<DateTime?>(t, ClockTime(t)))];
        OnPropertyChanged(nameof(StopChoices));
        OnPropertyChanged(nameof(StopChoice));
    }

    private static string ClockTime(DateTime time) => time.ToString("t", System.Globalization.CultureInfo.CurrentCulture);

    partial void OnWaitAfterEachChanged(bool value)
    {
        Log.Info(value ? "Auto-play: waits for you after each song" : "Auto-play: starts each song after the gap");
        if (!value && _waiting is { } waiting)
        {
            _waiting = null;
            if (IsOn && !waiting.IsPlaying)
                Start(waiting);   // no longer waiting: go on as if the gap were over
        }
        Changed();
    }

    partial void OnRepeatChanged(RepeatMode oldValue, RepeatMode newValue)
    {
        _queue.Repeat = newValue == RepeatMode.Queue;
        Log.Info(newValue switch
        {
            RepeatMode.Queue => "Auto-play: repeats the queue",
            RepeatMode.Song => "Auto-play: repeats the song playing",
            _ => "Auto-play: plays the queue once",
        });
        if (newValue == RepeatMode.Song)
            LineUpRepeat();
        else if (oldValue == RepeatMode.Song)
            EndRepeat();
        Changed();
    }

    /// <summary>The deck after the live one, if auto-play is free to change it: on, and that deck not playing, counting down or waiting for play.</summary>
    private DeckViewModel? FreeNextDeck =>
        IsOn && _pending is null && _waiting is null && NextDeck is { IsPlaying: false } next ? next : null;

    /// <summary>
    /// Repeat this song, chosen: the song the room hears goes on the next deck. The song that was
    /// waiting there goes back to the top of the queue (unless it's still in the queue: with
    /// Repeat the queue, it went back to its end), so nothing is lost.
    /// </summary>
    private void LineUpRepeat()
    {
        if (FreeNextDeck is not { } next || LiveDeck.Track is not { } song || next.Track?.Path == song.Path)
            return;
        Track? waiting = next.Track;
        if (TryLoad(next, song) && waiting is not null && !_queue.Items.Any(i => i.Track.Path == waiting.Path))
            _queue.PlayNext([waiting]);
    }

    /// <summary>
    /// Repeat this song, turned off: the copy waiting on the next deck gives way to the next song
    /// in the queue; with nothing queued, it's ejected, so auto-play stops after this song.
    /// </summary>
    private void EndRepeat()
    {
        if (FreeNextDeck is not { } next || next.Track is null || next.Track.Path != LiveDeck.Track?.Path)
            return;
        if (_queue.Items.Count > 0)
            LoadNextOnto(next);
        else
            next.EjectCommand.Execute(null);
    }

    partial void OnStopAtChanged(DateTime? value)
    {
        Log.Info(value is { } at ? $"Auto-play: stops after the song playing at {ClockTime(at)}" : "Auto-play: no stop time");
        OnPropertyChanged(nameof(StopChoice));
        Changed();
    }

    /// <summary>The options that are set, e.g. "Fade after 1:30 · Waits after each song · Repeats the queue · Stops at 11:00 PM".</summary>
    public string OptionsText => string.Join(" · ", new[]
    {
        IsFadeAfterOn ? $"Fade after {FadeAfterText}" : null,
        WaitAfterEach ? "Waits after each song" : null,
        Repeat switch
        {
            RepeatMode.Queue => "Repeats the queue",
            RepeatMode.Song => "Repeats the song",
            _ => null,
        },
        StopAt is { } at ? $"Stops at {ClockTime(at)}" : null,
        StopAfterThisSong ? "Stops after this song" : null,
    }.OfType<string>());

    /// <summary>
    /// The deck the room hears fades out by itself after the set time while auto-play is on.
    /// Off, or the limit off, and every song plays to its end again.
    /// </summary>
    private void SetAutoFades()
    {
        double limit = _settings.AutoFadeAfterSeconds;
        foreach (DeckViewModel deck in _owner.Decks)
        {
            deck.Deck.AutoFade = IsOn && limit > 0 && deck.IsInRoom && deck.HasTrack
                ? (deck.Deck.Start + TimeSpan.FromSeconds(limit), TimeSpan.FromSeconds(_settings.FadeOutSeconds))
                : null;
        }
    }

    /// <summary>The decks on the side of the crossfader the room hears.</summary>
    private List<DeckViewModel> LiveSide =>
        _owner.ActiveDecks.Where(d => Crossfade.Side(d.Deck.Index) == _mix.LiveSide).ToList();

    /// <summary>
    /// The deck the room hears (or last heard): on the crossfader's side, the one playing, else
    /// the one heard last, else one with a song ready. With two decks, simply the crossfader's.
    /// </summary>
    private DeckViewModel LiveDeck
    {
        get
        {
            var side = LiveSide;
            return side.FirstOrDefault(d => d.IsPlaying) ?? side.FirstOrDefault(d => d == _current)
                ?? side.FirstOrDefault(d => d.IsReady) ?? side[0];
        }
    }

    /// <summary>The deck that plays after the live one, in number order.</summary>
    private DeckViewModel? NextDeck
    {
        get
        {
            var decks = _owner.ActiveDecks;
            return decks.Count < 2 ? null : decks[(LiveDeck.Deck.Index + 1) % decks.Count];
        }
    }

    /// <summary>The deck auto-play starts next: counting down the gap, waiting for play, or the one after the live deck.</summary>
    private DeckViewModel? WaitingDeck => _pending?.Deck ?? _waiting ?? NextDeck;

    /// <summary>
    /// With auto-play on, a song replaced on a deck that isn't playing goes back to the top of the
    /// queue (#261), wherever the crossfader is (#337). With one deck, always (#468): its NEXT row
    /// is the top of the queue, so a song dropped there goes in ahead, not over. Not with Repeat
    /// this song, where the deck holds a copy of the song playing, and not a song that played to its end.
    /// </summary>
    internal bool ReplacedSongGoesBack(DeckViewModel deck) =>
        (IsOn || _owner.SingleDeck) && Repeat != RepeatMode.Song && deck.IsReady;

    /// <summary>
    /// The deck a song double-clicked in the library loads onto (#260): with a song playing to the
    /// room, the deck after it; with none, the one the crossfader has in the room, so pressing play
    /// on it is heard.
    /// </summary>
    internal DeckViewModel? DeckForNextSong() => _owner.Decks.Any(d => d.IsOnAir) ? NextDeck : LiveDeck;

    /// <summary>
    /// With auto-play on, the deck it starts next, if a song can go onto it now: not playing (in
    /// the headphones, say). A song double-clicked goes there, so it really is next (#260).
    /// </summary>
    internal DeckViewModel? FreeWaitingDeck() => IsOn && WaitingDeck is { IsPlaying: false } deck ? deck : null;

    /// <summary>
    /// Play a playlist (#259): the queue has just been replaced. The decks auto-play would start next
    /// take its first songs: the waiting deck, and with nothing playing to the room, the live deck
    /// first. A deck that's playing (in the headphones, say) is left alone. Returns the songs that
    /// were ready on them, for Undo.
    /// </summary>
    internal List<(DeckViewModel Deck, Track Track)> LineUpQueue()
    {
        var decks = new List<DeckViewModel>();
        if (_pending is null && _waiting is null && !_owner.Decks.Any(d => d.IsOnAir))
            decks.Add(LiveDeck);
        if (WaitingDeck is { } waiting && !decks.Contains(waiting))
            decks.Add(waiting);
        var held = new List<(DeckViewModel, Track)>();
        foreach (DeckViewModel deck in decks)
        {
            if (deck.IsPlaying || _queue.Items.Count == 0)
                continue;
            Track? ready = deck.IsReady ? deck.Track : null;
            LoadNextOnto(deck);
            if (ready is not null && deck.Track != ready)
                held.Add((deck, ready));
        }
        return held;
    }

    partial void OnIsOnChanged(bool value)
    {
        Log.Info($"Auto-play {(value ? "on" : "off")}");
        if (value)
            Begin();
        else
        {
            if (_pending is { } pending)
            {
                pending.Deck.StartsIn = null;
                _pending = null;   // a song waiting out the gap doesn't start
            }
            _waiting = null;
            StopAfterThisSong = false;
        }
        SetAutoFades();
        Changed();
    }

    /// <summary>
    /// Turned on: if nothing is playing to the room, start the live deck (loading the top of the
    /// queue onto it if it's empty). Then make sure the other deck is loaded and ready.
    /// </summary>
    private void Begin()
    {
        if (!_owner.Decks.Any(d => d.IsOnAir))
        {
            DeckViewModel live = LiveDeck;
            if (!live.IsReady && !live.IsPlaying)
                live = LiveSide.FirstOrDefault(d => d.IsReady) ?? live;   // four decks: the side's other one may be ready
            if (!live.IsReady && !live.IsPlaying)
                LoadNextOnto(live);
            if (live.IsReady)
            {
                _current = live;
                live.Start();
            }
        }
        if (Repeat == RepeatMode.Song)
            LineUpRepeat();
        Refill();
    }

    /// <summary>A deck's music stopped: its song ended or was faded out.</summary>
    public void OnDeckFinished(DeckViewModel deck)
    {
        bool skip = _skipFrom == deck;   // ⏭: the next song, asked for
        _skipFrom = null;
        if (!IsOn && !skip && _owner.SingleDeck && Crossfade.Side(deck.Deck.Index) == _mix.LiveSide && _pending is null && _waiting is null)
        {
            // One deck, auto-play off (#472): the next song takes the deck, ready for play.
            _owner.LineUpNext(deck);
            return;
        }
        if (!(IsOn || skip) || Crossfade.Side(deck.Deck.Index) != _mix.LiveSide || _pending is not null || _waiting is not null)
            return;   // only the song the room was hearing advances the set
        _current = deck;

        // The night's end, as set: the song playing then was the last.
        if (IsOn && !skip && StopAt is { } stopAt && Now() >= stopAt)
        {
            IsOn = false;
            StopAt = null;
            _owner.ShowNotice($"Auto-play stopped: it's past {ClockTime(stopAt)}, as set.", 8);
            return;
        }

        DeckViewModel? next = NextDeck;
        if (next is null || next.IsPlaying)
            return;
        if (!next.IsReady)
            LoadNextOnto(next);
        if (!next.IsReady)
        {
            if (IsOn)
            {
                IsOn = false;
                _owner.ShowNotice("Auto-play stopped: the queue is empty.");
            }
            return;
        }
        if (!skip && (WaitAfterEach || StopAfterThisSong))
        {
            // Lined up for the teacher, or for the DJ after an announcement: the crossfader goes
            // over (the room is silent), and the song waits for play. Pressing play on it carries
            // on from there.
            if (StopAfterThisSong)
            {
                StopAfterThisSong = false;
                _owner.ShowNotice(_owner.SingleDeck ? "Stopped after the song, as asked. The next song is ready: press play to go on."
                    : $"Stopped after the song, as asked. Deck {next.Label} is ready: press play to go on.", 8);
            }
            _waiting = next;
            Log.Info($"Auto-play: Deck {next.Label} is ready, waiting for play");
            if (_owner.SingleDeck)
                _owner.LineUpNext(deck);   // on screen in the ended song's place, so play starts it (#472)
            else
                _owner.Mixer!.GlideTo(Crossfade.Side(next.Deck.Index), TimeSpan.FromSeconds(1));
            Changed();
            return;
        }
        _pending = (next, TimeProvider.System.GetTimestamp() + (long)(_settings.GapSeconds * TimeProvider.System.TimestampFrequency));
        Log.Info($"Auto-play: Deck {next.Label} starts in {_settings.GapSeconds:0.0} s");
        // The gap shouldn't look like nothing is happening: the crossfader slides over to the next
        // deck through it (the room is silent, so nobody hears it move), and that deck counts down.
        _owner.Mixer!.GlideTo(Crossfade.Side(next.Deck.Index), TimeSpan.FromSeconds(_settings.GapSeconds));
        next.StartsIn = _settings.GapSeconds;
        Changed();
    }

    /// <summary>Runs on every UI tick: starts a deck when its gap is up, keeps the next deck loaded.</summary>
    public void Tick()
    {
        if (!IsOn && _pending is null)
            return;   // off, unless ⏭ has a song waiting out the gap
        if (IsOn)
            SetAutoFades();   // follows the crossfader and each new song

        if (_waiting is { IsPlaying: true } started)
        {
            _waiting = null;   // the DJ pressed play: the set carries on from it
            _current = started;
        }
        if (_pending is { } pending)
        {
            double left = (pending.Due - TimeProvider.System.GetTimestamp()) / (double)TimeProvider.System.TimestampFrequency;
            pending.Deck.StartsIn = Math.Max(0, left);
            if (left <= 0)
            {
                _pending = null;
                pending.Deck.StartsIn = null;
                Start(pending.Deck);
            }
        }
        if (IsOn)
            Refill();
        OnPropertyChanged(nameof(Status));
    }

    /// <summary>Starts the next song: the gap is over, or auto-play stopped waiting for the DJ.</summary>
    private void Start(DeckViewModel deck)
    {
        // Over at the end of the gap, unless the DJ took the crossfader meanwhile.
        double side = Crossfade.Side(deck.Deck.Index);
        if (_owner.Mixer!.IsGliding || Math.Abs(_owner.Mixer.Crossfader - side) < 0.05)
            _owner.Mixer.SetNow(side);
        _current = deck;
        deck.Start();
    }

    /// <summary>Keeps the deck after the live one loaded with the next queued track.</summary>
    private void Refill()
    {
        if (_pending is not null || NextDeck is not { } next || next.IsPlaying || next.IsReady)
            return;
        LoadNextOnto(next);
    }

    /// <summary>
    /// Loads the next song onto a deck: with Repeat this song, the song the room hears again;
    /// otherwise the top of the queue, skipping tracks that won't open (which leave the queue even
    /// with Repeat, so a queue of songs that won't open can't go round for ever).
    /// </summary>
    private void LoadNextOnto(DeckViewModel deck)
    {
        if (Repeat == RepeatMode.Song && deck != LiveDeck && LiveDeck.Track is { } song)
        {
            if (TryLoad(deck, song))
                return;
            Repeat = RepeatMode.Off;   // it won't open next time either: on with the queue
            if (deck.IsReady)
                return;   // turning it off loaded the next song in the queue
        }
        while (_queue.TakeNext() is Track track)
        {
            if (TryLoad(deck, track))
            {
                _queue.Took(track);   // with Repeat the queue, back to its end
                return;
            }
        }
    }

    private bool TryLoad(DeckViewModel deck, Track track)
    {
        try
        {
            deck.Load(track);
            return true;
        }
        catch (AudioException ex)
        {
            Log.Error($"Auto-play couldn't load {track.Path}", ex);
            _owner.ShowNotice($"Skipped {track.DisplayTitle}: {ex.Message}");
            return false;
        }
    }

    private void OnQueueChanged(object? sender, NotifyCollectionChangedEventArgs e) => Changed();

    private void Changed()
    {
        OnPropertyChanged(nameof(CanToggle));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(OptionsText));
    }

    /// <summary>Called when decks load or eject, which can make the switch usable.</summary>
    public void Refresh() => Changed();
}

/// <summary>Auto-play's Repeat (#255, #257): off, the queue goes round, or the song the room hears plays again.</summary>
public enum RepeatMode
{
    Off,
    Queue,
    Song,
}
