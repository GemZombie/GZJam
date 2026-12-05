using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GZJam.Library;

/// <summary>
/// Versions of the same song (#9): a live and a studio take, two compilations' copies. Songs are
/// versions of each other when their title and artist match loosely: case, accents and
/// punctuation aside (<i>Stealin' Apples</i>, <i>Stealin Apples</i>), without a leading
/// <i>The</i>, a bracketed or dashed note on the title (<i>(Live)</i>, <i>[Remastered]</i>,
/// <i>- Live at the Savoy</i>), or a band word on the artist (<i>Tommy Dorsey And His
/// Orchestra</i>, <i>Tommy Dorsey</i>). The same title by another artist is a cover, not a
/// version. The DJ can split a song off or join one the match missed (<see cref="LibraryDatabase.SplitVersion"/>).
/// </summary>
public static partial class SongVersions
{
    /// <summary>
    /// The key versions share, or null for a song with no title or no artist (an untitled song
    /// isn't a version of every other one). <paramref name="fileName"/> fills a missing title or
    /// artist as the song list does (<see cref="FileNameTags.Guess"/>).
    /// </summary>
    public static string? Key(string? title, string? artist, string? fileName = null)
    {
        if ((string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist)) && fileName is not null)
        {
            NameTags name = FileNameTags.Guess(fileName);
            if (string.IsNullOrWhiteSpace(title))
                title = name.Title;
            if (string.IsNullOrWhiteSpace(artist))
                artist = name.Artist;
        }
        // Without spaces, since an apostrophe splits words one way in one tag and another in the
        // next: "After You've Gone", "After You Ve Gone".
        string t = Title(title).Replace(" ", ""), a = Artist(artist).Replace(" ", "");
        return t.Length == 0 || a.Length == 0 ? null : t + Separator + a;
    }

    /// <summary>The key of a song the DJ split off from its versions: its own, by its path when split.</summary>
    public static string Alone(string path) => AlonePrefix + path;

    private const char Separator = '\u001f';
    private const string AlonePrefix = "alone\u001f";

    /// <summary>A title as versions compare it.</summary>
    internal static string Title(string? title)
    {
        string s = Plain(title);
        // A note on the title: "(Live)", "[Remastered 2009]". "(Part 2)" is another piece, so it stays.
        s = Brackets().Replace(s, m => PartOf().IsMatch(m.Groups[1].Value) ? " " + m.Groups[1].Value + " " : " ");
        s = DashNote().Replace(s, "");   // "Song - Live at the Savoy"
        return Words(s, leadingThe: true);
    }

    /// <summary>An artist as versions compare it: no band word, no one featured.</summary>
    internal static string Artist(string? artist)
    {
        string s = Words(Brackets().Replace(Plain(artist), " "), leadingThe: true);
        s = Featuring().Replace(s, "");
        s = HisOrHer().Replace(s, "");    // "count basie and his orchestra"
        s = BandWord().Replace(s, "");    // "brian setzer orchestra"
        return s.Trim();
    }

    /// <summary>Lowercase, accents taken off, &amp; read as "and".</summary>
    private static string Plain(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";
        string decomposed = text.Trim().Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (char ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.Replace("&", " and ").ToString();
    }

    /// <summary>Letters and digits only, one space between words; apostrophes join ("you've" is "youve").</summary>
    private static string Words(string text, bool leadingThe)
    {
        var sb = new StringBuilder(text.Length);
        bool space = false;
        foreach (char ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                if (space && sb.Length > 0)
                    sb.Append(' ');
                sb.Append(ch);
                space = false;
            }
            else if (ch is not ('\'' or '’' or '‘' or '`'))
            {
                space = true;
            }
        }
        string s = sb.ToString();
        return leadingThe && s.StartsWith("the ", StringComparison.Ordinal) && s.Length > 4 ? s[4..] : s;
    }

    [GeneratedRegex(@"[\(\[\{]([^\)\]\}]*)[\)\]\}]")]
    private static partial Regex Brackets();

    [GeneratedRegex(@"^\s*(part|pt\.?)\s*\w+\s*$")]
    private static partial Regex PartOf();

    [GeneratedRegex(@"\s+[-–—]\s+.*$")]
    private static partial Regex DashNote();

    [GeneratedRegex(@"\s+(feat|featuring|ft)\b.*$")]
    private static partial Regex Featuring();

    [GeneratedRegex(@"\s+and\s+(his|her|their)\s+\w+(\s+\w+)?$")]
    private static partial Regex HisOrHer();

    [GeneratedRegex(@"\s+(orchestra|band|big band|jazz band|quartet|quintet|sextet|septet|octet|trio|all stars|allstars|combo|ensemble)$")]
    private static partial Regex BandWord();
}
