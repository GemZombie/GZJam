using GZJam.Library;

namespace GZJam.App.ViewModels;

/// <summary>
/// Choosing a song's version at play time (#9): on a deck before the room hears it, and in the
/// queue, its versions chip lists them, and the one picked takes its place.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>Every version of a song (it among them), the one to play first first: the song list's own copy of each where it has one.</summary>
    public IReadOnlyList<Track> VersionsOf(Track track) =>
        track.VersionKey is { } key && track.VersionCount > 1
            ? [.. _database.VersionsOf(key).Select(v => Library.ResultFor(v.Path) ?? v)]
            : [track];

    /// <summary>
    /// A version, for its versions list: "Live in Paris · 1958 · 3:12 · 142 BPM · played 5× · ♥".
    /// Its title (and artist) first if they aren't <paramref name="beside"/>'s.
    /// </summary>
    public static string DescribeVersion(Track version, Track beside)
    {
        var parts = new List<string>(7);
        bool otherArtist = version.DisplayArtist != beside.DisplayArtist;
        if (version.DisplayTitle != beside.DisplayTitle || otherArtist)
            parts.Add(otherArtist ? $"{version.DisplayTitle} – {version.DisplayArtist}" : version.DisplayTitle);
        parts.Add(WhereFrom(version));
        if (version.Year is { } year)
            parts.Add(year.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (version.Duration > TimeSpan.Zero)
            parts.Add(Format.Duration(version.Duration));
        if (version.Bpm is { } bpm)
            parts.Add($"{Format.Bpm(bpm)} BPM");
        if (version.PlayCount > 0)
            parts.Add(version.PlayCount == 1 ? "played once" : $"played {version.PlayCount}×");
        if (version.Rating == Rating.Loved)
            parts.Add("♥");
        return string.Join(" · ", parts);
    }

    /// <summary>Its album, or with none its folder's name.</summary>
    private static string WhereFrom(Track version) =>
        !string.IsNullOrWhiteSpace(version.Album) ? version.Album
        : Path.GetFileName(Path.GetDirectoryName(version.Path)) is { Length: > 0 } folder ? folder
        : version.FileName;

    /// <summary>
    /// Another version of the deck's song in its place, before the room hears it: the deck starts
    /// it from its start, as any song loaded. Not while the room hears the deck. Undoable.
    /// </summary>
    public async Task<bool> SwapVersionAsync(DeckViewModel deck, Track version)
    {
        if (deck.Track is not { } was || was.Path == version.Path)
            return false;
        if (deck.IsOnAir)
        {
            ShowNotice($"Deck {deck.Label} is playing to the room: its version can be swapped once it's out of the room.");
            return false;
        }
        if (!await LoadToDeckAsync(deck, version, swap: true))
            return false;
        Log.Info($"Deck {deck.Label}: another version of \"{was.DisplayTitle}\" swapped in: {version.Path} for {was.Path}");
        ShowNotice($"Deck {deck.Label}: \"{version.DisplayTitle}\" from {WhereFrom(version)}", 6,
            undo: () => _ = SwapVersionAsync(deck, was));
        return true;
    }

    /// <summary>Another version of a queued song in its place in the queue. Undoable.</summary>
    public void SwapVersion(QueueItem item, Track version)
    {
        Track was = item.Track;
        if (was.Path == version.Path || Queue.Replace(item, version) is not { } now)
            return;
        Log.Info($"Queue: another version of \"{was.DisplayTitle}\" swapped in: {version.Path} for {was.Path}");
        ShowNotice($"Queued: \"{version.DisplayTitle}\" from {WhereFrom(version)}", 6, undo: () =>
        {
            Queue.Replace(now, was);
            Log.Info($"Queue: version swap undone, {was.Path} again");
        });
    }
}
