using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// A new cover for a song, waiting for Save to put it into the file (#568): dropped on the cover,
/// chosen, pasted, or a release's from MusicBrainz. Songs given it together share this one.
/// <see cref="Whole"/> is the picture as it came when <see cref="Picture"/> is a smaller copy.
/// </summary>
internal sealed record NewCover(byte[] Picture, string From, byte[]? Whole = null)
{
    /// <summary>The same for the same picture, whoever gave it (<see cref="CoverLook.KeyOf"/>).</summary>
    public string Key { get; } = CoverLook.KeyOf(Picture);

    /// <summary>The picture made ready for songs, no bigger than covers are kept; null when it isn't one.</summary>
    public static NewCover? Of(byte[] data, string from)
    {
        if (CoverImages.ForSongs(data, CoverImages.Limit) is not { } picture)
            return null;
        bool smaller = CoverImages.Size(data) is var (w, h) && Math.Max(w, h) > CoverImages.Limit;
        return new NewCover(picture, from, smaller ? data : null);
    }

    /// <summary>The same picture at the size it came in.</summary>
    public NewCover AtFullSize() => Whole is not null && CoverImages.ForSongs(Whole, int.MaxValue) is { } picture ? new NewCover(picture, From) : this;

    /// <summary>Whether the song's file has this very picture as its cover already.</summary>
    public static bool IsIn(string song, byte[] picture) =>
        AlbumArtFinder.Find(song) is { FromFolder: false } now && now.Data.AsSpan().SequenceEqual(picture);

    /// <summary>
    /// The file name for a cover kept beside the songs: the old one's, with the extension its kind
    /// of picture has ("cover.png" for a JPEG becomes "cover.jpg"); folder.jpg (or .png, .webp)
    /// when there was none.
    /// </summary>
    public static string FileName(string? old, byte[] picture)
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
}
