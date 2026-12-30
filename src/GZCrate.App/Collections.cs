using System.Collections.Concurrent;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Collections (#573): albums by many artists. What says one is, for the album list
/// (<see cref="Album.IsCollection"/>), and which songs are on one, for names and folders made from
/// tags: with no album artist, a collection goes under Various Artists rather than in a folder for each artist.
/// </summary>
internal static class Collections
{
    /// <summary>The album artist of a collection, as most players know it.</summary>
    public const string VariousArtists = "Various Artists";

    private static readonly HashSet<string> Various = new(StringComparer.OrdinalIgnoreCase) { VariousArtists, "Various", "VA", "V.A.", "V/A" };

    // By file and date: the album list is read again after every save.
    private static readonly ConcurrentDictionary<(string Path, DateTime Written), bool> s_marked = new();

    /// <summary>An album artist that means many.</summary>
    public static bool IsVarious(string? albumArtist) => albumArtist is not null && Various.Contains(albumArtist.Trim());

    /// <summary>Whether a song's file has the compilation tag. Reads the file, once: off the window's thread.</summary>
    public static bool IsMarked(Track song) => s_marked.GetOrAdd((song.Path, song.ModifiedUtc), key => CompilationTag.IsOn(key.Path));

    /// <summary>The album is marked as a collection: its first song has the compilation tag. May read that file: off the window's thread.</summary>
    public static bool IsMarked(Album album) => IsMarked(album.Songs[0]);

    /// <summary>
    /// What marking a song's album changes in its file, or taking the mark off (#578): the compilation
    /// tag, and the album artist Various Artists. Another album artist stays when the mark goes.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> Changes(Track song, bool mark)
    {
        var changes = new Dictionary<string, string?>(StringComparer.Ordinal) { [SongFields.Compilation] = mark ? CompilationTag.Yes : null };
        if (mark || IsVarious(song.AlbumArtist))
            changes[SongFields.AlbumArtist] = mark ? VariousArtists : null;
        return changes;
    }

    /// <summary>
    /// Tells each song whether it's on a collection, before names are made from the tags.
    /// <paramref name="albumOf"/> gives a folder's whole album; else these songs are taken for all of it.
    /// </summary>
    public static void Tell(IReadOnlyList<SongRow> songs, Func<string, Album?>? albumOf = null)
    {
        foreach (var folder in songs.GroupBy(s => s.Folder, StringComparer.Ordinal))
        {
            var album = albumOf?.Invoke(folder.Key) ?? Album.InFolder(folder.Key, folder.Select(s => s.Track).ToList());
            foreach (var song in folder)
                song.InCollection = album.IsCollection && (song.Album is null || string.Equals(song.Album, album.Name, StringComparison.OrdinalIgnoreCase));
        }
    }
}
