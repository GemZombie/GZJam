using System.ComponentModel;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>A song whose file is gone, and where it seems to be now (#490).</summary>
internal sealed class MissingSong(LostSong song) : INotifyPropertyChanged
{
    private bool _use;

    public LostSong Song { get; } = song;

    /// <summary>The file it is now; null while it isn't found.</summary>
    public string? Now { get; private set; }

    /// <summary>What says so: "the same file", "the same song, as long".</summary>
    public string Why { get; private set; } = "";

    /// <summary>There's hardly a doubt: ticked for the DJ. The rest are for the DJ to look over.</summary>
    public bool Sure { get; private set; }

    public bool IsFound => Now is not null;

    /// <summary>Ticked: what GZJam keeps for it goes there.</summary>
    public bool Use
    {
        get => _use;
        set
        {
            if (_use == value || value && !IsFound)
                return;
            _use = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Use)));
        }
    }

    public string FileName => Path.GetFileName(Song.Path);

    /// <summary>"♥ · 2 playlists · 14 plays": what would be lost.</summary>
    public string Keeps
    {
        get
        {
            var parts = new List<string>();
            if (Song.Rating != Rating.Unrated)
                parts.Add(Song.Rating == Rating.Loved ? "♥" : "Broken heart");
            if (Song.Playlists > 0)
                parts.Add(Song.Playlists == 1 ? "1 playlist" : $"{Song.Playlists:N0} playlists");
            if (Song.HasMore)
                parts.Add("cues or marks");
            if (Song.Plays > 0)
                parts.Add(Song.Plays == 1 ? "1 play" : $"{Song.Plays:N0} plays");
            return string.Join(" · ", parts);
        }
    }

    public string NowShown => Now ?? "Not found";

    /// <summary>It's this file now.</summary>
    public void Found(string path, string why, bool sure)
    {
        (Now, Why, Sure) = (path, why, sure);
        _use = sure;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Finds songs again that were moved, renamed or converted where GZJam couldn't follow (#490):
/// by what it knew of each file (its size, date, name and length), then of the song.
/// </summary>
internal static class MissingFiles
{
    /// <summary>How far apart two lengths of one song may be: encoders pad, and tags round.</summary>
    private static readonly TimeSpan SameLength = TimeSpan.FromSeconds(2);

    /// <summary>The songs GZJam keeps something for whose files aren't there, and how many are in a music folder, or on a drive, that isn't there now.</summary>
    public static (IReadOnlyList<MissingSong> Missing, int Away) Lost(LibraryDatabase library, CancellationToken stop = default)
    {
        var away = library.GetRoots().Select(r => r.Path).Where(p => !Directory.Exists(p)).ToList();
        var missing = new List<MissingSong>();
        int waiting = 0;
        foreach (var song in library.GetSongsNotInLibrary())
        {
            stop.ThrowIfCancellationRequested();
            if (away.Any(a => FileSources.IsIn(song.Path, a)))
                waiting++;
            else if (!File.Exists(song.Path))
                missing.Add(new MissingSong(song));
        }
        return (missing, waiting);
    }

    /// <summary>Looks among these songs for the ones not found yet. How many it found.</summary>
    public static int Match(IReadOnlyList<MissingSong> missing, IReadOnlyList<Track> among)
    {
        var bySize = among.Where(t => t.FileSize > 0).ToLookup(t => t.FileSize);
        var byName = among.ToLookup(t => t.FileName, StringComparer.OrdinalIgnoreCase);
        var bySong = among.Select(t => (Key: KeyOf(t.Title, t.Artist, t.FileName), Track: t)).Where(x => x.Key is not null).ToLookup(x => x.Key!, x => x.Track);
        int found = 0;
        foreach (var song in missing.Where(m => !m.IsFound))
        {
            if (Best(song.Song, bySize, byName, bySong) is not var (track, why, sure))
                continue;
            song.Found(track.Path, why, sure);
            found++;
        }
        return found;
    }

    private static (Track Track, string Why, bool Sure)? Best(LostSong song, ILookup<long, Track> bySize, ILookup<string, Track> byName, ILookup<string, Track> bySong)
    {
        string name = Path.GetFileName(song.Path);
        string? key = KeyOf(song.Title, song.Artist, name);
        bool SameSong(Track t) => key is not null && KeyOf(t.Title, t.Artist, t.FileName) == key;

        if (song.Version is { } was)
        {
            var same = bySize[was.Size].ToList();
            if (Nearest(song, same.Where(t => t.ModifiedUtc.Ticks == was.ModifiedTicks || SameName(t, name))) is { } file)
                return (file, "The same file", true);
            if (Nearest(song, same.Where(t => SameSong(t) && AsLong(song, t) != false)) is { } renamed)
                return (renamed, "The same file, renamed", true);
        }
        // Its tags changed since, so its size did too: the name and the length still say which it is.
        var named = byName[name].Where(t => AsLong(song, t) != false).ToList();
        if (Nearest(song, named.Where(t => AsLong(song, t) == true && (SameSong(t) || key is null))) is { } retagged)
            return (retagged, "The same name and length", true);
        if (Nearest(song, named.Where(t => SameFolderName(song.Path, t.Path))) is { } moved)
            return (moved, "The same name and folder", AsLong(song, t: moved) == true);
        var sameSong = key is null ? [] : bySong[key].Where(t => AsLong(song, t) == true).ToList();
        if (Nearest(song, sameSong) is { } other)
            return (other, "The same song and length", false);
        // Nothing but a name: only when no other file has it.
        return named is [var only] ? (only, "The same name", false) : null;
    }

    /// <summary>The one whose folders are most like the song's: copies of an album are apart by that.</summary>
    private static Track? Nearest(LostSong song, IEnumerable<Track> tracks)
    {
        string[] was = Names(song.Path);
        return tracks.MaxBy(t =>
        {
            string[] now = Names(t.Path);
            int same = 0;
            while (same < was.Length && same < now.Length && string.Equals(was[^(same + 1)], now[^(same + 1)], StringComparison.OrdinalIgnoreCase))
                same++;
            return same;
        });
    }

    private static string[] Names(string path) => path.Split('/', '\\');

    private static bool SameName(Track track, string name) => string.Equals(track.FileName, name, StringComparison.OrdinalIgnoreCase);

    private static bool SameFolderName(string a, string b) =>
        Names(a) is [.., var folder, _] && Names(b) is [.., var other, _] && string.Equals(folder, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>Null when either length isn't known.</summary>
    private static bool? AsLong(LostSong song, Track t) =>
        song.Length <= TimeSpan.Zero || t.Duration <= TimeSpan.Zero ? null : (song.Length - t.Duration).Duration() <= SameLength;

    private static string? KeyOf(string? title, string? artist, string fileName) => SongVersions.Key(title, artist, fileName);
}

/// <summary>What GZJam keeps for songs moved to the files they are now (#490), with Undo. No file changes.</summary>
internal sealed class PointJob
{
    private readonly LibraryDatabase _library;
    private readonly JoinedSongs _joined;

    private PointJob(LibraryDatabase library, JoinedSongs joined) => (_library, _joined) = (library, joined);

    public int Count => _joined.Songs.Count;

    /// <summary>Run off the window's thread, with GZJam closed.</summary>
    public static PointJob Run(LibraryDatabase library, IReadOnlyList<(string From, string To)> songs) => new(library, library.JoinSongs(songs));

    public void Undo() => _library.PartSongs(_joined);
}
