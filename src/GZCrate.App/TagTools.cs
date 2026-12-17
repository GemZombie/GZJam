using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>One tag of one song a tool would change, shown before it's taken.</summary>
internal sealed record TagChange(SongRow Song, string Field, string? Now, string? WillBe)
{
    public string SongName => Song.Title ?? Song.FileName;

    /// <summary>Its folder, as the preview's groups show it.</summary>
    public string Folder => Previews.FolderOf(Song.Path);
    public string Tag => SongFields.Describe(Field);

    /// <summary>What the preview shows it'll be: the new value, or that the tag is taken off.</summary>
    public string WillBeShown => WillBe ?? "(taken off)";
}

/// <summary>How <see cref="TagTools.FixCase"/> writes a tag.</summary>
internal enum CaseStyle
{
    /// <summary>The Kid from Red Bank: every word capitalized, small words like "from" not.</summary>
    Title,
    /// <summary>The kid from red bank: only the first word.</summary>
    Sentence,
    Upper,
    Lower,
}

/// <summary>
/// Tools for the text of many tags at once (#76, "Jobs on many songs"): fixing case, and find
/// and replace. Each works out the changes first; the window shows them, and taking them makes
/// changes not saved yet, like every other tool.
/// </summary>
internal static class TagTools
{
    /// <summary>The tags these tools work on: the ones that are text.</summary>
    public static IReadOnlyList<string> TextFields { get; } =
        [SongFields.Title, SongFields.Artist, SongFields.Album, SongFields.AlbumArtist, SongFields.Genre, SongFields.Comment];

    /// <summary>Spelled like this whatever the case is fixed to (the DJ can change the list).</summary>
    public const string KeepWords = "DJ, AC/DC, McShann, II, III, IV, BBC, NYC, USA, UK, TV";

    private static readonly HashSet<string> SmallWords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "as", "at", "but", "by", "for", "from", "in", "into", "nor", "of", "on", "or", "the", "to", "vs", "with",
    };

    private static readonly Regex Word = new(@"[\p{L}\p{M}\p{N}'’]+", RegexOptions.CultureInvariant);

    /// <summary>
    /// The changes that fix the case of these tags. With <paramref name="onlyShouting"/>, only a
    /// tag written ALL IN CAPITALS or all in lower case changes, so "McShann" and "DeFranco" are
    /// left alone.
    /// </summary>
    public static IReadOnlyList<TagChange> FixCase(IReadOnlyList<SongRow> rows, IReadOnlyCollection<string> fields,
        CaseStyle style, bool onlyShouting, string keepWords)
    {
        var keep = Keep(keepWords);
        var changes = new List<TagChange>();
        foreach (var row in rows)
        {
            foreach (string field in TextFields.Where(fields.Contains))
            {
                if (row.Value(field) is not { } now || (onlyShouting && !Shouting(now)))
                    continue;
                string fixedCase = WithKeepWords(Case(now, style), keep, style);
                if (fixedCase != now)
                    changes.Add(new TagChange(row, field, now, fixedCase));
            }
        }
        return changes;
    }

    /// <summary>ALL CAPITALS, or all lower case (with at least one letter).</summary>
    public static bool Shouting(string value) =>
        value.Any(char.IsLetter) && (value == value.ToUpperInvariant() || value == value.ToLowerInvariant());

    /// <summary>The value in this case, before the words to keep.</summary>
    public static string Case(string value, CaseStyle style) => style switch
    {
        CaseStyle.Upper => value.ToUpperInvariant(),
        CaseStyle.Lower => value.ToLowerInvariant(),
        CaseStyle.Sentence => SentenceCase(value),
        _ => TitleCase(value),
    };

    private static string TitleCase(string value)
    {
        var words = Word.Matches(value);
        var sb = new StringBuilder(value.Length);
        int at = 0;
        for (int i = 0; i < words.Count; i++)
        {
            var word = words[i];
            sb.Append(value, at, word.Index - at);
            string lower = word.Value.ToLowerInvariant();
            bool small = SmallWords.Contains(lower) && i > 0 && i < words.Count - 1 && !StartsPhrase(value, word.Index);
            sb.Append(small ? lower : Capital(lower));
            at = word.Index + word.Length;
        }
        sb.Append(value, at, value.Length - at);
        return sb.ToString();
    }

    private static string SentenceCase(string value)
    {
        var words = Word.Matches(value);
        var sb = new StringBuilder(value.Length);
        int at = 0;
        for (int i = 0; i < words.Count; i++)
        {
            var word = words[i];
            sb.Append(value, at, word.Index - at);
            string lower = word.Value.ToLowerInvariant();
            bool first = i == 0 || StartsPhrase(value, word.Index) || EndsSentence(value, word.Index);
            sb.Append(first || lower == "i" || lower.StartsWith("i'", StringComparison.Ordinal) || lower.StartsWith("i’", StringComparison.Ordinal)
                ? Capital(lower) : lower);
            at = word.Index + word.Length;
        }
        sb.Append(value, at, value.Length - at);
        return sb.ToString();
    }

    /// <summary>The word starts a part of its own: after "(", ":", " - " and the like.</summary>
    private static bool StartsPhrase(string value, int index)
    {
        int i = index - 1;
        bool space = false;
        while (i >= 0 && value[i] == ' ')
        {
            i--;
            space = true;
        }
        if (i < 0)
            return true;
        return value[i] is '(' or '[' or '{' or ':' or '/' or '"' or '“' or '–' or '—' || (value[i] == '-' && space);
    }

    private static bool EndsSentence(string value, int index)
    {
        int i = index - 1;
        while (i >= 0 && value[i] == ' ')
            i--;
        return i >= 0 && i < index - 1 && value[i] is '.' or '!' or '?';
    }

    private static string Capital(string word)
    {
        int first = 0;
        while (first < word.Length && !char.IsLetterOrDigit(word[first]))
            first++;
        return first < word.Length ? string.Concat(word.AsSpan(0, first), char.ToUpperInvariant(word[first]).ToString(), word.AsSpan(first + 1)) : word;
    }

    /// <summary>The words to keep, from the DJ's list (commas between them).</summary>
    public static IReadOnlyList<string> Keep(string keepWords) =>
        keepWords.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();

    private static string WithKeepWords(string value, IReadOnlyList<string> keep, CaseStyle style)
    {
        if (style is CaseStyle.Upper or CaseStyle.Lower)
            return value;
        foreach (string word in keep)
            value = Regex.Replace(value, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(word)}(?![\p{{L}}\p{{N}}])", word.Replace("$", "$$"),
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return value;
    }

    /// <summary>Why this find can't be used ("The pattern isn't a regular expression…"); null: it can.</summary>
    public static string? FindProblem(string find, bool regex)
    {
        if (find.Length == 0)
            return "Type what to find.";
        if (!regex)
            return null;
        try
        {
            _ = new Regex(find, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            return null;
        }
        catch (ArgumentException e)
        {
            return "That isn't a regular expression GZCrate can use: " + e.Message;
        }
    }

    /// <summary>
    /// The changes that replace <paramref name="find"/> with <paramref name="with"/> in these
    /// tags. A tag left empty is taken off. With <paramref name="regex"/>, $1 in the replacement
    /// is the first group found.
    /// </summary>
    public static IReadOnlyList<TagChange> Replace(IReadOnlyList<SongRow> rows, IReadOnlyCollection<string> fields,
        string find, string with, bool matchCase, bool wholeWords, bool regex)
    {
        if (FindProblem(find, regex) is not null)
            return [];
        string pattern = regex ? find : Regex.Escape(find);
        if (wholeWords)
            pattern = $@"(?<![\p{{L}}\p{{N}}_])(?:{pattern})(?![\p{{L}}\p{{N}}_])";
        var options = RegexOptions.CultureInvariant | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
        var search = new Regex(pattern, options, TimeSpan.FromSeconds(1));
        string replacement = regex ? with : with.Replace("$", "$$");

        var changes = new List<TagChange>();
        foreach (var row in rows)
        {
            foreach (string field in TextFields.Where(fields.Contains))
            {
                if (row.Value(field) is not { } now)
                    continue;
                string replaced;
                try
                {
                    replaced = search.Replace(now, replacement);
                }
                catch (RegexMatchTimeoutException)
                {
                    continue;
                }
                string? willBe = string.IsNullOrWhiteSpace(replaced) ? null : replaced.Trim();
                if (willBe != now)
                    changes.Add(new TagChange(row, field, now, willBe));
            }
        }
        return changes;
    }

    /// <summary>Takes the changes, as changes not saved yet. How many songs changed.</summary>
    public static int Take(IReadOnlyList<TagChange> changes)
    {
        foreach (var change in changes)
            change.Song.Set(change.Field, change.WillBe);
        return changes.Select(c => c.Song).Distinct().Count();
    }
}
