using System.Text.RegularExpressions;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>The kinds of junk <see cref="JunkTools"/> can take out of tags.</summary>
[Flags]
internal enum Junk
{
    None = 0,

    /// <summary>www.mp3site.com, http://…, name@site.com, wherever they are.</summary>
    WebAddresses = 1,

    /// <summary>"Downloaded from…", "Ripped by…", "Amazon.com Song ID: 12345" and the like.</summary>
    DownloadNotes = 2,

    /// <summary>A comment that's only the program that made the file: "LAME 3.99", "Exact Audio Copy", iTunes' numbers.</summary>
    EncoderNotes = 4,

    /// <summary>"Unknown Artist", "Unknown Album", "Track 01", "Untitled": a ripper's stand-ins, not names.</summary>
    Placeholders = 8,

    /// <summary>Spaces at the ends, and two or more in a row.</summary>
    Spaces = 16,

    /// <summary>Comments that are long or several lines: lyrics or liner notes pasted in.</summary>
    LongComments = 32,

    /// <summary>What's ticked at first: all but long comments, which may be wanted.</summary>
    Usual = WebAddresses | DownloadNotes | EncoderNotes | Placeholders | Spaces,
}

/// <summary>
/// Remove junk (#76): what downloads, rippers and other apps leave in tags, taken out of the
/// tags chosen. A tag left empty is taken off. Like the other tools, it works out the changes
/// first; the window shows them, and taking them makes changes not saved yet.
/// </summary>
internal static partial class JunkTools
{
    /// <summary>The kinds of junk, in the order the window offers them, with what each is called there.</summary>
    public static IReadOnlyList<(Junk Kind, string Label, string Tip)> Kinds { get; } =
    [
        (Junk.WebAddresses, "Web addresses", "www.mp3site.com, http://…, name@site.com"),
        (Junk.DownloadNotes, "Download and rip notes", "\"Downloaded from…\", \"Ripped by…\", \"Amazon.com Song ID: 12345\""),
        (Junk.EncoderNotes, "Encoder notes in comments", "A comment that's only the program that made the file: \"LAME 3.99\", \"Exact Audio Copy\", iTunes' numbers"),
        (Junk.Placeholders, "Unknown Artist, Track 01…", "A ripper's stand-ins, not names: the tag is taken off"),
        (Junk.Spaces, "Extra spaces", "Spaces at the ends, and two or more in a row"),
        (Junk.LongComments, "Long comments", "Comments over 250 characters or several lines long: often lyrics or liner notes pasted in"),
    ];

    /// <summary>Longer than this, or <see cref="LongLines"/> lines or more, a comment is "long".</summary>
    public const int LongComment = 250;
    private const int LongLines = 4;

    /// <summary>The changes that take <paramref name="junk"/> out of these tags.</summary>
    public static IReadOnlyList<TagChange> Remove(IReadOnlyList<SongRow> rows, IReadOnlyCollection<string> fields, Junk junk)
    {
        var changes = new List<TagChange>();
        foreach (var row in rows)
        {
            foreach (string field in TagTools.TextFields.Where(fields.Contains))
            {
                if (row.Value(field) is not { } now)
                    continue;
                string? willBe = Clean(now, field, junk);
                if (willBe != now)
                    changes.Add(new TagChange(row, field, now, willBe));
            }
        }
        return changes;
    }

    /// <summary>The value without the junk asked for; null when nothing's left (the tag is taken off).</summary>
    public static string? Clean(string value, string field, Junk junk)
    {
        bool comment = field == SongFields.Comment;
        if (comment && junk.HasFlag(Junk.LongComments) && (value.Length > LongComment || value.Split('\n').Length >= LongLines))
            return null;
        if (comment && junk.HasFlag(Junk.EncoderNotes) && EncoderNote().IsMatch(value.Trim()))
            return null;
        if (!comment && junk.HasFlag(Junk.Placeholders) && IsPlaceholder(value.Trim(), field))
            return null;

        string text = value;
        bool cut = false;
        if (junk.HasFlag(Junk.DownloadNotes))
            text = Cut(text, DownloadNote(), ref cut);
        if (junk.HasFlag(Junk.WebAddresses))
        {
            text = Cut(text, Email(), ref cut);
            text = Cut(text, WebAddress(), ref cut);
        }
        if (cut)
            text = Tidy(text);
        if (junk.HasFlag(Junk.Spaces))
            text = comment ? SpacesInLines().Replace(text, " ").Trim() : Spaces().Replace(text, " ").Trim();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>
    /// Takes out what <paramref name="junk"/> finds; inside brackets, the brackets go too
    /// ("Caldonia [www.site.com]" → "Caldonia").
    /// </summary>
    private static string Cut(string text, Regex junk, ref bool cut)
    {
        string bracketed = Regex.Replace(text, $@"\s*[\(\[\{{]\s*[^\(\)\[\]\{{\}}]*?(?:{junk})[^\(\)\[\]\{{\}}]*?\s*[\)\]\}}]",
            "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        string done = junk.Replace(bracketed, " ");
        if (done != text)
            cut = true;
        return done;
    }

    /// <summary>What's left once junk is cut: no empty brackets, separators left dangling at the ends, or doubled spaces.</summary>
    private static string Tidy(string text)
    {
        text = EmptyBrackets().Replace(text, "");
        text = Spaces().Replace(text, " ").Trim();
        text = DanglingStart().Replace(text, "");
        text = DanglingEnd().Replace(text, "");
        return text.Trim();
    }

    private static bool IsPlaceholder(string value, string field) => field switch
    {
        SongFields.Title => TrackPlaceholder().IsMatch(value) || value.Equals("Untitled", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Unknown Title", StringComparison.OrdinalIgnoreCase) || value.Equals("Unknown", StringComparison.OrdinalIgnoreCase),
        SongFields.Artist or SongFields.AlbumArtist => value.Equals("Unknown Artist", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Unknown", StringComparison.OrdinalIgnoreCase) || value.Equals("<unknown>", StringComparison.OrdinalIgnoreCase)
            || value.Equals("No Artist", StringComparison.OrdinalIgnoreCase),
        SongFields.Album => value.Equals("Unknown Album", StringComparison.OrdinalIgnoreCase) || value.Equals("Unknown", StringComparison.OrdinalIgnoreCase)
            || value.Equals("<unknown>", StringComparison.OrdinalIgnoreCase) || value.Equals("No Album", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Untitled", StringComparison.OrdinalIgnoreCase),
        SongFields.Genre => value.Equals("Unknown", StringComparison.OrdinalIgnoreCase) || value.Equals("<unknown>", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Unknown Genre", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    // A known ending, so "Vol.1", "St. Louis" and "Mr.Jones" stay.
    [GeneratedRegex(@"(?:\bhttps?://\S+|\bwww\.[\w-]+(?:\.[\w-]+)+\S*|\b[\w-]+(?:\.[\w-]+)*\.(?:com|net|org|info|biz|ru|ua|pl|de|fr|nl|es|it|uk|us|ca|au|io|fm|me|tk|ws|to|cc|tv|mobi|xyz|club|online|site|top)\b(?:/\S*)?)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WebAddress();

    [GeneratedRegex(@"\b[\w.+-]+@[\w-]+(?:\.[\w-]+)+\b", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    // From the note's first words to the end (or to its closing bracket, which Cut takes care of).
    [GeneratedRegex(@"\b(?:(?:downloaded|ripped|uploaded|shared|leaked|encoded|converted|tagged|posted)\s+(?:from|by|at|with|on|to)|brought\s+to\s+you\s+by|get\s+more\s+(?:music|mp3s?|songs)?\s*(?:at|from|on)|visit\s+(?:us\s+at|our\s+site|www)|free\s+(?:mp3\s+)?downloads?|amazon(?:\.com)?\s+song\s+id\s*:?\s*\d+|for\s+promotional\s+use\s+only|promo\s+only)\b[^\)\]\}]*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DownloadNote();

    // The whole comment is the program, or iTunes' row of hex numbers (iTunNORM, iTunSMPB).
    [GeneratedRegex(@"^(?:(?:lame|lavf|lavc|exact\s+audio\s+copy|eac|xld|cdex|audiograbber|fre:ac|foobar2000|mediamonkey|media\s+monkey|windows\s+media\s+player|itunes|ripped\s+with|encoded\s+with|created\s+(?:with|by)|made\s+with)\b.{0,60}|(?:[0-9A-Fa-f]{8}\s+){3,}[0-9A-Fa-f]{8}(?:\s+[0-9A-Fa-f]+)*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex EncoderNote();

    [GeneratedRegex(@"^(?:audio\s+)?(?:track|piste|titel|pista|traccia)\s*\d{1,3}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrackPlaceholder();

    [GeneratedRegex(@"[\(\[\{]\s*[\)\]\}]")]
    private static partial Regex EmptyBrackets();

    [GeneratedRegex(@"^[\s\-–—|:;,/~*_]+")]
    private static partial Regex DanglingStart();

    [GeneratedRegex(@"[\s\-–—|:;,/~*_]+$")]
    private static partial Regex DanglingEnd();

    [GeneratedRegex(@"\s{2,}|[\t\r\n]")]
    private static partial Regex Spaces();

    // In a comment, line breaks stay; only spaces and tabs run together.
    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex SpacesInLines();
}
