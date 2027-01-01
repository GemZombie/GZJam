namespace GZJam.Library;

/// <summary>A filter menu's group: its name, the field it's about, and its choices, each with the filter it writes.</summary>
public sealed record FilterGroup(string Name, string Field, string Any, IReadOnlyList<(string Name, string Filter)> Choices);

/// <summary>
/// The filters a search's text holds (<c>energy:high</c>, <c>~bpm:140</c>, <c>label:slow</c>), for the
/// menus beside the search boxes (#241): they only ever write into the text, so the box always shows the
/// whole search, and choosing a filter and typing it are the same thing.
/// </summary>
public static class SearchFilters
{
    /// <summary>The fields "Search only in" can put the typed words into, with their names in the menu.</summary>
    public static IReadOnlyList<(string Field, string Name)> TextFields { get; } =
    [
        ("title", "Title"), ("artist", "Artist"), ("album", "Album"), ("genre", "Genre"),
        ("grouping", "Grouping"), ("comment", "Comment"), ("folder", "Folder"), ("file", "File name"),
    ];

    /// <summary>
    /// What a filter menu offers: energy, hearts, when a song was played (at <paramref name="venue"/>
    /// too, once the DJ has chosen one), and the decades the library's songs are from.
    /// </summary>
    public static IReadOnlyList<FilterGroup> Groups(string? venue, IEnumerable<ValueCount> decades)
    {
        var groups = new List<FilterGroup>
        {
            new("Energy", "energy", "Any energy",
            [
                ("High", "energy:high"), ("Medium", "energy:medium"), ("Low", "energy:low"),
                ("Medium or high", "energy:2-3"), ("Not marked", "energy:none"),
            ]),
            new("Hearts", "rating", "Any hearts",
            [
                ("♥ Hearted", "rating:yes"), ("Broken-hearted", "rating:no"), ("Not rated", "rating:none"),
                ("Not broken-hearted", "-rating:no"),
            ]),
            new("Played", "played", "Any time, or never", When("played")),
        };
        if (venue is not null)
            groups.Add(new($"Played at {venue}", "played-here", "Any time, or never", When("played-here")));
        groups.Add(new("Year", "year", "Any year", [.. decades.Select(d =>
            ($"{d.Value}s  ({d.Count:N0})", $"year:{d.Value}-{int.Parse(d.Value, System.Globalization.CultureInfo.InvariantCulture) + 9}"))]));
        return groups;

        static IReadOnlyList<(string, string)> When(string field) =>
        [
            ("In the last week", $"{field}:7"), ("In the last month", $"{field}:30"), ("Ever", $"{field}:yes"),
            ("Never", $"{field}:never"), ("Not in the last week", $"-{field}:7"), ("Not in the last month", $"-{field}:30"),
        ];
    }

    private static readonly string[] s_groupFields = ["energy", "rating", "played", "played-here", "year"];

    /// <summary>Whether one of the menu's filters is in a search: energy, hearts, played, the year, or words in one field.</summary>
    public static bool HasGroupOrField(string text) => LibraryDatabase.SearchTokens(text).Any(t => !t.EndsWith(':')   // artist: still being typed
        && s_groupFields.Concat(TextFields.Select(f => f.Field)).Any(name => IsField(t, name)));

    // ───────────── A field's filter ─────────────

    /// <summary>The filter on <paramref name="field"/> in a search (<c>energy:high</c>, <c>-played:7</c>), if any.</summary>
    public static string? OnField(string text, string field) =>
        LibraryDatabase.SearchTokens(text).LastOrDefault(t => IsField(t, field))?.ToLowerInvariant();

    /// <summary>A search with a filter on <paramref name="field"/> in place of any already there (null: without one).</summary>
    public static string SetField(string text, string field, string? filter) => Replace(text, t => IsField(t, field), filter);

    /// <summary><c>energy:high</c>, <c>-energy:high</c>: a filter on that field, either way round.</summary>
    private static bool IsField(string token, string field) =>
        token.TrimStart('-').StartsWith(field + ":", StringComparison.OrdinalIgnoreCase);

    // ───────────── BPM ─────────────

    /// <summary>The BPM filter in a search (<c>bpm:130-150</c>, <c>~bpm:140</c>), if any.</summary>
    public static string? Bpm(string text) => LibraryDatabase.SearchTokens(text).LastOrDefault(IsBpm)?.ToLowerInvariant();

    /// <summary>A search with a BPM filter in place of any already there (null: without one).</summary>
    public static string SetBpm(string text, string? filter) => Replace(text, IsBpm, filter);

    private static bool IsBpm(string token) =>
        token.StartsWith("bpm:", StringComparison.OrdinalIgnoreCase) || token.StartsWith("~bpm:", StringComparison.OrdinalIgnoreCase);

    // ───────────── Labels ─────────────

    /// <summary>The label a search filters on ("Lindy"), "none" for songs without one, or null.</summary>
    public static string? Label(string text) => LibraryDatabase.SearchTokens(text).Where(IsLabel)
        .Select(t => t[(t.IndexOf(':') + 1)..].Trim('"')).LastOrDefault(v => v.Length > 0);

    /// <summary>How many labels a search filters on: two with an OR between them (#245).</summary>
    public static int Labels(string text) => LibraryDatabase.SearchTokens(text).Count(t => IsLabel(t) && !t.EndsWith(':'));

    /// <summary>A search for a label (quoted if it has spaces), "none", or (null) without a label filter.</summary>
    public static string SetLabel(string text, string? label) =>
        Replace(text, IsLabel, label is null ? null : label.Contains(' ') ? $"label:\"{label}\"" : $"label:{label}");

    private static bool IsLabel(string token) =>
        token.StartsWith("label:", StringComparison.OrdinalIgnoreCase) || token.StartsWith("labels:", StringComparison.OrdinalIgnoreCase);

    // ───────────── Where the words are searched ─────────────

    /// <summary>Whether a search has words to search for (plain, or in a field), so "Search only in" has something to move.</summary>
    public static bool HasWords(string text) => LibraryDatabase.SearchTokens(text).Any(t => WordsField(t) is not null);

    /// <summary>
    /// Where the typed words are searched: "" for everywhere (plain words), a field if every one is
    /// in it (<c>artist:basie</c>), null for a mix, or no words at all.
    /// </summary>
    public static string? SearchedIn(string text)
    {
        var places = LibraryDatabase.SearchTokens(text).Select(WordsField).Where(f => f is not null).Distinct().ToList();
        return places.Count == 1 ? places[0] : null;
    }

    /// <summary>
    /// "Search only in": the typed words (and any already in a field) move into
    /// <paramref name="field"/>, <c>basie</c> becoming <c>artist:basie</c>; null puts them back
    /// as plain words, searched everywhere. Other filters stay as they are.
    /// </summary>
    public static string MoveWordsInto(string text, string? field) =>
        string.Join(' ', LibraryDatabase.SearchTokens(text).Select(token =>
        {
            if (WordsField(token) is null)
                return token;
            string minus = token.StartsWith('-') ? "-" : "";
            string word = token[minus.Length..];
            if (!word.StartsWith('"') && word.IndexOf(':') is var colon and > 0)
                word = word[(colon + 1)..];
            return field is null ? minus + word : $"{minus}{field}:{word}";
        }));

    /// <summary>The field a token's words are searched in: "" for plain words, the field for <c>artist:basie</c>, null for any other filter.</summary>
    private static string? WordsField(string token)
    {
        string word = token.TrimStart('-');
        if (word.Length == 0 || token == LibraryDatabase.OrWord)
            return null;
        if (word.StartsWith('"'))
            return "";
        int colon = word.IndexOf(':');
        if (colon < 0)
            return "";
        string field = word[..colon].ToLowerInvariant();
        return TextFields.Any(f => f.Field == field) ? field : null;
    }

    // ───────────── Swapping filters ─────────────

    /// <summary>Swaps the filters <paramref name="matches"/> picks out of a search for <paramref name="filter"/> (null: just removes them).</summary>
    private static string Replace(string text, Func<string, bool> matches, string? filter)
    {
        var tokens = Without(LibraryDatabase.SearchTokens(text).ToList(), matches);
        if (filter is not null)
            tokens.Add(filter);
        return string.Join(' ', tokens);
    }

    /// <summary>
    /// The tokens without those <paramref name="matches"/> picks, each taking the <c>OR</c> that
    /// joined it with it, so what's left isn't joined by mistake (<c>rating:yes OR energy:high
    /// basie</c> without energy is <c>rating:yes basie</c>) and no <c>OR</c> is left behind (#245).
    /// </summary>
    private static List<string> Without(List<string> tokens, Func<string, bool> matches)
    {
        const string or = LibraryDatabase.OrWord;
        var kept = new List<string>();
        for (int i = 0; i < tokens.Count; i++)
        {
            if (!matches(tokens[i]))
            {
                if (tokens[i] != or || (kept.Count > 0 && kept[^1] != or))
                    kept.Add(tokens[i]);
                continue;
            }
            if (kept.Count > 0 && kept[^1] == or)
                kept.RemoveAt(kept.Count - 1);   // "a OR this"
            else if (i + 1 < tokens.Count && tokens[i + 1] == or)
                i++;                             // "this OR b"
        }
        if (kept.Count > 0 && kept[^1] == or)
            kept.RemoveAt(kept.Count - 1);
        return kept;
    }
}
