using System.Security.Cryptography;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>One of the covers the selected songs have: how many have it, one of those, and a small copy to show.</summary>
internal sealed record SongsCover(string Key, string Song, int Songs, string About, byte[] Small);

/// <summary>
/// The different covers some songs have, in their files or beside them, the most common first
/// (#609). <see cref="Without"/>: how many songs have none.
/// </summary>
internal sealed record CoverLook(IReadOnlyList<string> Paths, IReadOnlyList<SongsCover> Covers, int Different, int Without)
{
    /// <summary>More than these aren't looked through: each song's file is opened for it.</summary>
    public const int MostSongs = 500;

    /// <summary>The most covers listed: more don't fit in a menu.</summary>
    public const int Most = 8;

    /// <summary>The same for two pictures that are the same to the last byte.</summary>
    public static string KeyOf(byte[] picture) => Convert.ToHexString(SHA256.HashData(picture));

    /// <summary>Reads them, one song at a time. While <paramref name="wait"/> says so it keeps off the files: they're being written.</summary>
    public static CoverLook Read(IReadOnlyList<string> paths, Func<bool> wait, CancellationToken stop)
    {
        // The pictures themselves aren't kept: five hundred could be half a gigabyte.
        var found = new Dictionary<string, (string Song, int Songs)>(StringComparer.Ordinal);
        int without = 0;
        foreach (string path in paths)
        {
            if (Find(path) is not { } picture)
            {
                without++;
                continue;
            }
            string key = KeyOf(picture);
            found[key] = found.TryGetValue(key, out var has) ? (has.Song, has.Songs + 1) : (path, 1);
        }
        var covers = new List<SongsCover>();
        foreach (var (key, (song, songs)) in found.OrderByDescending(f => f.Value.Songs).Take(Most))   // as listed, when as many have them
        {
            if (Find(song) is { } picture)
                covers.Add(new SongsCover(key, song, songs, CoverImages.Describe(picture), CoverImages.Shrink(picture, 128) ?? picture));
        }
        return new CoverLook(paths, covers, found.Count, without);

        byte[]? Find(string path)
        {
            while (wait())
            {
                stop.WaitHandle.WaitOne(100);
                stop.ThrowIfCancellationRequested();
            }
            stop.ThrowIfCancellationRequested();
            return AlbumArtFinder.Find(path)?.Data is { } data && CoverImages.Size(data) is not null ? data : null;
        }
    }
}
