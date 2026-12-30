using TagLib;

namespace GZJam.Library;

/// <summary>
/// The pictures inside a song file (GZCrate's Covers, #76): what's there, a cover put in, and
/// each one swapped for a smaller copy. These change the file in memory only; the caller saves it
/// (<see cref="SafeTagWrite"/>).
/// </summary>
public static class SongCovers
{
    /// <summary>The song's pictures, from whichever of its tags holds them: the front cover first.</summary>
    public static IReadOnlyList<IPicture> Pictures(TagLib.File file)
    {
        var pictures = Tags(file).SelectMany(t => t.Pictures).Where(p => p.Data.Count > 0).ToList();
        return [.. pictures.Where(p => p.Type == PictureType.FrontCover), .. pictures.Where(p => p.Type != PictureType.FrontCover)];
    }

    /// <summary>
    /// Makes <paramref name="data"/> the song's only cover: in its main tag (the one GZJam writes
    /// into), and in place of the pictures any other of its tags holds, so every app sees the same.
    /// </summary>
    public static void Put(TagLib.File file, byte[] data)
    {
        var picture = new Picture(new ByteVector(data))
        {
            Type = PictureType.FrontCover,
            MimeType = MimeType(data),
            Description = "",
        };
        var main = file.GetTag(MainTag(file), create: true);
        main.Pictures = [picture];
        foreach (var tag in Tags(file).Where(t => !ReferenceEquals(t, main) && t.Pictures.Length > 0))
            tag.Pictures = [picture];
    }

    /// <summary>
    /// Swaps each picture for what <paramref name="change"/> makes of it (null keeps it), in every
    /// tag, each keeping its kind (front cover, back…). Whether any changed.
    /// </summary>
    public static bool Swap(TagLib.File file, Func<byte[], byte[]?> change)
    {
        bool changed = false;
        foreach (var tag in Tags(file).Where(t => t.Pictures.Length > 0))
        {
            var pictures = tag.Pictures;
            var swapped = new IPicture[pictures.Length];
            bool here = false;
            for (int i = 0; i < pictures.Length; i++)
            {
                if (pictures[i].Data.Count > 0 && change(pictures[i].Data.Data) is { } data)
                {
                    swapped[i] = new Picture(new ByteVector(data))
                    {
                        Type = pictures[i].Type,
                        MimeType = MimeType(data),
                        Description = pictures[i].Description ?? "",
                    };
                    here = true;
                }
                else
                {
                    swapped[i] = pictures[i];
                }
            }
            if (here)
            {
                tag.Pictures = swapped;
                if (tag is TagLib.Id3v2.Tag id3)
                    Fresh(file, id3);
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>
    /// Puts <paramref name="data"/> in place of the song's front cover (or its first picture, when
    /// none is marked the front), in every tag holding one: its other pictures (the back, the disc)
    /// stay. Whether it changed anything; a song with no picture gets none.
    /// </summary>
    public static bool ReplaceFront(TagLib.File file, byte[] data)
    {
        bool changed = false;
        foreach (var tag in Tags(file).Where(t => t.Pictures.Length > 0))
        {
            var pictures = tag.Pictures.ToArray();
            int i = Array.FindIndex(pictures, p => p.Type == PictureType.FrontCover && p.Data.Count > 0);
            if (i < 0)
                i = Array.FindIndex(pictures, p => p.Data.Count > 0);
            if (i < 0 || pictures[i].Data.Data.AsSpan().SequenceEqual(data))
                continue;
            pictures[i] = new Picture(new ByteVector(data))
            {
                Type = PictureType.FrontCover,
                MimeType = MimeType(data),
                Description = pictures[i].Description ?? "",
            };
            tag.Pictures = pictures;
            if (tag is TagLib.Id3v2.Tag id3)
                Fresh(file, id3);
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Makes <paramref name="data"/> the song's front cover, whether it has one or not: its other
    /// pictures (the back, the disc) stay. Whether it changed anything.
    /// </summary>
    public static bool SetFront(TagLib.File file, byte[] data)
    {
        if (Pictures(file).Count > 0)
            return ReplaceFront(file, data);
        Put(file, data);
        return true;
    }

    /// <summary>
    /// The ID3v2 tag made again with the same frames: TagLib# keeps a smaller tag the size the old
    /// one was (the rest left empty), and smaller pictures should make a smaller file.
    /// </summary>
    private static void Fresh(TagLib.File file, TagLib.Id3v2.Tag id3)
    {
        var frames = id3.GetFrames().ToList();
        byte version = id3.Version;
        file.RemoveTags(TagTypes.Id3v2);
        var fresh = (TagLib.Id3v2.Tag)file.GetTag(TagTypes.Id3v2, create: true);
        fresh.Clear();   // TagLib# starts it with what the ID3v1 tag has, and that would double every field (#581)
        fresh.Version = version;
        foreach (var frame in frames)
            fresh.AddFrame(frame);
    }

    /// <summary>
    /// Whether the file stays the same size when its pictures get smaller: TagLib# leaves the room
    /// they took in M4A and WMA files, so making their covers smaller gains nothing.
    /// </summary>
    public static bool KeepsItsSize(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".m4a" or ".m4b" or ".mp4" or ".alac" or ".wma" or ".asf";

    /// <summary>A picture's type by its first bytes: PNG, GIF, WebP or else JPEG.</summary>
    public static string MimeType(byte[] data) => data switch
    {
        [0x89, (byte)'P', (byte)'N', (byte)'G', ..] => "image/png",
        [(byte)'G', (byte)'I', (byte)'F', ..] => "image/gif",
        [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] => "image/webp",
        _ => "image/jpeg",
    };

    /// <summary>The tag a cover goes in: the one each kind of file is read by first.</summary>
    private static TagTypes MainTag(TagLib.File file) => file switch
    {
        TagLib.Mpeg4.File => TagTypes.Apple,
        TagLib.Asf.File => TagTypes.Asf,
        TagLib.Flac.File => TagTypes.FlacMetadata,
        TagLib.Ogg.File => TagTypes.Xiph,
        TagLib.Ape.File or TagLib.WavPack.File => TagTypes.Ape,
        _ => TagTypes.Id3v2,   // MP3, WAV, AIFF, AAC
    };

    /// <summary>The file's tags one by one (TagLib# nests them), each once.</summary>
    private static List<Tag> Tags(TagLib.File file)
    {
        var tags = new List<Tag>();
        void Add(Tag? tag)
        {
            if (tag is null || tags.Any(t => ReferenceEquals(t, tag)))
                return;
            if (tag is CombinedTag combined)
            {
                foreach (var inner in combined.Tags)
                    Add(inner);
                // A FLAC file's own pictures live in the combined tag itself.
                if (tag is TagLib.Flac.Metadata)
                    tags.Add(tag);
            }
            else
            {
                tags.Add(tag);
            }
        }
        Add(file.Tag);
        return tags;
    }
}
