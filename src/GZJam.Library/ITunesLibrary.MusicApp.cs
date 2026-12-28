namespace GZJam.Library;

/// <summary>A song as Apple's iTunesLibrary framework gives it (#97), before it's an <see cref="ITunesSong"/>.</summary>
/// <param name="Id">Its persistent id.</param>
/// <param name="LocationType">ITLibMediaItemLocationType: 1 a file; 2 a URL, 3 remote (a stream, iCloud only).</param>
/// <param name="MediaKind">ITLibMediaItemMediaKind: 2 a song, 3 a movie, 4 a podcast, 8 a TV show and so on.</param>
/// <param name="Path">Its file, if it has one.</param>
/// <param name="Rating">0 to 100, 20 a star.</param>
public sealed record MusicAppItem(ulong Id, long LocationType, long MediaKind, string? Path, long Rating, bool RatingComputed,
    long PlayCount, DateTime? LastPlayedUtc, long Bpm, bool DrmProtected,
    string? Title = null, string? Artist = null, string? Album = null, string? Genre = null, long Year = 0,
    string? Grouping = null, string? Comments = null);

/// <summary>A playlist as Apple's iTunesLibrary framework gives it (#97), before it's an <see cref="ITunesPlaylist"/>.</summary>
/// <param name="Kind">ITLibPlaylistKind: 0 a playlist, 1 smart, 2 Genius, 3 a folder, 4 a Genius Mix.</param>
/// <param name="DistinguishedKind">Not 0 for Music's own lists (Music, Movies, Purchased...).</param>
/// <param name="Master">The whole library.</param>
/// <param name="Items">Its songs in order, by persistent id.</param>
public sealed record MusicAppPlaylist(ulong Id, ulong? ParentId, string Name, long Kind, long DistinguishedKind, bool Visible, bool Master,
    IReadOnlyList<ulong> Items);

public sealed partial class ITunesLibrary
{
    // ITLibMediaItemMediaKind: what's kept. Movies, TV shows, podcasts, books and apps aren't songs.
    private const long KindUnknown = 1, KindSong = 2, KindAudiobook = 5, KindMusicVideo = 7, KindVoiceMemo = 17;
    private const long LocationFile = 1;
    private const long PlaylistSmart = 1, PlaylistGenius = 2, PlaylistFolder = 3, PlaylistGeniusMix = 4;

    /// <summary>
    /// The library as the Mac's Music app keeps it, from what Apple's iTunesLibrary framework gave
    /// (<see cref="MusicApp"/>): the same songs and playlists the XML file would have, with
    /// persistent ids spelled as the file spells them (16 hex digits) so they stay the same either way.
    /// </summary>
    public static ITunesLibrary FromMusicApp(string? musicFolder, IEnumerable<MusicAppItem> items, IEnumerable<MusicAppPlaylist> playlists)
    {
        var songs = new List<ITunesSong>();
        var numbers = new Dictionary<ulong, int>();
        foreach (MusicAppItem item in items)
        {
            if (item.LocationType != LocationFile || string.IsNullOrEmpty(item.Path) || numbers.ContainsKey(item.Id))
                continue;
            if (item.MediaKind is not (KindUnknown or KindSong or KindAudiobook or KindMusicVideo or KindVoiceMemo))
                continue;
            int number = songs.Count + 1;
            numbers[item.Id] = number;
            string path = item.Path.Length > 1 ? item.Path.TrimEnd('/') : item.Path;
            songs.Add(new ITunesSong(number, path, StarsOf(item.Rating, item.RatingComputed), (int)Math.Clamp(item.PlayCount, 0, int.MaxValue),
                item.LastPlayedUtc, item.Bpm > 0 ? (int)Math.Min(item.Bpm, int.MaxValue) : null,
                item.DrmProtected || path.EndsWith(".m4p", StringComparison.OrdinalIgnoreCase),
                new ITunesNames(item.Title, item.Artist, item.Album, item.Genre, item.Year is > 0 and < 10000 ? (int)item.Year : null,
                    item.Grouping, item.Comments)));
        }

        var kept = new List<ITunesPlaylist>();
        foreach (MusicAppPlaylist p in playlists)
        {
            if (p.Master || p.DistinguishedKind != 0 || !p.Visible || string.IsNullOrWhiteSpace(p.Name))
                continue;
            ITunesPlaylistKind kind = p.Kind switch
            {
                PlaylistFolder => ITunesPlaylistKind.Folder,
                PlaylistSmart or PlaylistGenius or PlaylistGeniusMix => ITunesPlaylistKind.Smart,
                _ => ITunesPlaylistKind.Playlist,
            };
            IReadOnlyList<int> songIds = kind == ITunesPlaylistKind.Folder ? []
                : p.Items.Select(id => numbers.GetValueOrDefault(id)).Where(n => n != 0).ToList();
            kept.Add(new ITunesPlaylist(Hex(p.Id), p.ParentId is { } parent ? Hex(parent) : null, p.Name.Trim(), kind, songIds));
        }

        // A playlist in a folder that isn't kept (it was hidden) goes to the top, as from the file.
        var ids = kept.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        return new ITunesLibrary
        {
            MusicFolder = string.IsNullOrEmpty(musicFolder) ? null : musicFolder.Length > 1 ? musicFolder.TrimEnd('/') : musicFolder,
            Songs = songs,
            Playlists = kept.Select(p => p.ParentId is null || ids.Contains(p.ParentId) ? p : p with { ParentId = null }).ToList(),
        };
    }

    /// <summary>A persistent id as the XML file spells it.</summary>
    internal static string Hex(ulong id) => id.ToString("X16", System.Globalization.CultureInfo.InvariantCulture);
}
