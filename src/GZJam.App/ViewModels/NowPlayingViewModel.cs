using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GZJam.Library;

namespace GZJam.App.ViewModels;

/// <summary>A song played earlier tonight, on the now-playing screen.</summary>
public sealed record NowPlayingEarlier(string Title, string Artist, string When);

/// <summary>
/// The now-playing screen (#464): what the room is hearing, large, for a second monitor facing
/// the dancers, with the last few songs and (if the DJ wants) what's next. Never the DJ's own
/// marks: no ratings, energy or labels.
/// <para>
/// Read about once a second, and only while the screen is open: it's for reading across a room,
/// and a second screen is more for the laptop to draw, so nothing on it moves faster (#464, no
/// stutters).
/// </para>
/// </summary>
public sealed partial class NowPlayingViewModel(MainWindowViewModel owner, AppSettings settings) : ObservableObject
{
    /// <summary>How long after the music stops the screen still says NOW PLAYING (a gap, a pause).</summary>
    internal static readonly TimeSpan StillPlaying = TimeSpan.FromSeconds(30);

    /// <summary>How many earlier songs it lists.</summary>
    internal const int EarlierCount = 3;

    /// <summary>The window is open: <see cref="Tick"/> reads what's playing.</summary>
    public bool IsShown { get; set; }

    /// <summary>The song shown large: the one the room hears, or last heard.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSong), nameof(Title), nameof(Artist), nameof(Details), nameof(ArtPath), nameof(IsIdle))]
    public partial Track? Song { get; private set; }

    public bool HasSong => Song is not null;
    public string Title => Song?.DisplayTitle ?? "";
    public string Artist => Song?.DisplayArtist ?? "";

    /// <summary>The album and year, as there are.</summary>
    public string Details => Song is { } song
        ? string.Join(" · ", new[] { song.Album, song.Year?.ToString(System.Globalization.CultureInfo.InvariantCulture) }.Where(s => !string.IsNullOrWhiteSpace(s)))
        : "";

    public string? ArtPath => Song?.Path;

    /// <summary>How far into the song the room is, 0 to 1.</summary>
    [ObservableProperty]
    public partial double Progress { get; private set; }

    /// <summary>NOW PLAYING, or LAST PLAYED once the music's been stopped a while.</summary>
    [ObservableProperty]
    public partial string Heading { get; private set; } = "NOW PLAYING";

    /// <summary>The music's playing: the progress bar shows.</summary>
    [ObservableProperty]
    public partial bool IsPlaying { get; private set; }

    /// <summary>Tonight's songs before this one, latest first.</summary>
    public ObservableCollection<NowPlayingEarlier> Earlier { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEarlier), nameof(IsIdle))]
    public partial int EarlierShown { get; private set; }

    public bool HasEarlier => EarlierShown > 0;

    /// <summary>"Title · Artist" of the song after this one, when the DJ shows it (Settings › Screen); else empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNext))]
    public partial string NextText { get; private set; } = "";

    public bool HasNext => NextText.Length > 0;

    /// <summary>Nothing played yet tonight: the screen shows only GZJam's name.</summary>
    public bool IsIdle => Song is null && EarlierShown == 0;

    private long _lastRead = long.MinValue;
    private long? _stoppedAt;
    private (int Count, string? LatestPath, string? SongPath) _earlierFor = (-1, null, null);

    /// <summary>Each UI tick: reads what's playing about once a second, while the screen is open.</summary>
    public void Tick()
    {
        if (!IsShown)
            return;
        long now = TimeProvider.System.GetTimestamp();
        if (_lastRead != long.MinValue && TimeProvider.System.GetElapsedTime(_lastRead, now) < TimeSpan.FromSeconds(1))
            return;
        _lastRead = now;
        Refresh(now);
    }

    /// <summary>Reads it all now (opening the screen, and tests).</summary>
    public void Refresh() => Refresh(TimeProvider.System.GetTimestamp());

    private void Refresh(long now)
    {
        DeckViewModel? onAir = owner.AirLine?.Now is { IsOnAir: true } heard ? heard : owner.Decks.FirstOrDefault(d => d.IsOnAir);
        if (onAir?.Track is { } track)
        {
            Song = track;
            Progress = onAir.AirProgress;
            IsPlaying = true;
            Heading = "NOW PLAYING";
            _stoppedAt = null;
        }
        else if (Song is not null)
        {
            // Through a gap or a pause it's still the song; stopped a while, it's the last one.
            _stoppedAt ??= now;
            IsPlaying = false;
            Heading = TimeProvider.System.GetElapsedTime(_stoppedAt.Value, now) < StillPlaying ? "NOW PLAYING" : "LAST PLAYED";
        }
        RefreshEarlier();
        NextText = settings.NowPlayingShowsNext ? owner.AirLine?.NextText ?? "" : "";
    }

    /// <summary>Tonight's songs before the one shown, latest first: made again only when they change.</summary>
    private void RefreshEarlier()
    {
        var tonight = owner.History.Tonight;
        var key = (tonight.Count, tonight.Count > 0 ? tonight[^1].Record.Path : null, Song?.Path);
        if (key == _earlierFor)
            return;
        _earlierFor = key;
        Earlier.Clear();
        // The song shown, once the room's heard 30 seconds of it, is tonight's latest: not "earlier".
        int last = tonight.Count - 1;
        if (last >= 0 && Song is { } song && tonight[last].Record.Path == song.Path)
            last--;
        for (int i = last; i >= 0 && Earlier.Count < EarlierCount; i--)
            Earlier.Add(new NowPlayingEarlier(tonight[i].Title, tonight[i].Artist, tonight[i].TimeText));
        EarlierShown = Earlier.Count;
    }
}
