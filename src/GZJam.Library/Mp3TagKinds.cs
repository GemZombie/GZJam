using TagLib;

namespace GZJam.Library;

/// <summary>What making a file's tags one kind does to it.</summary>
public enum TagKindOutcome
{
    /// <summary>Its tags change.</summary>
    Changes,

    /// <summary>Its tags are the kind asked for already.</summary>
    AlreadyRight,

    /// <summary>It's left alone: not an MP3, no tags, or it can't be read.</summary>
    Stays,
}

/// <summary>One file in the plan: its kinds of tag now ("ID3v2.4 + ID3v1"), and what they'll be, or why it stays.</summary>
public sealed record TagKindStep(string Path, TagKindOutcome Outcome, string Now, string WillBe);

/// <summary>
/// One kind of tag in every MP3 (GZCrate, #76), as DJs do in Mp3tag: one ID3v2 version (2.3 is
/// read by everything, Windows Explorer and old players too; 2.4 for those who want it), and the
/// old ID3v1 and APE tags taken off, with anything only in them copied into the ID3v2 tag first,
/// so every app sees the same thing and nothing is lost. Only the tags change: the new file is
/// made in memory, its music checked to be the very same bytes, then written beside the old one
/// and put in its place, so a file is never half written. The old tags are kept to put back.
/// </summary>
public static class Mp3TagKinds
{
    /// <summary>What making <paramref name="path"/>'s tags ID3v2.<paramref name="version"/> would do. Reads the file.</summary>
    public static TagKindStep Plan(string path, int version, bool takeOffOld)
    {
        try
        {
            using var file = TagLib.File.Create(path, ReadStyle.None);
            var (outcome, now, willBe) = Apply(file, version, takeOffOld);   // in memory only: never saved
            return new TagKindStep(path, outcome, now, willBe);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new TagKindStep(path, TagKindOutcome.Stays, "", System.IO.File.Exists(path) ? "Stays: the file can't be read" : "Stays: the file isn't there");
        }
        catch (Exception e) when (e is UnsupportedFormatException or CorruptFileException or NotImplementedException or NotSupportedException
                                      or ArgumentException or InvalidOperationException)
        {
            return new TagKindStep(path, TagKindOutcome.Stays, "", "Stays: its tags can't be read");
        }
    }

    /// <summary>
    /// Makes the file's tags ID3v2.<paramref name="version"/>, without ID3v1 and APE tags with
    /// <paramref name="takeOffOld"/>. The backup to put it back, or why it couldn't be done
    /// ("the file is read-only"); neither when there was nothing to change.
    /// </summary>
    public static (TagBackup? Backup, string? Why) Make(string path, int version, bool takeOffOld) =>
        SafeTagWrite.Make(path, file => Apply(file, version, takeOffOld).Outcome == TagKindOutcome.Changes);

    /// <summary>Puts the file's old tags back, around its music as it is now. Null if it worked; else why not.</summary>
    public static string? Restore(TagBackup backup) => SafeTagWrite.Restore(backup);

    // ───────────── The change, in memory ─────────────

    /// <summary>
    /// Changes the file's tags in memory as asked (the caller saves, or not), and says what it has
    /// now and what it'll have.
    /// </summary>
    private static (TagKindOutcome Outcome, string Now, string WillBe) Apply(TagLib.File file, int version, bool takeOffOld)
    {
        TagTypes disk = file.TagTypesOnDisk;
        string now = Kinds(file);
        if (file is not TagLib.Mpeg.AudioFile)
            return (TagKindOutcome.Stays, now, "Stays: not an MP3");
        bool hasV2 = disk.HasFlag(TagTypes.Id3v2), hasV1 = disk.HasFlag(TagTypes.Id3v1), hasApe = disk.HasFlag(TagTypes.Ape);
        if (!hasV2 && !hasV1 && !hasApe)
            return (TagKindOutcome.Stays, now, "Stays: no tags");
        if (!hasV2 && !takeOffOld)
            return (TagKindOutcome.Stays, now, "Stays: no ID3v2 tag");
        var id3 = (TagLib.Id3v2.Tag)file.GetTag(TagTypes.Id3v2, create: true);
        if (hasV2 && id3.Version == version && !(takeOffOld && (hasV1 || hasApe)))
            return (TagKindOutcome.AlreadyRight, now, "Already right");

        var copied = new List<string>();
        if (takeOffOld)
        {
            if (!hasV2)
                id3.Clear();   // TagLib# fills a new tag from the old ones: they're copied below, and said
            if (hasApe && file.GetTag(TagTypes.Ape) is TagLib.Ape.Tag ape && CopyInto(id3, ape, "APE") is { } fromApe)
                copied.Add(fromApe);
            if (hasV1 && file.GetTag(TagTypes.Id3v1) is { } v1 && CopyInto(id3, v1, "ID3v1") is { } fromV1)
                copied.Add(fromV1);
            file.RemoveTags(TagTypes.Id3v1 | TagTypes.Ape);
        }
        else if (!hasV1)
        {
            file.RemoveTags(TagTypes.Id3v1);   // TagLib# would add one
        }
        id3.Version = (byte)version;
        Reencode(id3);

        string willBe = string.Join(" + ", new[] { $"ID3v2.{version}", !takeOffOld && hasV1 ? "ID3v1" : null, !takeOffOld && hasApe ? "APE" : null }.OfType<string>());
        if (copied.Count > 0)
            willBe += ", with " + string.Join(", ", copied);
        return (TagKindOutcome.Changes, now, willBe);
    }

    /// <summary>
    /// What's in an old tag and not the ID3v2 tag goes into it: the usual fields and the cover,
    /// and an APE tag's others (ReplayGain, a mood…) as ID3's named text. What was copied, as a
    /// DJ reads it ("the year and comment from ID3v1"), or null for nothing.
    /// </summary>
    private static string? CopyInto(TagLib.Id3v2.Tag id3, Tag old, string kind)
    {
        var before = Keys(id3);
        old.CopyTo(id3, overwrite: false);
        if (old is TagLib.Ape.Tag ape)
        {
            foreach (string key in ape)
            {
                if (UsualApeKeys.Contains(key) || ape.GetItem(key) is not { Type: TagLib.Ape.ItemType.Text } item)
                    continue;
                string[] values = [.. item.ToStringArray().Where(v => !string.IsNullOrWhiteSpace(v))];
                if (values.Length == 0
                    || id3.GetFrames<TagLib.Id3v2.UserTextInformationFrame>().Any(u => string.Equals(u.Description, key, StringComparison.OrdinalIgnoreCase))
                    || id3.GetFrames<TagLib.Id3v2.TextInformationFrame>().Any(t => t.Text.SequenceEqual(values)))   // there under its ID3 name
                    continue;
                TagLib.Id3v2.UserTextInformationFrame.Get(id3, key, create: true).Text = values;
            }
        }
        var added = Keys(id3).Except(before).ToList();
        if (added.Count == 0)
            return null;
        var named = added.Select(k => FieldNames.GetValueOrDefault(k.Split(':')[0])).OfType<string>().Distinct().ToList();
        int others = added.Count(k => !FieldNames.ContainsKey(k.Split(':')[0]));
        var parts = new List<string>(named);
        if (others > 0)
            parts.Add(others == 1 ? "1 other tag" : $"{others} other tags");
        string list = parts.Count == 1 ? parts[0] : string.Join(", ", parts[..^1]) + " and " + parts[^1];
        return (named.Count > 0 ? "the " : "") + list + " from " + kind;
    }

    /// <summary>The frames in an ID3v2 tag, named text and comments by their names.</summary>
    private static HashSet<string> Keys(TagLib.Id3v2.Tag id3) =>
        id3.Select(f => f switch
        {
            TagLib.Id3v2.UserTextInformationFrame u => $"TXXX:{u.Description}",
            TagLib.Id3v2.CommentsFrame c => $"COMM:{c.Description}",
            _ => f.FrameId.ToString(StringType.Latin1),
        }).ToHashSet(StringComparer.Ordinal);

    /// <summary>The APE fields TagLib#'s CopyTo takes as the usual ones.</summary>
    private static readonly HashSet<string> UsualApeKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Title", "Subtitle", "Artist", "Album Artist", "AlbumArtist", "Composer", "Album", "Comment", "Genre", "Year",
        "Track", "Disc", "Lyrics", "Copyright", "BPM", "Grouping", "Conductor",
    };

    /// <summary>ID3v2 frames as a DJ knows them.</summary>
    private static readonly Dictionary<string, string> FieldNames = new(StringComparer.Ordinal)
    {
        ["TIT2"] = "title", ["TIT3"] = "subtitle", ["TPE1"] = "artist", ["TPE2"] = "album artist", ["TALB"] = "album",
        ["TDRC"] = "year", ["TYER"] = "year", ["TRCK"] = "track", ["TPOS"] = "disc", ["TCON"] = "genre", ["COMM"] = "comment",
        ["TCOM"] = "composer", ["APIC"] = "cover", ["TBPM"] = "BPM", ["TIT1"] = "grouping", ["USLT"] = "lyrics",
        ["TCOP"] = "copyright", ["TPE3"] = "conductor",
    };

    /// <summary>
    /// Frames TagLib# doesn't know (iTunes' GRP1, MVNM, MVIN) keep the encoding they were read
    /// with; UTF-8 isn't allowed in ID3v2.3, so those are written again in UTF-16.
    /// </summary>
    private static void Reencode(TagLib.Id3v2.Tag id3)
    {
        if (id3.Version >= 4)
            return;
        foreach (var frame in id3.GetFrames().OfType<TagLib.Id3v2.UnknownFrame>().ToList())
        {
            string id = frame.FrameId.ToString(StringType.Latin1);
            if (id is not ("GRP1" or "MVNM" or "MVIN") || frame.Data is not { Count: >= 1 } data || data[0] != 3)
                continue;
            string text = data.ToString(StringType.UTF8, 1, data.Count - 1).TrimEnd('\0');
            id3.RemoveFrame(frame);
            if (text.Length > 0)
                id3.AddFrame(TagWriter.TextFrame(id3, id, text));
        }
    }

    /// <summary>"ID3v2.4 + ID3v1 + APE", "Vorbis comments", "No tags".</summary>
    private static string Kinds(TagLib.File file)
    {
        TagTypes disk = file.TagTypesOnDisk;
        var kinds = new List<string>();
        if (disk.HasFlag(TagTypes.Id3v2))
            kinds.Add(file.GetTag(TagTypes.Id3v2) is TagLib.Id3v2.Tag id3 ? $"ID3v2.{id3.Version}" : "ID3v2");
        if (disk.HasFlag(TagTypes.Id3v1))
            kinds.Add("ID3v1");
        if (disk.HasFlag(TagTypes.Ape))
            kinds.Add("APE");
        if (disk.HasFlag(TagTypes.Xiph))
            kinds.Add("Vorbis comments");
        if (disk.HasFlag(TagTypes.Apple))
            kinds.Add("iTunes tags");
        if (disk.HasFlag(TagTypes.Asf))
            kinds.Add("WMA tags");
        if (disk.HasFlag(TagTypes.RiffInfo))
            kinds.Add("RIFF info");
        return kinds.Count == 0 ? "No tags" : string.Join(" + ", kinds);
    }
}
