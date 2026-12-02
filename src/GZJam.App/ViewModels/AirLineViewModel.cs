using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GZJam.Audio;
using GZJam.Library;

namespace GZJam.App.ViewModels;

/// <summary>
/// The line that stands in for hidden decks (#164): the deck the room hears, with its play key,
/// time left and on-air bar, then what's next: the other deck's song if one is loaded, otherwise
/// the first song in the queue. With the queue in view, the decks sit atop it instead, in
/// <see cref="Order"/> (#177).
/// </summary>
public sealed partial class AirLineViewModel(MainWindowViewModel owner, MixEngine mix, QueueViewModel queue) : ObservableObject
{
    /// <summary>
    /// The deck the room hears: the one on air (the crossfader's side first, in a blend), else the
    /// loaded deck on the crossfader's side, ready to start. Null when there's neither.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNow))]
    public partial DeckViewModel? Now { get; private set; }

    public bool HasNow => Now is not null;

    /// <summary>
    /// With one deck (#462): the other player, whose song plays next. Null with two or four decks.
    /// </summary>
    [ObservableProperty]
    public partial DeckViewModel? Waiting { get; private set; }

    partial void OnNowChanged(DeckViewModel? oldValue, DeckViewModel? newValue)
    {
        oldValue?.RowNameChanged();
        newValue?.RowNameChanged();
    }

    /// <summary>
    /// With one deck on screen (#462): the waiting player once a song's on it, shown atop the queue
    /// as the song that plays next. Null otherwise (hidden decks have their own rows there).
    /// </summary>
    [ObservableProperty]
    public partial DeckViewModel? NextInQueue { get; private set; }

    /// <summary>
    /// With one deck on screen (#470): the song on the deck, also in the list as NOW PLAYING,
    /// between tonight's played songs and NEXT, so the night reads top to bottom as one list.
    /// </summary>
    [ObservableProperty]
    public partial DeckViewModel? NowInQueue { get; private set; }

    /// <summary>
    /// One deck (#472): puts this player on screen, ready, in place of a song that ended. It
    /// stays there (as an ended song would) till another starts.
    /// </summary>
    public void Show(DeckViewModel deck)
    {
        Now = deck;
        Refresh();
    }

    /// <summary>
    /// With one deck (#462): tonight's played songs above the queue, so the night reads as one
    /// list. The song on the deck isn't among them till another takes its place (it's played
    /// once the room has heard 30 seconds, as History counts it). The last few, unless opened.
    /// </summary>
    public ObservableCollection<PlayItem> Played { get; } = [];

    /// <summary>How many played songs show folded.</summary>
    public const int PlayedFolded = 3;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayedToggleText))]
    public partial bool IsPlayedOpen { get; set; }

    /// <summary>Tonight's played songs, the one on the deck aside: for the header and the toggle.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPlayed), nameof(PlayedHeader), nameof(CanFoldPlayed), nameof(PlayedToggleText))]
    public partial int PlayedCount { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPlayed))]
    public partial bool PlayedOn { get; private set; }

    public bool ShowsPlayed => PlayedOn && PlayedCount > 0;
    public string PlayedHeader => $"PLAYED TONIGHT · {PlayedCount}";
    public bool CanFoldPlayed => PlayedCount > PlayedFolded;
    public string PlayedToggleText => IsPlayedOpen ? "Show fewer" : $"Show all {PlayedCount}";

    [RelayCommand]
    private void TogglePlayed() => IsPlayedOpen = !IsPlayedOpen;

    partial void OnIsPlayedOpenChanged(bool value) => UpdatePlayed(owner.SingleDeck);

    private (bool, int, PlayItem?, bool, bool) _played;

    private void UpdatePlayed(bool single)
    {
        var tonight = owner.History.Tonight;
        // The song on the deck, already recorded: not played yet, as far as the list goes.
        bool onDeck = tonight.Count > 0 && Now?.Track is { } track && tonight[^1].Record.Path == track.Path;
        var key = (single, tonight.Count, tonight.Count > 0 ? tonight[0] : null, onDeck, IsPlayedOpen);
        if (key == _played)
            return;   // most ticks
        _played = key;
        int count = single ? tonight.Count - (onDeck ? 1 : 0) : 0;
        int from = IsPlayedOpen ? 0 : Math.Max(0, count - PlayedFolded);
        Played.Clear();
        for (int i = from; i < count; i++)
            Played.Add(tonight[i]);
        PlayedCount = count;
        PlayedOn = single;
    }

    /// <summary>What's next, "Title · Artist"; empty when nothing is loaded or queued.</summary>
    [ObservableProperty]
    public partial string NextText { get; private set; } = "";

    /// <summary>Where it's waiting: "NEXT · DECK 2", "NEXT · QUEUE", or "NEXT" with nothing.</summary>
    [ObservableProperty]
    public partial string NextFrom { get; private set; } = "NEXT";

    /// <summary>
    /// The decks in the order the room will hear them, for the rows atop the queue (#177): the one
    /// it hears now (or the crossfader's side, with nothing on air), then the others in turn.
    /// </summary>
    public ObservableCollection<DeckViewModel> Order { get; } = [];

    /// <summary>Called on every playback tick; cheap, and only changes what changed.</summary>
    public void Refresh()
    {
        var decks = owner.ActiveDecks;
        DeckViewModel? live = decks.FirstOrDefault(d => d.Deck == mix.LiveDeck);
        bool single = owner.SingleDeck;
        Now = live is { IsOnAir: true } ? live
            : decks.FirstOrDefault(d => d.IsOnAir)
            // One deck (#462): the song that ended (or was paused) stays on screen until the next
            // one starts, though auto-play's gap moves the crossfader across underneath.
            ?? (single && Now is { HasTrack: true } shown && decks.Contains(shown) ? shown : null)
            ?? (live is { HasTrack: true } || single ? live : null);
        Waiting = single ? decks.FirstOrDefault(d => d != Now) : null;
        foreach (DeckViewModel d in decks)
        {
            // One deck: the song on screen counts down to the next through the gap.
            bool counts = single && d == Now && Waiting is { StartsIn: not null };
            d.ShowNextStartsIn(counts ? Waiting!.StartsIn : null, counts ? Waiting!.GapLength : 0);
        }
        NextInQueue = single && !owner.DecksHidden && Waiting is { HasTrack: true } waiting ? waiting : null;
        NowInQueue = single && !owner.DecksHidden && Now is { HasTrack: true } now ? now : null;
        UpdateOrder(decks, Now ?? live);
        UpdatePlayed(single);

        DeckViewModel? other = null;
        foreach (DeckViewModel d in decks)
        {
            if (d != Now && d.HasTrack && (other is null || other.IsOnAir && !d.IsOnAir))
                other = d;   // a loaded deck, one off air first
        }
        Track? next = other?.Track ?? (queue.Items.Count > 0 ? queue.Items[0].Track : null);
        // Through the gap, the line counts down too (#462): there's no crossfader to see moving.
        int startsIn = other?.StartsIn is { } left ? (int)Math.Max(1, Math.Ceiling(left)) : 0;
        if ((other, next) == _next && next?.DisplayTitle == _nextTitle && next?.DisplayArtist == _nextArtist && single == _nextSingle
            && startsIn == _nextStartsIn)
            return;   // the same as on the last tick: no text made again (#365)
        (_next, _nextTitle, _nextArtist, _nextSingle, _nextStartsIn) = ((other, next), next?.DisplayTitle, next?.DisplayArtist, single, startsIn);
        string label = startsIn > 0 ? $"STARTS IN {startsIn}" : "NEXT";
        NextFrom = other is not null ? single ? label : $"{label} · DECK {other.Label}" : next is not null ? "NEXT · QUEUE" : "NEXT";
        NextText = next is null ? "" : Describe(next);
    }

    private bool InOrder(IReadOnlyList<DeckViewModel> decks, int start)
    {
        if (Order.Count != decks.Count)
            return false;
        for (int i = 0; i < decks.Count; i++)
        {
            if (Order[i] != decks[(start + i) % decks.Count])
                return false;
        }
        return true;
    }

    /// <summary>Where the next song came from on the last tick, and what it said, so its text is made only when it changes.</summary>
    private (DeckViewModel? Deck, Track? Track) _next;
    private string? _nextTitle, _nextArtist;
    private bool _nextSingle;
    private int _nextStartsIn;

    private void UpdateOrder(IReadOnlyList<DeckViewModel> decks, DeckViewModel? first)
    {
        int start = first is null ? 0 : Math.Max(0, IndexOf(decks, first));
        if (InOrder(decks, start))
            return;   // as it was: the usual tick
        var order = Enumerable.Range(0, decks.Count).Select(i => decks[(start + i) % decks.Count]).ToList();
        for (int i = 0; i < order.Count; i++)
        {
            int at = Order.IndexOf(order[i]);
            if (at < 0)
                Order.Insert(i, order[i]);
            else if (at != i)
                Order.Move(at, i);
        }
        while (Order.Count > order.Count)
            Order.RemoveAt(Order.Count - 1);
    }

    private static int IndexOf(IReadOnlyList<DeckViewModel> decks, DeckViewModel deck)
    {
        for (int i = 0; i < decks.Count; i++)
            if (decks[i] == deck)
                return i;
        return -1;
    }

    private static string Describe(Track track) =>
        track.DisplayArtist.Length == 0 ? track.DisplayTitle : $"{track.DisplayTitle} · {track.DisplayArtist}";
}
