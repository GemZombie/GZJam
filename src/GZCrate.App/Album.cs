using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// One folder of songs as GZCrate shows it on the album list (#76, step 3): what the tags say the
/// album is, and what's wrong with them in plain words. A folder is an album when most of its songs
/// agree on the album name, or carry none but are numbered like one record; a folder of loose
/// singles (a "Lindy 140-160" folder), tagged with their albums or not, is a mixed folder, listed
/// but never flagged, since its songs are meant to come from many records.
/// </summary>
internal sealed record Album(
    string Folder,
    string Name,
    string Artist,
    int? Year,
    IReadOnlyList<Track> Songs,
    bool IsMixed,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> Notes)
{
    /// <summary>
    /// A collection: many artists on one album, as it's meant to be (#573). No artist is on half
    /// the songs, or the tags say so: the album artist is Various Artists, or the compilation tag is on.
    /// </summary>
    public bool IsCollection { get; private init; }

    /// <summary>The first song, for the cover.</summary>
    public string FirstSong => Songs[0].Path;

    /// <summary>The folder on disk (<see cref="Folder"/> is within its music folder).</summary>
    public string FullFolder => Path.GetDirectoryName(FirstSong)!;

    /// <summary>Something to fix. Notes (no year, a mixed folder) aren't.</summary>
    public bool HasProblems => Problems.Count > 0;

    /// <summary>A line under the summary: the problems, then the notes.</summary>
    public bool HasNote => Problems.Count + Notes.Count > 0;

    /// <summary>"Count Basie · 1957 · 12 songs".</summary>
    public string Summary => string.Join(" · ", new[]
    {
        Artist,
        Year?.ToString(),
        Songs.Count == 1 ? "1 song" : $"{Songs.Count} songs",
    }.Where(part => !string.IsNullOrEmpty(part)));

    /// <summary>"2 album names · No track numbers", in the problem color.</summary>
    public string ProblemText => string.Join(" · ", Problems);

    /// <summary>" · No year", or "Mixed folder: songs from 9 albums", grayed after the problems.</summary>
    public string NoteText => Notes.Count == 0 ? "" : (Problems.Count > 0 ? " · " : "") + string.Join(" · ", Notes);

    /// <summary>The albums in these songs, one per folder, in the order the songs came (folder order).</summary>
    /// <param name="marked">Whether a song's file has the compilation tag, asked only where the artists don't tell.</param>
    public static IReadOnlyList<Album> FromSongs(IEnumerable<Track> songs, Func<Track, bool>? marked = null)
    {
        var folders = new List<(string Folder, List<Track> Songs)>();
        var byFolder = new Dictionary<string, List<Track>>(StringComparer.Ordinal);
        foreach (var song in songs)
        {
            if (song.IsMissing)
                continue;
            // By the folder on disk: two music folders may each have a "Count Basie" folder.
            string onDisk = Path.GetDirectoryName(song.Path) ?? song.Folder;
            if (!byFolder.TryGetValue(onDisk, out var list))
            {
                byFolder[onDisk] = list = [];
                folders.Add((song.Folder, list));
            }
            list.Add(song);
        }
        return folders.Select(f => Of(f.Folder, f.Songs, marked)).ToList();
    }

    /// <summary>Fewer than this share of songs agreeing on one album name: a mixed folder, not an album.</summary>
    private const double AlbumMajority = 0.5;

    /// <summary>The album any folder on the computer is, in the library or not (#547).</summary>
    public static Album InFolder(string folder, IReadOnlyList<Track> songs) => Of(folder, songs);

    internal static Album Of(string folder, IReadOnlyList<Track> songs, Func<Track, bool>? marked = null)
    {
        var albumNames = Counted(songs.Select(s => s.Album));
        var albumArtists = Counted(songs.Select(s => s.AlbumArtist));
        var artists = Counted(songs.Select(s => s.Artist));
        string folderName = Path.GetFileName(folder.TrimEnd('/', '\\')) is { Length: > 0 } leaf ? leaf : folder;

        int noName = songs.Count(s => string.IsNullOrWhiteSpace(s.Album));
        if (AreLooseSingles(songs, albumNames))
            return new(folder, folderName, artists.Count == 1 ? artists[0].Value : "Various artists",
                null, songs, true, [], [MixedNote(albumNames.Count, noName)]);

        string name = albumNames.Count > 0 ? albumNames[0].Value : folderName;
        string artist = albumArtists.Count > 0 ? albumArtists[0].Value
            : artists.Count == 1 ? artists[0].Value
            : artists.Count > 1 ? "Various artists"
            : "";
        var years = Counted(songs.Select(s => s.Year is > 0 ? s.Year.ToString() : null));
        int? year = years.Count > 0 ? int.Parse(years[0].Value) : null;

        var problems = new List<string>();
        var notes = new List<string>();
        if (albumNames.Count == 0)
            problems.Add("No album name");
        else if (albumNames.Count > 1)
            problems.Add($"{albumNames.Count} album names");
        else if (noName > 0)
            problems.Add(SongCount(noName, "without the album name"));

        bool collection = artists.Count > 1 && (albumArtists.Count > 0 ? Collections.IsVarious(albumArtists[0].Value)
            : !HasMainArtist(songs, artists[0].Value) || marked?.Invoke(songs[0]) == true);
        if (collection)
            notes.Add($"Collection · {artists.Count} artists");
        else if (artists.Count > 1 && albumArtists.Count == 0)
            problems.Add($"{artists.Count} artists and no album artist");
        if (albumArtists.Count > 1)
            problems.Add($"{albumArtists.Count} album artists");

        // Most reissues of old records carry no year, or the reissue's: worth knowing, not worth fixing first.
        if (years.Count == 0)
            notes.Add("No year");
        else if (years.Count > 1)
            notes.Add($"{years.Count} years");

        if (songs.Count > 1)
        {
            int noNumber = songs.Count(s => s.TrackNumber is null or <= 0);
            if (noNumber == songs.Count)
                problems.Add("No track numbers");
            else if (noNumber > 0)
                problems.Add(SongCount(noNumber, "without a track number"));
            else if (songs.GroupBy(s => s.TrackNumber).Any(g => g.Count() > 1))
                problems.Add("Track numbers repeat");
        }

        return new(folder, name, artist, year, songs, false, problems, notes) { IsCollection = collection };
    }

    /// <summary>
    /// One artist is on half the songs or more, alone or with others ("Count Basie", "Count Basie &amp;
    /// Joe Williams"): a band's album with guests, whose album artist is worth filling in, not a collection.
    /// </summary>
    private static bool HasMainArtist(IReadOnlyList<Track> songs, string artist) =>
        songs.Count(s => Names(s.Artist, artist)) >= songs.Count * AlbumMajority;

    /// <summary>Whether an artist tag names <paramref name="artist"/>, as whole words.</summary>
    private static bool Names(string? tag, string artist)
    {
        for (int at = 0; tag is not null && (at = tag.IndexOf(artist, at, StringComparison.OrdinalIgnoreCase)) >= 0; at++)
        {
            int end = at + artist.Length;
            if ((at == 0 || !char.IsLetterOrDigit(tag[at - 1])) && (end == tag.Length || !char.IsLetterOrDigit(tag[end])))
                return true;
        }
        return false;
    }

    /// <summary>
    /// No album name shared by half the songs (songs without one count against it, #516): loose
    /// singles, unless the songs are numbered like one record (1, 2, 3… without repeats), which is
    /// an album whose names are missing, so it's flagged to fix instead. Songs naming two or more
    /// albums are mixed whatever their numbers: each carries its own record's.
    /// </summary>
    private static bool AreLooseSingles(IReadOnlyList<Track> songs, List<(string Value, int Count)> albumNames)
    {
        if (songs.Count < 2 || (albumNames.Count > 0 && albumNames[0].Count >= songs.Count * AlbumMajority))
            return false;
        if (albumNames.Count > 1)
            return true;
        int numbers = songs.Where(s => s.TrackNumber > 0).Select(s => s.TrackNumber).Distinct().Count();
        return numbers < songs.Count * AlbumMajority;
    }

    /// <summary>"Mixed folder: songs from 3 albums", "… and 9 without one", "… with no album names".</summary>
    private static string MixedNote(int albums, int noName) =>
        albums == 0 ? "Mixed folder: songs with no album names"
        : (albums == 1 ? "Mixed folder: songs from 1 album" : $"Mixed folder: songs from {albums} albums")
            + (noName == 0 ? "" : $" and {noName} without one");

    private static string SongCount(int n, string what) => n == 1 ? $"1 song {what}" : $"{n} songs {what}";

    /// <summary>The distinct non-empty values, the most common first (ties: first seen), ignoring case and spaces at the ends.</summary>
    private static List<(string Value, int Count)> Counted(IEnumerable<string?> values)
    {
        var counts = new List<(string Value, int Count)>();
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in values)
        {
            if (raw?.Trim() is not { Length: > 0 } value)
                continue;
            if (index.TryGetValue(value, out int i))
                counts[i] = (counts[i].Value, counts[i].Count + 1);
            else
            {
                index[value] = counts.Count;
                counts.Add((value, 1));
            }
        }
        return counts.Select((c, order) => (c, order))
            .OrderByDescending(x => x.c.Count).ThenBy(x => x.order)
            .Select(x => x.c).ToList();
    }
}

/// <summary>
/// The entry above the albums (#76): every album listed, as one, so the tools and the tag panel
/// work on a whole collection, on all the albums to fix, or on all those a filter finds.
/// </summary>
internal sealed record WholeCollection(string Name, string Summary);
