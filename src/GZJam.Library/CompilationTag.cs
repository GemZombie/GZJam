namespace GZJam.Library;

/// <summary>
/// The tag that says a song is part of a compilation (#573): iTunes' <c>TCMP</c> in an MP3 and
/// <c>cpil</c> in M4A, <c>COMPILATION</c> in FLAC, Ogg and APE tags, <c>WM/IsCompilation</c> in WMA.
/// "1" for yes; a file may also say "0", or nothing.
/// </summary>
public static class CompilationTag
{
    private const string Frame = "TCMP", Name = "COMPILATION", AsfName = "WM/IsCompilation";
    private static readonly TagLib.ReadOnlyByteVector Atom = "cpil";

    /// <summary>What <see cref="SongFields.Compilation"/> is for a song that's part of one.</summary>
    public const string Yes = "1";

    /// <summary>Whether the song's file says so. False too for one that can't be read.</summary>
    public static bool IsOn(string path)
    {
        try
        {
            using var file = TagLib.File.Create(path, TagLib.ReadStyle.None);
            return Read(file) is { } value && value != "0" && !value.Equals("false", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is TagLib.CorruptFileException or TagLib.UnsupportedFormatException or IOException or UnauthorizedAccessException
                                      or ArgumentException or InvalidOperationException or NotImplementedException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>What an open file says: "1", "0", or null for nothing.</summary>
    internal static string? Read(TagLib.File file) => Kinds.Select(k => file.GetTag(k)).Select(Value).FirstOrDefault(v => v is not null);

    /// <summary>
    /// Says it in an open file's <paramref name="main"/> kind of tag, and in any other that says
    /// something already; null takes it off. Saved by the caller.
    /// </summary>
    internal static void Write(TagLib.File file, TagLib.TagTypes main, string? value)
    {
        foreach (var kind in Kinds)
        {
            var tag = file.GetTag(kind);
            if (tag is not null && (value is not null && kind == main || Value(tag) is not null))
                Set(tag, value);
        }
    }

    private static readonly TagLib.TagTypes[] Kinds =
        [TagLib.TagTypes.Id3v2, TagLib.TagTypes.Xiph, TagLib.TagTypes.Apple, TagLib.TagTypes.Ape, TagLib.TagTypes.Asf];

    private static string? Value(TagLib.Tag? tag)
    {
        string? value = tag switch
        {
            TagLib.Id3v2.Tag id3 => id3.GetFrames<TagLib.Id3v2.TextInformationFrame>(Frame).SelectMany(f => f.Text).FirstOrDefault(),
            TagLib.Ogg.XiphComment xiph => xiph.GetFirstField(Name),
            TagLib.Mpeg4.AppleTag apple => apple.DataBoxes(Atom).Any() ? (apple.IsCompilation ? Yes : "0") : null,
            TagLib.Ape.Tag ape => ape.GetItem(Name)?.ToString(),
            TagLib.Asf.Tag asf => asf.GetDescriptors(AsfName).FirstOrDefault() is { } said
                ? (said.Type == TagLib.Asf.DataType.Unicode ? said.ToString() : said.ToBool() ? Yes : "0") : null,
            _ => null,
        };
        value = value?.Trim().Trim('\0');
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static void Set(TagLib.Tag tag, string? value)
    {
        switch (tag)
        {
            case TagLib.Id3v2.Tag id3:
                id3.SetTextFrame(Frame, value);
                break;
            case TagLib.Ogg.XiphComment xiph:
                if (value is null)
                    xiph.RemoveField(Name);
                else
                    xiph.SetField(Name, value);
                break;
            case TagLib.Mpeg4.AppleTag apple:
                if (value is null)
                    apple.ClearData(Atom);
                else
                    apple.IsCompilation = value == Yes;
                break;
            case TagLib.Ape.Tag ape:
                if (value is null)
                    ape.RemoveItem(Name);
                else
                    ape.SetValue(Name, value);
                break;
            case TagLib.Asf.Tag asf:
                if (value is null)
                    asf.RemoveDescriptors(AsfName);
                else
                    asf.SetDescriptors(AsfName, new TagLib.Asf.ContentDescriptor(AsfName, value == Yes));
                break;
        }
    }
}
