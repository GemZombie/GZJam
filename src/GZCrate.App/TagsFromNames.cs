using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Tags from file and folder names (#76), as Mp3tag's Filename → Tag: a pattern says how the names
/// are laid out, <c>%track% - %artist% - %title%</c>, with the words and dashes between the tags as
/// they are. With a <c>/</c> it reads folders too, from the end of the path:
/// <c>%artist%/%album%/%track% - %title%</c>. <c>%skip%</c> passes over anything. Underscores
/// count as spaces, and a dash matches any dash.
/// </summary>
internal static partial class TagsFromNames
{
    /// <summary>The tags a pattern can read, as typed, and what each is.</summary>
    public static IReadOnlyList<(string Tag, string Label)> Tags { get; } =
    [
        ("%title%", "Title"),
        ("%artist%", "Artist"),
        ("%album%", "Album"),
        ("%albumartist%", "Album artist"),
        ("%track%", "Track"),
        ("%year%", "Year"),
        ("%genre%", "Genre"),
        ("%skip%", "Skip"),
    ];

    /// <summary>Ready-made patterns for file names, the more particular first: the first most names fit is offered.</summary>
    public static IReadOnlyList<string> NamePresets { get; } =
    [
        "%track% - %artist% - %title%",
        "%track%. %artist% - %title%",
        "%track% %artist% - %title%",
        "%artist% - %track% - %title%",
        "%year% - %artist% - %title%",
        "%year% %artist% - %title%",
        "%artist% - %year% - %title%",
        "%track% - %title%",
        "%track%. %title%",
        "%track% %title%",
        "%artist% - %title%",
        "%title%",
    ];

    /// <summary>Ready-made patterns that read folders too: only offered, never chosen for the DJ.</summary>
    public static IReadOnlyList<string> FolderPresets { get; } =
    [
        "%albumartist%/%album%/%track% - %title%",
        "%artist%/%album%/%track% - %title%",
        "%albumartist%/%year% - %album%/%track% - %title%",
        "%album%/%track% - %title%",
    ];

    private static readonly Dictionary<string, string> FieldOf = new(StringComparer.OrdinalIgnoreCase)
    {
        ["title"] = SongFields.Title,
        ["artist"] = SongFields.Artist,
        ["album"] = SongFields.Album,
        ["albumartist"] = SongFields.AlbumArtist,
        ["track"] = SongFields.Track,
        ["year"] = SongFields.Year,
        ["genre"] = SongFields.Genre,
    };

    private static readonly Dictionary<string, Regex[]?> Compiled = [];

    /// <summary>What's wrong with the pattern itself, or null if it can be used.</summary>
    public static string? Problem(string pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
            return "Type a pattern, like %track% - %title%.";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Placeholder().Matches(pattern))
        {
            string name = m.Groups[1].Value;
            if (IsSkip(name))
                continue;
            if (!FieldOf.ContainsKey(name))
                return $"{m.Value} isn't a tag GZCrate knows. Use {string.Join(", ", Tags.Select(t => t.Tag))}.";
            if (!seen.Add(name))
                return $"{m.Value} is in the pattern twice: each tag can be read once.";
        }
        if (seen.Count == 0)
            return "The pattern needs at least one tag to read, like %title%.";
        if (pattern.Contains(':') || pattern.TrimStart().StartsWith('/') || pattern.TrimStart().StartsWith('\\'))
            return "The pattern reads the end of each path: leave out drive letters and a leading /.";
        if (Parts(pattern).Any(p => p.Length == 0))
            return "Each part between the / needs something in it.";
        return null;
    }

    /// <summary>What this song's path says by <paramref name="pattern"/>: field and value; null if it doesn't fit.</summary>
    public static IReadOnlyDictionary<string, string>? Read(string pattern, string path)
    {
        if (RegexesFor(pattern) is not { } regexes)
            return null;
        string[] segments = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < regexes.Length)
            return null;
        var said = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < regexes.Length; i++)
        {
            string segment = segments[segments.Length - regexes.Length + i];
            if (i == regexes.Length - 1)
                segment = Path.GetFileNameWithoutExtension(segment);
            Match m = regexes[i].Match(Tidy(segment));
            if (!m.Success)
                return null;
            foreach (var (name, field) in FieldOf)
            {
                if (!m.Groups[name].Success || m.Groups[name].Value.Trim() is not { Length: > 0 } value)
                    continue;
                if (field == SongFields.Track)
                {
                    int track = int.Parse(value, CultureInfo.InvariantCulture);
                    if (track == 0)
                        return null;
                    value = track.ToString(CultureInfo.InvariantCulture);
                }
                else if (field == SongFields.Year)
                {
                    int year = int.Parse(value, CultureInfo.InvariantCulture);
                    if (year is < 1890 or > 2039)
                        return null;
                }
                said[field] = value;
            }
        }
        return said.Count > 0 ? said : null;
    }

    /// <summary>
    /// The pattern for these files: the last one used if it fits any of them, else the file-name
    /// preset most of them fit (the more particular when as many do), else the plainest.
    /// </summary>
    public static string Best(IReadOnlyList<string> paths, string? last)
    {
        if (last is not null && Problem(last) is null && paths.Any(p => Read(last, p) is not null))
            return last;
        string best = NamePresets[^1];
        int most = 0;
        foreach (string preset in NamePresets.SkipLast(1))   // every name fits %title%: it's what's left
        {
            int fit = paths.Count(p => Read(preset, p) is not null);
            if (fit > most)
            {
                best = preset;
                most = fit;
            }
        }
        return best;
    }

    /// <summary>
    /// The changes reading these songs' names by <paramref name="pattern"/> makes, and the songs
    /// whose names don't fit it. With <paramref name="keepTags"/>, only tags a song hasn't got are
    /// filled.
    /// </summary>
    public static (IReadOnlyList<TagChange> Changes, IReadOnlyList<SongRow> NotFit) Changes(
        IReadOnlyList<SongRow> rows, string pattern, bool keepTags)
    {
        var changes = new List<TagChange>();
        var notFit = new List<SongRow>();
        if (Problem(pattern) is not null)
            return (changes, notFit);
        foreach (var row in rows)
        {
            if (Read(pattern, row.Path) is not { } said)
            {
                notFit.Add(row);
                continue;
            }
            foreach (string field in SongRow.Fields)
            {
                if (!said.TryGetValue(field, out string? value))
                    continue;
                string? now = row.Value(field);
                if (keepTags && now is not null)
                    continue;
                bool same = field is SongFields.Track or SongFields.Year
                    ? SongFields.ParseWhole(now) == SongFields.ParseWhole(value)
                    : now == value;
                if (!same)
                    changes.Add(new TagChange(row, field, now, value));
            }
        }
        return (changes, notFit);
    }

    private static bool IsSkip(string name) =>
        name.Equals("skip", StringComparison.OrdinalIgnoreCase) || name.Equals("dummy", StringComparison.OrdinalIgnoreCase);

    private static List<string> Parts(string pattern) => pattern.Split('/', '\\').Select(p => p.Trim()).ToList();

    /// <summary>A folder's or file's name as the pattern reads it: underscores as spaces, spaces single.</summary>
    private static string Tidy(string name) => Spaces().Replace(name.Replace('_', ' '), " ").Trim();

    private static Regex[]? RegexesFor(string pattern)
    {
        lock (Compiled)
        {
            if (!Compiled.TryGetValue(pattern, out var regexes))
                Compiled[pattern] = regexes = Problem(pattern) is null ? Parts(pattern).Select(Build).ToArray() : null;
            return regexes;
        }
    }

    private static Regex Build(string part)
    {
        string text = Tidy(part);
        var matches = Placeholder().Matches(text);
        var regex = new StringBuilder("^");
        int at = 0;
        for (int i = 0; i < matches.Count; i++)
        {
            Match token = matches[i];
            regex.Append(Literal(text[at..token.Index]));
            string name = token.Groups[1].Value.ToLowerInvariant();
            int next = i + 1 < matches.Count ? matches[i + 1].Index : text.Length;
            string after = text[(token.Index + token.Length)..next];
            regex.Append(name switch
            {
                _ when IsSkip(name) => i == matches.Count - 1 && after.Length == 0 ? ".*" : ".+?",
                "year" => @"(?<year>\d{4})",
                // "04 Title": two or three digits, so a title that starts with a number ("7 Come 11") stays whole
                "track" => after == " " ? @"(?<track>\d{2,3})" : @"(?<track>\d{1,3})",
                _ when i == matches.Count - 1 && after.Length == 0 => $"(?<{name}>.+)",
                _ => $"(?<{name}>.+?)",
            });
            at = token.Index + token.Length;
        }
        regex.Append(Literal(text[at..])).Append('$');
        return new Regex(regex.ToString(), RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    }

    /// <summary>The words between the tags, as they are: a space matches one or more, a dash any dash.</summary>
    private static string Literal(string text) =>
        Regex.Escape(text).Replace(@"\ ", @"\s+").Replace("-", "[-–—]");

    [GeneratedRegex("%([A-Za-z]+)%")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
