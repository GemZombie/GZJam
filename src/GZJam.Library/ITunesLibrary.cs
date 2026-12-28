using System.Globalization;
using System.Xml;

namespace GZJam.Library;

/// <summary>A song as iTunes or the Music app keeps it (#97): its file, and what iTunes knows of it.</summary>
/// <param name="Id">The library's own number for it, which its playlists list.</param>
/// <param name="Path">Its file, as a full path on this computer.</param>
/// <param name="Stars">Its stars, 1 to 5, as the DJ gave them (not ones iTunes worked out from the album's); null if none.</param>
/// <param name="PlayCount">How often iTunes or Music played it.</param>
/// <param name="LastPlayedUtc">When they last played it, if ever.</param>
/// <param name="Bpm">The BPM typed into iTunes, if any.</param>
/// <param name="Protected">Bought with copy protection (.m4p, before 2009): can't be played outside iTunes.</param>
public sealed record ITunesSong(int Id, string Path, int? Stars, int PlayCount, DateTime? LastPlayedUtc, int? Bpm, bool Protected,
    ITunesNames? Names = null);

/// <summary>
/// A song's names as iTunes or Music keeps them (#97), and its Grouping and Comments (#488): for a
/// file with no tags of its own (a WAV).
/// </summary>
public sealed record ITunesNames(string? Title, string? Artist, string? Album, string? Genre, int? Year,
    string? Grouping = null, string? Comment = null);

/// <summary>What an iTunes or Music playlist is.</summary>
public enum ITunesPlaylistKind
{
    Playlist = 0,
    Folder = 1,
    /// <summary>A smart playlist: read as the songs it holds now.</summary>
    Smart = 2,
}

/// <summary>A playlist or playlist folder as iTunes or Music keeps it (#97).</summary>
/// <param name="Id">Its persistent id, which stays as it's renamed and moved.</param>
/// <param name="ParentId">The folder it's in, by persistent id; null at the top.</param>
/// <param name="SongIds">Its songs in order, by <see cref="ITunesSong.Id"/>; none for a folder.</param>
public sealed record ITunesPlaylist(string Id, string? ParentId, string Name, ITunesPlaylistKind Kind, IReadOnlyList<int> SongIds);

/// <summary>
/// An iTunes or Music library, read from the XML file they share with other programs (#97):
/// <c>iTunes Library.xml</c> on Windows (Preferences › Advanced › <i>Share iTunes Library XML with
/// other applications</i>), or one exported from the Mac's Music app (File › Library › <i>Export
/// Library</i>); on the Mac, the Music app's library is read directly instead (<see cref="MusicApp"/>).
/// Only songs that are files on this computer are kept:
/// Apple Music streams and iCloud-only songs have no file to play.
/// </summary>
public sealed partial class ITunesLibrary
{
    /// <summary>Where iTunes keeps its own copies of songs (its Media folder), if it says.</summary>
    public string? MusicFolder { get; private init; }

    public IReadOnlyList<ITunesSong> Songs { get; private init; } = [];

    /// <summary>The DJ's playlists and folders, in iTunes' order; not iTunes' own lists (Music, Podcasts...).</summary>
    public IReadOnlyList<ITunesPlaylist> Playlists { get; private init; } = [];

    /// <summary>The usual places for the shared XML file on this computer, most likely first, that exist.</summary>
    public static IReadOnlyList<string> FindFiles()
    {
        string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (music.Length == 0)
            music = Path.Combine(home, "Music");
        string[] candidates =
        [
            Path.Combine(music, "iTunes", "iTunes Library.xml"),
            Path.Combine(music, "iTunes", "iTunes Music Library.xml"),
            Path.Combine(music, "Music", "Library.xml"),
            Path.Combine(music, "Library.xml"),
            Path.Combine(home, "Music", "iTunes", "iTunes Library.xml"),
        ];
        return candidates.Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).ToList();
    }

    /// <summary>Reads the library at <paramref name="path"/>. Throws <see cref="FormatException"/> if it isn't one.</summary>
    public static ITunesLibrary Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        return Read(stream);
    }

    /// <summary>Reads a library from <paramref name="stream"/>. Throws <see cref="FormatException"/> if it isn't one.</summary>
    public static ITunesLibrary Read(Stream stream)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreWhitespace = true,
            IgnoreProcessingInstructions = true,
        };
        try
        {
            using var x = XmlReader.Create(stream, settings);
            x.MoveToContent();
            if (x.Name != "plist")
                throw new FormatException("This isn't an iTunes or Music library file.");
            x.Read();
            if (x.NodeType != XmlNodeType.Element || x.Name != "dict")
                throw new FormatException("This isn't an iTunes or Music library file.");

            string? musicFolder = null;
            List<ITunesSong>? songs = null;
            List<ITunesPlaylist>? playlists = null;
            foreach (string key in Keys(x))
            {
                switch (key)
                {
                    case "Music Folder":
                        musicFolder = ReadValue(x) is string folder ? FilePath(folder) : null;
                        break;
                    case "Tracks":
                        songs = ReadSongs(x);
                        break;
                    case "Playlists":
                        playlists = ReadPlaylists(x);
                        break;
                    default:
                        x.Skip();
                        break;
                }
            }
            if (songs is null)
                throw new FormatException("This isn't an iTunes or Music library file: it has no songs list.");
            return new ITunesLibrary { MusicFolder = musicFolder, Songs = songs, Playlists = playlists ?? [] };
        }
        catch (XmlException ex)
        {
            throw new FormatException("The library file couldn't be read: " + ex.Message, ex);
        }
    }

    /// <summary>
    /// The keys of the dict the reader is on, one at a time, with the reader left on each key's value;
    /// the caller reads or skips it. Ends past the dict's end.
    /// </summary>
    private static IEnumerable<string> Keys(XmlReader x)
    {
        if (x.IsEmptyElement)
        {
            x.Read();
            yield break;
        }
        x.Read();
        while (x.NodeType != XmlNodeType.EndElement && !x.EOF)
        {
            if (x.NodeType != XmlNodeType.Element || x.Name != "key")
            {
                x.Skip();
                continue;
            }
            string key = x.ReadElementContentAsString();
            yield return key;
        }
        x.Read();
    }

    /// <summary>A simple value (string, integer, date, true/false), as a string, long, DateTime or bool; null for anything else, skipped.</summary>
    private static object? ReadValue(XmlReader x)
    {
        switch (x.Name)
        {
            case "true":
            case "false":
                bool b = x.Name == "true";
                x.Skip();
                return b;
            case "string":
                return x.ReadElementContentAsString();
            case "integer":
                return long.TryParse(x.ReadElementContentAsString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) ? n : null;
            case "date":
                return DateTime.TryParse(x.ReadElementContentAsString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime d) ? d : null;
            default:
                x.Skip();
                return null;
        }
    }

    private static List<ITunesSong> ReadSongs(XmlReader x)
    {
        var songs = new List<ITunesSong>();
        if (x.Name != "dict")
        {
            x.Skip();
            return songs;
        }
        foreach (string _ in Keys(x))
        {
            if (x.Name != "dict")
            {
                x.Skip();
                continue;
            }
            var fields = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (string field in Keys(x))
                fields[field] = ReadValue(x);
            if (Song(fields) is { } song)
                songs.Add(song);
        }
        return songs;
    }

    /// <summary>
    /// Stars, 1 to 5, from iTunes' rating of 0 to 100 (20 a star); null for none, or for stars iTunes
    /// worked out from the album's rating (<paramref name="computed"/>), which aren't the DJ's own for the song.
    /// </summary>
    internal static int? StarsOf(long rating, bool computed) =>
        computed || rating <= 0 ? null : (int)Math.Clamp((rating + 10) / 20, 1, 5);

    /// <summary>A song from its fields; null for one that isn't a file on this computer (a stream, iCloud only).</summary>
    private static ITunesSong? Song(Dictionary<string, object?> f)
    {
        if (f.GetValueOrDefault("Track ID") is not long id)
            return null;
        if (f.GetValueOrDefault("Track Type") is string type && type != "File")
            return null;
        if (f.GetValueOrDefault("Location") is not string location || FilePath(location) is not { } path)
            return null;
        if (f.GetValueOrDefault("Movie") is true || f.GetValueOrDefault("TV Show") is true || f.GetValueOrDefault("Podcast") is true)
            return null;
        // Stars iTunes worked out from the album's rating aren't the DJ's own for the song.
        int? stars = StarsOf(f.GetValueOrDefault("Rating") is long rating ? rating : 0, f.GetValueOrDefault("Rating Computed") is true);
        int plays = f.GetValueOrDefault("Play Count") is long count ? (int)Math.Max(0, count) : 0;
        DateTime? last = f.GetValueOrDefault("Play Date UTC") is DateTime when ? when : null;
        int? bpm = f.GetValueOrDefault("BPM") is long b && b > 0 ? (int)b : null;
        bool locked = f.GetValueOrDefault("Protected") is true || path.EndsWith(".m4p", StringComparison.OrdinalIgnoreCase);
        var names = new ITunesNames(f.GetValueOrDefault("Name") as string, f.GetValueOrDefault("Artist") as string,
            f.GetValueOrDefault("Album") as string, f.GetValueOrDefault("Genre") as string,
            f.GetValueOrDefault("Year") is long year && year is > 0 and < 10000 ? (int)year : null,
            f.GetValueOrDefault("Grouping") as string, f.GetValueOrDefault("Comments") as string);
        return new ITunesSong((int)id, path, stars, plays, last, bpm, locked, names);
    }

    private static List<ITunesPlaylist> ReadPlaylists(XmlReader x)
    {
        var playlists = new List<ITunesPlaylist>();
        if (x.Name != "array" || x.IsEmptyElement)
        {
            x.Skip();
            return playlists;
        }
        x.Read();
        while (x.NodeType != XmlNodeType.EndElement)
        {
            if (x.Name != "dict")
            {
                x.Skip();
                continue;
            }
            string? id = null, parent = null, name = null;
            bool folder = false, smart = false, own = true;
            List<int> songs = [];
            foreach (string key in Keys(x))
            {
                switch (key)
                {
                    case "Playlist Persistent ID":
                        id = ReadValue(x) as string;
                        break;
                    case "Parent Persistent ID":
                        parent = ReadValue(x) as string;
                        break;
                    case "Name":
                        name = ReadValue(x) as string;
                        break;
                    case "Folder":
                        folder = ReadValue(x) is true;
                        break;
                    case "Smart Info":
                        smart = true;
                        x.Skip();
                        break;
                    // The whole library, and iTunes' own lists (Music, Movies, Podcasts, Purchased,
                    // Genius...), aren't the DJ's playlists; nor are ones iTunes hides.
                    case "Master":
                    case "Distinguished Kind":
                        own &= ReadValue(x) is false or null;
                        break;
                    case "Visible":
                        own &= ReadValue(x) is not false;
                        break;
                    case "Playlist Items":
                        songs = ReadItems(x);
                        break;
                    default:
                        x.Skip();
                        break;
                }
            }
            if (own && id is not null && !string.IsNullOrWhiteSpace(name))
            {
                var kind = folder ? ITunesPlaylistKind.Folder : smart ? ITunesPlaylistKind.Smart : ITunesPlaylistKind.Playlist;
                playlists.Add(new ITunesPlaylist(id, parent, name.Trim(), kind, folder ? [] : songs));
            }
        }
        x.Read();

        // A playlist in a folder that isn't kept (it was hidden) goes to the top.
        var ids = playlists.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        return playlists.Select(p => p.ParentId is null || ids.Contains(p.ParentId) ? p : p with { ParentId = null }).ToList();
    }

    /// <summary>A playlist's songs by track id: an array of dicts, each with a Track ID.</summary>
    private static List<int> ReadItems(XmlReader x)
    {
        var items = new List<int>();
        if (x.Name != "array" || x.IsEmptyElement)
        {
            x.Skip();
            return items;
        }
        x.Read();
        while (x.NodeType != XmlNodeType.EndElement)
        {
            if (x.Name != "dict")
            {
                x.Skip();
                continue;
            }
            foreach (string key in Keys(x))
            {
                if (key == "Track ID" && ReadValue(x) is long id)
                    items.Add((int)id);
                else if (key != "Track ID")
                    x.Skip();
            }
        }
        x.Read();
        return items;
    }

    /// <summary>
    /// A song's file from the address iTunes keeps (<c>file://localhost/C:/Music/A%20Song.mp3</c> on
    /// Windows, <c>file:///Users/me/Music/A%20Song.m4a</c> on a Mac, <c>file://server/share/...</c> for
    /// a shared folder); null if it isn't a file.
    /// </summary>
    internal static string? FilePath(string location)
    {
        const string scheme = "file://";
        if (!location.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
            return null;
        string rest = location[scheme.Length..];
        int slash = rest.IndexOf('/');
        if (slash < 0)
            return null;
        string host = rest[..slash];
        string path;
        try
        {
            path = Uri.UnescapeDataString(rest[slash..]);
        }
        catch (UriFormatException)
        {
            return null;
        }

        bool onDrive = path.Length >= 3 && path[0] == '/' && char.IsAsciiLetter(path[1]) && path[2] == ':';
        if (host.Length > 0 && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            path = @"\\" + host + path.Replace('/', '\\');   // a shared folder
        else if (onDrive)
            path = path[1..].Replace('/', '\\');
        else if (OperatingSystem.IsWindows())
            return null;   // a Mac path, read on Windows: not a file here
        // A folder ends in a separator; a song doesn't.
        return path.Length > 3 ? path.TrimEnd('/', '\\') : path;
    }
}
