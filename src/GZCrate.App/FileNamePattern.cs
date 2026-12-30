using System.Text;
using System.Text.RegularExpressions;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// A file name made from a song's tags (#332), as in Mp3tag: <c>%track% - %title%</c>. A pattern
/// with a <c>/</c> or <c>\</c> makes folders too, under the song's music folder
/// (<c>%albumartist%/%album%/%track% - %title%</c>); without one, the song stays in its folder.
/// Names are made to work on Windows, macOS and Linux alike.
/// </summary>
internal static partial class FileNamePattern
{
    /// <summary>The tags a pattern can use, as typed, and what each is.</summary>
    public static IReadOnlyList<(string Tag, string Label)> Tags { get; } =
    [
        ("%title%", "Title"),
        ("%artist%", "Artist"),
        ("%album%", "Album"),
        ("%albumartist%", "Album artist"),
        ("%track%", "Track"),
        ("%year%", "Year"),
        ("%genre%", "Genre"),
    ];

    /// <summary>Ready-made patterns, the first the usual one.</summary>
    public static IReadOnlyList<string> Presets { get; } =
    [
        "%track% - %title%",
        "%track% - %artist% - %title%",
        "%artist% - %title%",
        "%albumartist%/%album%/%track% - %title%",
        "%albumartist%/%year% - %album%/%track% - %title%",
    ];

    /// <summary>The longest a folder's or file's name may be (Windows allows 255; room is left for " (2)").</summary>
    public const int MaxName = 120;

    /// <summary>The longest whole path: Windows' classic limit, which some programs still keep to.</summary>
    public const int MaxPath = 259;

    /// <summary>What's wrong with the pattern itself, or null if it can be used.</summary>
    public static string? Problem(string pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
            return "Type a pattern, like %track% - %title%.";
        foreach (Match m in Placeholder().Matches(pattern))
        {
            if (!Tags.Any(t => t.Tag.Equals(m.Value, StringComparison.OrdinalIgnoreCase)))
                return $"{m.Value} isn't a tag GZCrate knows. Use {string.Join(", ", Tags.Select(t => t.Tag))}.";
        }
        if (!Placeholder().IsMatch(pattern))
            return "The pattern needs at least one tag, like %title%: otherwise every song gets the same name.";
        string last = pattern.Split('/', '\\')[^1];
        if (!Placeholder().IsMatch(last))
            return "The file's name, after the last /, needs a tag in it.";
        if (pattern.TrimStart().StartsWith('/') || pattern.TrimStart().StartsWith('\\') || pattern.Contains(':'))
            return "The pattern makes names inside the song's music folder: leave out drive letters and a leading /.";
        return null;
    }

    /// <summary>Whether the pattern makes folders (has a <c>/</c> or <c>\</c>).</summary>
    public static bool MakesFolders(string pattern) => pattern.Contains('/') || pattern.Contains('\\');

    /// <summary>
    /// Where <paramref name="song"/> goes by <paramref name="pattern"/>: in its own folder, or with
    /// folders under <paramref name="musicFolder"/>. Null and why when it can't: a tag it needs is
    /// missing, or the path would be too long.
    /// </summary>
    public static (string? Path, string? Why) PathFor(string pattern, SongRow song, string musicFolder)
    {
        var parts = pattern.Split('/', '\\').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        var names = new List<string>();
        foreach (string part in parts)
        {
            string? missing = null;
            string text = Placeholder().Replace(part, m =>
            {
                string? value = Value(m.Value.ToLowerInvariant(), song);
                if (string.IsNullOrWhiteSpace(value))
                    missing ??= Tags.First(t => t.Tag.Equals(m.Value, StringComparison.OrdinalIgnoreCase)).Label.ToLowerInvariant();
                return Clean(value ?? "");
            });
            if (missing is not null)
                return (null, $"no {missing}");
            string name = Name(text);
            if (name.Length == 0)
                return (null, "the name would be empty");
            names.Add(name);
        }
        string extension = Path.GetExtension(song.Path);
        string folder = names.Count > 1 ? Path.Combine([musicFolder, .. names[..^1]]) : Path.GetDirectoryName(song.Path)!;
        string path = Path.Combine(folder, names[^1] + extension);
        if (path.Length > MaxPath)
        {
            int over = path.Length - MaxPath;
            string file = names[^1];
            if (file.Length - over < 20)
                return (null, "the path would be too long");
            path = Path.Combine(folder, Name(file[..^over]) + extension);
        }
        return (path, null);
    }

    /// <summary>A tag's value for a file name: the track as two digits, the album artist falling back to the artist,
    /// or to Various Artists on a collection (#573).</summary>
    private static string? Value(string tag, SongRow song) => tag switch
    {
        "%title%" => song.Title,
        "%artist%" => song.Artist,
        "%album%" => song.Album,
        "%albumartist%" => !string.IsNullOrWhiteSpace(song.AlbumArtist) ? song.AlbumArtist
            : song.InCollection ? Collections.VariousArtists : song.Artist,
        "%track%" => SongFields.ParseWhole(song.TrackNumber) is int n and > 0 ? n.ToString("00") : null,
        "%year%" => SongFields.ParseWhole(song.Year) is int y and > 0 ? y.ToString() : null,
        "%genre%" => song.Genre,
        _ => null,
    };

    /// <summary>
    /// A tag's text made safe inside a name: what no system allows becomes the nearest thing that
    /// is ("AC/DC" → "AC-DC", "Swing: Vol 1" → "Swing - Vol 1", quotes → ').
    /// </summary>
    internal static string Clean(string value)
    {
        var text = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            char ch = value[i];
            switch (ch)
            {
                case ':':
                    text.Append(i + 1 < value.Length && value[i + 1] == ' ' ? " -" : "-");
                    break;
                case '/' or '\\' or '|':
                    text.Append('-');
                    break;
                case '"':
                    text.Append('\'');
                    break;
                case '?' or '*' or '<' or '>':
                    break;
                default:
                    if (!char.IsControl(ch))
                        text.Append(ch);
                    break;
            }
        }
        return text.ToString();
    }

    /// <summary>
    /// One folder's or file's name: its text cleaned, spaces tidied, no dot or space at the end
    /// (Windows drops them), not a name Windows keeps for itself (CON, NUL, COM1…), not too long.
    /// </summary>
    internal static string Name(string text)
    {
        string name = Spaces().Replace(Clean(text), " ").Trim();
        if (name.Length > MaxName)
            name = name[..MaxName];
        name = name.TrimEnd('.', ' ');
        if (Reserved().IsMatch(name))
            name += "_";
        return name;
    }

    /// <summary>
    /// Paths with their folders named as they are on disk, where the system takes "count basie" and
    /// "Count Basie" for one folder (Windows, macOS): GZJam's library keeps paths as a scan finds them.
    /// A folder still to be made is named as the first song to go there names it.
    /// </summary>
    internal sealed class FoldersThere(string musicFolder)
    {
        private readonly Dictionary<string, string> _known = new(StringComparer.OrdinalIgnoreCase);

        public string Name(string path) =>
            OperatingSystem.IsLinux() ? path : Path.Combine(Folder(Path.GetDirectoryName(path)!), Path.GetFileName(path));

        private string Folder(string folder)
        {
            if (!LibraryScanner.IsInside(folder, musicFolder) || Folders.Same(folder, musicFolder) || Path.GetDirectoryName(folder) is not { } up)
                return folder;
            if (_known.TryGetValue(folder, out string? known))
                return known;
            string above = Folder(up), name = Path.GetFileName(folder);
            try
            {
                if (Directory.Exists(above))
                    name = Directory.EnumerateDirectories(above, name).Select(Path.GetFileName)
                        .FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) ?? name;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Named by the tags, then.
            }
            return _known[folder] = Path.Combine(above, name);
        }
    }

    [GeneratedRegex("%[A-Za-z]+%")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\..*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Reserved();
}
