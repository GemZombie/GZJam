using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// A cover from MusicBrainz waiting for Save, for one album's folder (#514), and where it goes:
/// where the album's cover is now. In place of the folder's picture (cover.jpg, folder.jpg…) if it
/// has one, and of the front cover in each song that carries one; an album with no cover anywhere
/// gets it as folder.jpg. Worked out when it's taken, so the window can say all of it before Save.
/// </summary>
internal sealed record AlbumCover(string Folder, byte[] Picture, string? FolderPicture, IReadOnlyList<string> Songs)
{
    /// <summary>Whether it takes the place of a cover the album has (otherwise it's the album's first).</summary>
    public bool Replaces => FolderPicture is not null || Songs.Count > 0;

    /// <summary>
    /// Where <paramref name="picture"/> would go for the album in <paramref name="folder"/>, whose
    /// songs are <paramref name="songs"/>. Reads the files; run off the window's thread.
    /// </summary>
    public static AlbumCover Plan(string folder, byte[] picture, IEnumerable<string> songs)
    {
        string? there = AlbumArtFinder.FolderImage(folder);
        var covers = songs.Select(s => (Song: s, Front: FrontCover(s))).Where(s => s.Front is not null).ToList();
        if (there is null && covers.Count == 0)
            return new AlbumCover(folder, picture, null, []);   // its first cover, as folder.jpg
        if (there is not null && ReadAll(there) is { } now && now.AsSpan().SequenceEqual(picture))
            there = null;   // the folder has this very picture already
        var different = covers.Where(s => !s.Front!.AsSpan().SequenceEqual(picture)).Select(s => s.Song).ToList();
        return new AlbumCover(folder, picture, there, different) { Nothing = there is null && different.Count == 0 };
    }

    /// <summary>The album has this cover everywhere already: Save has nothing to do with it.</summary>
    public bool Nothing { get; private init; }

    /// <summary>What Save will do, in a sentence: "Save puts it in place of cover.jpg and the cover in 12 songs."</summary>
    public string WillDo
    {
        get
        {
            if (Nothing)
                return "The album has this cover already.";
            if (!Replaces)
                return $"Save keeps it in the folder as {NewName(null, Picture)}.";
            var places = new List<string>();
            if (FolderPicture is not null)
                places.Add(Path.GetFileName(FolderPicture));
            if (Songs.Count > 0)
                places.Add(Songs.Count == 1 ? "the cover in 1 song" : $"the cover in {Songs.Count:N0} songs");
            return $"Save puts it in place of {string.Join(" and ", places)}.";
        }
    }

    /// <summary>
    /// The new picture's file name: the old one's, with the extension its kind of picture has
    /// ("cover.png" for a JPEG becomes "cover.jpg"); folder.jpg (or .png, .webp) when there was none.
    /// </summary>
    public static string NewName(string? old, byte[] picture)
    {
        string extension = SongCovers.MimeType(picture) switch
        {
            "image/png" => ".png",
            "image/webp" => ".webp",
            _ => ".jpg",
        };
        if (old is null)
            return "folder" + extension;
        string now = Path.GetExtension(old).ToLowerInvariant();
        bool same = now == extension || (extension == ".jpg" && now == ".jpeg");
        return same ? Path.GetFileName(old) : Path.GetFileNameWithoutExtension(old) + extension;
    }

    /// <summary>The song's front cover (or first picture), or null if it has none or can't be read.</summary>
    private static byte[]? FrontCover(string song)
    {
        var (file, _) = SafeTagWrite.Open(song);
        if (file is null)
            return null;
        using (file)
        {
            try
            {
                return SongCovers.Pictures(file) is [var first, ..] ? first.Data.Data : null;
            }
            catch (Exception e) when (e is TagLib.CorruptFileException or NotSupportedException or ArgumentException or InvalidOperationException)
            {
                return null;
            }
        }
    }

    private static byte[]? ReadAll(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
