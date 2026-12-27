using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using GZJam.Library;

namespace GZJam.App.ViewModels;

/// <summary>A song in the history list.</summary>
public sealed partial class PlayItem(PlayRecord record, Track track, int number) : ObservableObject
{
    public PlayRecord Record { get; internal set; } = record;

    /// <summary>Whose songs start here (#458): their name, above the row; null within a DJ's set.</summary>
    [ObservableProperty]
    public partial string? DjHeading { get; set; }

    /// <summary>The library's track if it's still there (so it can be shown in the folder tree), else one rebuilt from the record.</summary>
    public Track Track { get; } = track;

    public int Number { get; } = number;
    public string TimeText => Record.PlayedUtc.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
    public string Title => Record.DisplayTitle;
    public string Artist => Record.DisplayArtist;
    public string BpmText => Format.Bpm(Record.Bpm is { } bpm ? bpm * (1 + Record.TempoPercent / 100) : null);
    public string DurationText => Format.Duration(Record.Duration);
}

/// <summary>An entry in the session drop-down.</summary>
public sealed record SessionChoice(PlaySession? Session, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// The History tab: every song the room heard, grouped into sessions (gigs) and saved, so any
/// past night can be looked up by date.
/// </summary>
public sealed partial class HistoryViewModel : ObservableObject
{
    /// <summary>Restarting GZJam within this long of the last song continues the same session.</summary>
    public static readonly TimeSpan ContinueWithin = TimeSpan.FromHours(3);

    private readonly LibraryDatabase _database;
    private PlaySession? _current;

    private readonly AppSettings _settings;

    public HistoryViewModel(LibraryDatabase database, AppSettings? settings = null)
    {
        _database = database;
        _settings = settings ?? new AppSettings();
        Reload();
        LoadTonight();
    }

    public ObservableCollection<SessionChoice> Sessions { get; } = [];
    public ObservableCollection<PlayItem> Plays { get; } = [];

    /// <summary>
    /// Tonight's session's songs, in the order played, whichever session the History tab shows:
    /// one deck's played songs above the queue (#462).
    /// </summary>
    public ObservableCollection<PlayItem> Tonight { get; } = [];

    private long? _tonightSession;

    private void LoadTonight()
    {
        Tonight.Clear();
        _tonightSession = _current?.Id;
        if (_current is null)
            return;
        var records = _database.GetPlays(_current.Id);
        var tracks = _database.FindTracks(records.Select(r => r.Path));
        foreach (PlayRecord record in records)
            Tonight.Add(new PlayItem(record, tracks.GetValueOrDefault(record.Path) ?? record.ToTrack(), Tonight.Count + 1));
    }

    [ObservableProperty]
    public partial SessionChoice? SelectedSession { get; set; }

    public bool IsEmpty => Plays.Count == 0;

    public string Summary
    {
        get
        {
            if (Plays.Count == 0)
                return "";
            var total = TimeSpan.FromTicks(Plays.Sum(p => p.Record.Duration.Ticks));
            return $"{Plays.Count} {(Plays.Count == 1 ? "song" : "songs")} · {Format.Duration(total)}";
        }
    }

    /// <summary>When tonight's session began (null before its first song): songs played since are "played tonight".</summary>
    public DateTime? CurrentSessionStartUtc => _current?.StartedUtc;

    /// <summary>The selected session's name, for renaming.</summary>
    public string? SelectedName => SelectedSession?.Session?.Name;

    public bool CanRename => SelectedSession?.Session is not null;

    /// <summary>Names the selected session ("Friday Night, Oct 14"); empty goes back to its date.</summary>
    public void RenameSelected(string? name)
    {
        if (SelectedSession?.Session is not { } session)
            return;
        _database.RenameSession(session.Id, name);
        Log.Info($"History: session {session.Id} named \"{name}\"");
        Reload(keepCurrentSelected: false);
    }

    /// <summary>The selected session's set list: a file name (without extension), the readable list, and CSV.</summary>
    public (string FileName, string Text, string Csv)? SetListForSelected()
    {
        if (SelectedSession?.Session is not { } session)
            return null;
        var plays = _database.GetPlays(session.Id);
        return (SetList.FileName(session, plays), SetList.Text(session, plays, CultureInfo.CurrentCulture), SetList.Csv(session, plays));
    }

    // ───────────── Where: the session's venue (#457) ─────────────

    /// <summary>The DJ chose a venue since the last song was recorded: the night is there, whatever it said before.</summary>
    private bool _venueChosen;

    /// <summary>The DJ said in History where tonight is: it stays, until they choose another venue.</summary>
    private bool _venueSetHere;

    /// <summary>The DJ chose a venue (or none) in the room EQ: tonight's is that one, from the next song the room hears.</summary>
    internal void VenueChosen() => (_venueChosen, _venueSetHere) = (true, false);

    /// <summary>
    /// Tonight's venue is the one loaded as its latest song was played, for the whole night: a DJ
    /// who finds last week's venue still loaded, three songs in, puts them all right by choosing.
    /// </summary>
    private void KeepVenue()
    {
        string? venue = _settings.LoadedVenue?.Name;
        bool follow = _venueChosen || (_current!.Venue is null && !_venueSetHere);
        _venueChosen = false;
        if (!follow || _current!.Venue == venue)
            return;
        _database.SetSessionVenue(_current.Id, venue);
        _current = _current with { Venue = venue };
        Log.Info($"History: session {_current.Id} is at {(venue is null ? "no venue" : $"\"{venue}\"")}");
        VenueNightsChanged?.Invoke();
    }

    /// <summary>Which nights were at which venue changed: a search for songs played here may find others.</summary>
    public event Action? VenueNightsChanged;

    /// <summary>The selected session's venue, or null.</summary>
    public string? SelectedVenue => SelectedSession?.Session?.Venue;

    /// <summary>Whether the venue has a line of its own: a past night with no name has it in the drop-down already.</summary>
    public bool ShowsVenue => SelectedVenue is not null && (SelectedName is not null || ShowingCurrent);

    /// <summary>The venues a night can be put at: the DJ's own, and any History has.</summary>
    public IReadOnlyList<string> Venues => _settings.Venues.Select(v => v.Name).Concat(_database.GetSessionVenues())
        .Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>The venues with nights in History, to show one's alone.</summary>
    public IReadOnlyList<string> VenuesWithNights => _database.GetSessionVenues();

    /// <summary>Says where the selected session was (null: no venue).</summary>
    public void SetSelectedVenue(string? venue)
    {
        if (SelectedSession?.Session is not { } session)
            return;
        _database.SetSessionVenue(session.Id, venue);
        if (session.Id == _current?.Id)
        {
            _current = _current with { Venue = venue };
            (_venueChosen, _venueSetHere) = (false, true);
        }
        Log.Info($"History: session {session.Id} set to {(venue is null ? "no venue" : $"\"{venue}\"")}");
        Reload(keepCurrentSelected: false);
        VenueNightsChanged?.Invoke();
    }

    /// <summary>A venue has a new name: its nights go by it too.</summary>
    internal void VenueRenamed(string from, string to)
    {
        _database.RenameSessionVenue(from, to);
        if (string.Equals(_current?.Venue, from, StringComparison.OrdinalIgnoreCase))
            _current = _current! with { Venue = to };
        if (string.Equals(OnlyVenue, from, StringComparison.OrdinalIgnoreCase))
            OnlyVenue = to;   // reads the sessions again
        else
            Reload();
    }

    /// <summary>Only this venue's nights are listed (tonight's session always is); null for all of them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOneVenue))]
    [NotifyPropertyChangedFor(nameof(OnlyVenueText))]
    public partial string? OnlyVenue { get; set; }

    public bool IsOneVenue => OnlyVenue is not null;

    public string OnlyVenueText => $"Only nights at {OnlyVenue}";

    partial void OnOnlyVenueChanged(string? value)
    {
        Reload();
        // The night on screen isn't one of the venue's: its latest one instead.
        if (value is not null && !IsAt(SelectedSession?.Session, value)
            && Sessions.FirstOrDefault(s => IsAt(s.Session, value)) is { } latest)
            SelectedSession = latest;
    }

    private static bool IsAt(PlaySession? session, string venue) => string.Equals(session?.Venue, venue, StringComparison.OrdinalIgnoreCase);

    // ───────────── Who: a DJ's name on each song (#458) ─────────────

    /// <summary>Who's playing now, or null: the songs the room hears from here on have this name.</summary>
    public string? Dj => _settings.Dj;

    public string DjText => $"DJ: {Dj}";

    /// <summary>Whether to show who's playing: once a name is used, beside tonight's session.</summary>
    public bool ShowsDj => Dj is not null && ShowingCurrent;

    /// <summary>The names used before, to choose from.</summary>
    public IReadOnlyList<string> Djs => _database.GetDjs().Concat(Dj is { } now ? [now] : [])
        .Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>A name typed again in other capitals is the same DJ: the name as used before.</summary>
    private string? AsUsedBefore(string? name) => string.IsNullOrWhiteSpace(name) ? null
        : Djs.FirstOrDefault(d => d.Equals(name.Trim(), StringComparison.CurrentCultureIgnoreCase)) ?? name.Trim();

    /// <summary>Another DJ takes over (null: no name). The songs already in History keep the name they have.</summary>
    public void SetDj(string? name)
    {
        _settings.Dj = AsUsedBefore(name);
        Log.Info($"History: DJ {(Dj is null ? "not named" : $"\"{Dj}\"")}");
        DjChanged();
    }

    private void DjChanged()
    {
        OnPropertyChanged(nameof(Dj));
        OnPropertyChanged(nameof(DjText));
        OnPropertyChanged(nameof(ShowsDj));
    }

    /// <summary>Who played these songs of the session on screen (null: no name).</summary>
    public void SetPlayedBy(IReadOnlyList<PlayItem> plays, string? name)
    {
        name = AsUsedBefore(name);
        _database.SetPlaysDj(plays.Select(p => p.Record.Id), name);
        foreach (PlayItem play in plays)
            play.Record = play.Record with { Dj = name };
        Log.Info($"History: {plays.Count} songs played by {name ?? "no name"}");
        ShowDjs();
    }

    /// <summary>Each DJ's name above their first song. A night with no names has none.</summary>
    private void ShowDjs()
    {
        bool named = Plays.Any(p => p.Record.Dj is not null);
        for (int i = 0; i < Plays.Count; i++)
        {
            string? dj = Plays[i].Record.Dj;
            Plays[i].DjHeading = named && (i == 0 || dj != Plays[i - 1].Record.Dj) ? dj ?? SetList.NoDj : null;
        }
    }

    /// <summary>A session was deleted; true if it was tonight's.</summary>
    public event Action<bool>? SessionDeleted;

    /// <summary>
    /// Deletes the selected session and its songs from History (the music files are untouched).
    /// Deleting tonight's session starts a fresh one with the next song.
    /// </summary>
    public void DeleteSelected()
    {
        if (SelectedSession?.Session is not { } session)
            return;
        bool wasCurrent = session.Id == _current?.Id;
        _database.DeleteSession(session.Id);
        Log.Info($"History: deleted session {session.Id} \"{SelectedSession.Label}\"");
        if (wasCurrent)
            _current = null;
        SelectedSession = null;
        Reload();
        if (wasCurrent)
            LoadTonight();
        SessionDeleted?.Invoke(wasCurrent);
    }

    /// <summary>Whether the selected session is the one being recorded into now.</summary>
    public bool IsShowingTonight => ShowingCurrent;

    private bool ShowingCurrent => SelectedSession is { } s && (s.Session is null || s.Session.Id == _current?.Id);

    /// <summary>Records a song the room heard. Starts (or continues) the session on the first one.</summary>
    public void Record(Track track, DateTime playedUtc, string deck, double tempoPercent, TimeSpan duration)
    {
        bool wasShowingCurrent = ShowingCurrent;
        long? showing = wasShowingCurrent ? _current?.Id : null;
        _current ??= _database.StartOrContinueSession(playedUtc, ContinueWithin);
        KeepVenue();
        PlayRecord record = _database.AddPlay(_current.Id, track, playedUtc, deck, tempoPercent, duration, Dj);
        Log.Info($"History: \"{record.DisplayTitle}\" ({track.Path})");
        if (_tonightSession == _current.Id && (Tonight.Count == 0 || Tonight[^1].Record.PlayedUtc <= record.PlayedUtc))
            Tonight.Add(new PlayItem(record, _database.FindTrack(record.Path) ?? record.ToTrack(), Tonight.Count + 1));
        else
            LoadTonight();   // tonight's first, or one that went on air before the last recorded

        // Tonight's list on screen, and the song is its latest: it's added as a row, rather than the
        // night read again (#360). Otherwise (the first song, or one that went on air before the last
        // one recorded), the list is read again.
        if (showing == _current.Id && (Plays.Count == 0 || Plays[^1].Record.PlayedUtc <= record.PlayedUtc))
        {
            _keepPlays = true;
            try
            {
                Reload(keepCurrentSelected: true);
            }
            finally
            {
                _keepPlays = false;
            }
            Plays.Add(new PlayItem(record, _database.FindTrack(record.Path) ?? record.ToTrack(), Plays.Count + 1));
            ShowDjs();
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(Summary));
            return;
        }
        Reload(keepCurrentSelected: wasShowingCurrent);
    }

    /// <summary>The list on screen stays as it is while the sessions are read again (a song is being added to it).</summary>
    private bool _keepPlays;

    /// <summary>How many times the plays have been read, so a reload doesn't read them twice.</summary>
    private int _playsLoaded;

    /// <summary>Re-reads the session list; keeps the selection, or picks "This session".</summary>
    public void Reload(bool keepCurrentSelected = true)
    {
        long? selectedId = SelectedSession?.Session?.Id ?? (keepCurrentSelected ? null : _current?.Id);
        bool selectCurrent = SelectedSession is null || (keepCurrentSelected && ShowingCurrent);

        var sessions = _database.GetSessions();
        // On startup, the latest session counts as "this session" if it's recent enough to continue.
        if (_current is null && sessions.FirstOrDefault() is { } latest &&
            DateTime.UtcNow - (latest.LastPlayUtc ?? latest.StartedUtc) <= ContinueWithin && latest.PlayCount > 0)
            _current = latest;

        Sessions.Clear();
        if (_current is null)
            Sessions.Add(new SessionChoice(null, "This session"));
        foreach (PlaySession session in sessions.Where(s => s.PlayCount > 0
                     && (OnlyVenue is not { } only || s.Id == _current?.Id || IsAt(s, only))))
            Sessions.Add(new SessionChoice(session, Label(session)));

        int loaded = _playsLoaded;
        SelectedSession = selectCurrent
            ? Sessions.FirstOrDefault(s => s.Session is null || s.Session.Id == _current?.Id) ?? Sessions.FirstOrDefault()
            : Sessions.FirstOrDefault(s => s.Session?.Id == selectedId) ?? Sessions.FirstOrDefault();
        if (_playsLoaded == loaded)
            LoadPlays();   // not read already, by the selection changing
    }

    private string Label(PlaySession session)
    {
        DateTime local = session.StartedUtc.ToLocalTime();
        string songs = $"{session.PlayCount} {(session.PlayCount == 1 ? "song" : "songs")}";
        if (session.Name is { } name)
            return $"{name} · {local.ToString("MMM d", CultureInfo.CurrentCulture)} · {songs}";
        string when = session.Id == _current?.Id ? "This session" : $"{local.ToString("ddd MMM d, yyyy", CultureInfo.CurrentCulture)} · {session.Venue ?? local.ToString("t", CultureInfo.CurrentCulture)}";
        return $"{when} · {songs}";
    }

    partial void OnSelectedSessionChanged(SessionChoice? value)
    {
        LoadPlays();
        OnPropertyChanged(nameof(SelectedName));
        OnPropertyChanged(nameof(CanRename));
        OnPropertyChanged(nameof(SelectedVenue));
        OnPropertyChanged(nameof(ShowsVenue));
        OnPropertyChanged(nameof(ShowsDj));
        OnPropertyChanged(nameof(IsShowingTonight));
    }

    private void LoadPlays()
    {
        if (_keepPlays)
            return;
        _playsLoaded++;
        Plays.Clear();
        if (SelectedSession?.Session is { } session)
        {
            var records = _database.GetPlays(session.Id);
            var tracks = _database.FindTracks(records.Select(r => r.Path));   // one query for the night's songs
            int n = 0;
            foreach (PlayRecord record in records)
                Plays.Add(new PlayItem(record, tracks.GetValueOrDefault(record.Path) ?? record.ToTrack(), ++n));
            ShowDjs();
        }
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(Summary));
    }
}
