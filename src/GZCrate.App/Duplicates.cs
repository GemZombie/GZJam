using System.Collections.Concurrent;
using System.ComponentModel;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>One of the copies of a song (#490): kept, or put aside.</summary>
internal sealed class SongCopy : INotifyPropertyChanged
{
    private bool _keep;

    public SongCopy(Track track, SongCopies copies)
    {
        Track = track;
        Copies = copies;
        try
        {
            Size = new FileInfo(track.Path).Length;   // now: tags written since the last scan change it
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Size = track.FileSize;
        }
    }

    public Track Track { get; }
    public SongCopies Copies { get; }
    public long Size { get; }

    /// <summary>Ticked: it stays. One of a song's copies always does.</summary>
    public bool Keep
    {
        get => _keep;
        set
        {
            if (_keep == value)
                return;
            if (value || Copies.Songs.Any(c => c != this && c.Keep))
                _keep = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));   // also when it stays as it was: the box shows that
        }
    }

    public string Path => Track.Path;

    /// <summary>kbps, over the whole file.</summary>
    private double Rate => Track.Duration > TimeSpan.Zero ? Size * 8 / 1000.0 / Track.Duration.TotalSeconds : 0;

    private bool IsLossless => System.IO.Path.GetExtension(Path).ToLowerInvariant() is ".flac" or ".wav" or ".aif" or ".aiff" or ".ape" or ".wv" || Rate > 500;

    /// <summary>"FLAC · 24.1 MB", "MP3 · 192 kbps · 4.1 MB".</summary>
    public string Format => string.Join(" · ", new[]
    {
        System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant(),
        IsLossless || Rate <= 0 ? "" : $"{Rate:0} kbps",
        $"{Size / 1048576.0:0.0} MB",
    }.Where(p => p.Length > 0));

    /// <summary>"♥ · 2 labels · 14 plays": what GZJam has for this copy, which the one kept gets.</summary>
    public string Has => string.Join(" · ", new[]
    {
        Track.Rating == Rating.Loved ? "♥" : Track.Rating == Rating.Rejected ? "Broken heart" : "",
        Track.Energy != Energy.Unset ? "energy" : "",
        Track.Labels.Count switch { 0 => "", 1 => "1 label", var n => $"{n:N0} labels" },
        Track.PlayCount switch { 0 => "", 1 => "1 play", var n => $"{n:N0} plays" },
    }.Where(p => p.Length > 0));

    /// <summary>The one to keep, unless the DJ says otherwise: the better sound, then the one GZJam knows more of, then the plainer path.</summary>
    internal static SongCopy Best(IEnumerable<SongCopy> copies) => copies
        .OrderByDescending(c => c.IsLossless)
        .ThenByDescending(c => c.IsLossless ? 0 : Math.Round(c.Rate / 16))   // 320 kbps and 318 are the same
        .ThenByDescending(c => (c.Track.Rating != Rating.Unrated ? 100 : 0) + (c.Track.Energy != Energy.Unset ? 50 : 0) + c.Track.Labels.Count * 20 + c.Track.PlayCount)
        .ThenBy(c => c.Path.Length).ThenBy(c => c.Path, StringComparer.Ordinal).First();

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>A song there are several files of.</summary>
internal sealed class SongCopies
{
    public SongCopies(IEnumerable<Track> tracks)
    {
        Songs = tracks.Select(t => new SongCopy(t, this)).ToList();
        var best = SongCopy.Best(Songs);
        Songs = [best, .. Songs.Where(s => s != best).OrderBy(s => s.Path, StringComparer.OrdinalIgnoreCase)];
        Suggest(wholeAlbums: true);
        Name = string.Join(" · ", new[] { best.Track.DisplayTitle, best.Track.DisplayArtist }.Where(n => !string.IsNullOrWhiteSpace(n)));
    }

    /// <summary>The best one first.</summary>
    public IReadOnlyList<SongCopy> Songs { get; }

    public string Name { get; }

    /// <summary>
    /// Ticks the best copy, and with <paramref name="wholeAlbums"/> also one on each other album: the
    /// same recording on a band's record and on a compilation belongs to both.
    /// </summary>
    public void Suggest(bool wholeAlbums)
    {
        var keep = new List<SongCopy> { Songs[0] };
        if (wholeAlbums)
            foreach (var copy in Songs.Skip(1))
                if (AlbumOf(copy) is { Length: > 0 } album && !keep.Any(k => string.Equals(AlbumOf(k), album, StringComparison.OrdinalIgnoreCase)))
                    keep.Add(copy);
        foreach (var copy in keep)
            copy.Keep = true;
        foreach (var copy in Songs.Except(keep))
            copy.Keep = false;
    }

    private static string AlbumOf(SongCopy copy) => copy.Track.Album?.Trim() ?? "";

    /// <summary>What the list's heading says.</summary>
    public override string ToString() => Name;
}

/// <summary>
/// Finds the same recording saved more than once (#490). What's cheap comes first: only files with
/// the same title and artist, the same name or the same size, and as long as each other, are
/// compared, byte by byte if they may be the very same file, else by their sound from start to end.
/// Versions of a song (a live take, a remaster) aren't copies of it.
/// </summary>
internal static class Duplicates
{
    /// <summary>How far apart two copies' lengths may be: encoders pad, and some tags round.</summary>
    private static readonly TimeSpan SameLength = TimeSpan.FromSeconds(2.5);

    /// <summary>The songs that may be copies of each other, in groups.</summary>
    public static IReadOnlyList<IReadOnlyList<Track>> Candidates(IReadOnlyList<Track> songs)
    {
        var known = songs.Where(s => s.Duration > TimeSpan.Zero).ToList();
        int[] with = Enumerable.Range(0, known.Count).ToArray();
        int GroupOf(int i)
        {
            while (with[i] != i)
                i = with[i] = with[with[i]];
            return i;
        }
        void Join<TKey>(Func<Track, TKey?> key, IEqualityComparer<TKey>? comparer = null)
        {
            foreach (var group in Enumerable.Range(0, known.Count).Select(i => (I: i, Key: key(known[i]))).Where(x => x.Key is not null).GroupBy(x => x.Key!, x => x.I, comparer))
            {
                int last = -1;
                foreach (int i in group.OrderBy(i => known[i].Duration))
                {
                    if (last >= 0 && known[i].Duration - known[last].Duration <= SameLength)
                        with[GroupOf(i)] = GroupOf(last);
                    last = i;
                }
            }
        }
        Join(t => SongVersions.Key(t.Title, t.Artist, t.FileName));
        Join(t => Path.GetFileNameWithoutExtension(t.FileName), StringComparer.OrdinalIgnoreCase);
        Join(t => t.FileSize > 0 ? t.FileSize.ToString(System.Globalization.CultureInfo.InvariantCulture) : null);
        return Enumerable.Range(0, known.Count).GroupBy(GroupOf, i => known[i]).Where(g => g.Count() > 1).Select(g => (IReadOnlyList<Track>)g.ToList()).ToList();
    }

    /// <summary>
    /// The copies among the candidates, and how many files couldn't be read. Tells
    /// <paramref name="progress"/> how many files are done. Run off the window's thread, in half
    /// the computer's processors.
    /// </summary>
    public static (IReadOnlyList<SongCopies> Found, int NotRead) Compare(IReadOnlyList<IReadOnlyList<Track>> candidates, IProgress<int>? progress = null, CancellationToken stop = default)
    {
        var found = new ConcurrentBag<SongCopies>();
        int done = 0, notRead = 0;
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = stop }, group =>
        {
            var prints = new Dictionary<Track, SoundPrint?>();
            SoundPrint? PrintOf(Track t)
            {
                if (prints.TryGetValue(t, out var made))
                    return made;
                try
                {
                    return prints[t] = SoundPrint.Of(t.Path, stop);
                }
                catch (SongReadException)
                {
                    Interlocked.Increment(ref notRead);
                    return prints[t] = null;
                }
            }

            var kinds = new List<List<Track>>();
            foreach (var song in group)
            {
                stop.ThrowIfCancellationRequested();
                if (File.Exists(song.Path))
                {
                    // The very same file is known without listening to it.
                    var same = kinds.FirstOrDefault(k => k.Any(t => IsSameFile(t.Path, song.Path, stop)))
                        ?? kinds.FirstOrDefault(k => (k[0].Duration - song.Duration).Duration() <= SameLength
                            && PrintOf(k[0]) is { } a && PrintOf(song) is { } b && a.Compare(b).IsSame);
                    if (same is null)
                        kinds.Add([song]);
                    else
                        same.Add(song);
                }
                progress?.Report(Interlocked.Increment(ref done));
            }
            foreach (var copies in kinds.Where(k => k.Count > 1))
                found.Add(new SongCopies(copies));
        });
        return (found.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList(), notRead);
    }

    private static bool IsSameFile(string a, string b, CancellationToken stop)
    {
        try
        {
            using var one = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            using var two = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            if (one.Length != two.Length)
                return false;
            byte[] ones = new byte[1 << 18], twos = new byte[1 << 18];
            for (; ; )
            {
                stop.ThrowIfCancellationRequested();
                int read = one.ReadAtLeast(ones, ones.Length, throwOnEndOfStream: false);
                if (two.ReadAtLeast(twos, twos.Length, throwOnEndOfStream: false) != read || !ones.AsSpan(0, read).SequenceEqual(twos.AsSpan(0, read)))
                    return false;
                if (read < ones.Length)
                    return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>
/// Copies put aside (#490): moved into a folder outside the music, never deleted, with what GZJam
/// kept for each given to the copy that stays. Undo puts every file back, and its hearts, cues and
/// playlist entries.
/// </summary>
internal sealed class DuplicateJob
{
    private readonly LibraryDatabase _library;
    private readonly List<(string From, string To, JoinedSongs Joined)> _done = [];
    private readonly List<string> _made = [];

    private DuplicateJob(LibraryDatabase library) => _library = library;

    public IReadOnlyList<(string From, string To)> Done => _done.Select(d => (d.From, d.To)).ToList();

    public IReadOnlyList<(string Path, string Why)> NotMoved { get; private set; } = [];

    public bool Stopped { get; private set; }

    /// <summary>Where a copy goes: its place in its music folder, kept, in the folder for them.</summary>
    internal static string PlaceIn(string aside, string path, IReadOnlyList<LibraryRoot> roots)
    {
        var root = roots.Where(r => FileSources.IsIn(path, r.Path)).MaxBy(r => r.Path.Length);
        if (root is null)
            return Path.Combine(aside, Path.GetFileName(path));
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(root.Path));
        return Path.Combine(aside, name, Path.GetRelativePath(root.Path, path));   // no name: a whole drive
    }

    /// <summary>
    /// The folder offered: beside the music folder, on its drive, so each move is a rename. Null
    /// when the music is a whole drive, with nothing beside it.
    /// </summary>
    internal static string? FolderBeside(IReadOnlyList<LibraryRoot> roots) => roots
        .Select(r => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(r.Path))).OfType<string>()
        .Select(p => Path.Combine(p, "Duplicates from GZCrate")).FirstOrDefault(f => !roots.Any(r => FileSources.IsIn(f, r.Path)));

    /// <summary>Run off the window's thread, with GZJam closed.</summary>
    public static DuplicateJob Run(LibraryDatabase library, IReadOnlyList<(string Copy, string Kept)> songs, string aside, IProgress<int>? progress = null, CancellationToken stop = default)
    {
        var job = new DuplicateJob(library);
        var roots = library.GetRoots();
        var failed = new List<(string, string)>();
        int done = 0;
        foreach (var (copy, kept) in songs)
        {
            if (stop.IsCancellationRequested)
            {
                job.Stopped = true;
                break;
            }
            if (!File.Exists(kept))
                failed.Add((copy, "the copy to keep isn't there"));   // never the last one
            else if (job.Move(copy, PlaceIn(aside, copy, roots), out string to) is { } why)
                failed.Add((copy, why));
            else
            {
                job._done.Add((copy, to, library.JoinSongs([(copy, kept)])));
                library.RemoveSongFiles([copy]);
            }
            progress?.Report(++done);
        }
        foreach (string folder in Enumerable.Reverse(job._made))
            AddToMusic.RemoveIfEmpty(folder);
        job.NotMoved = failed;
        return job;
    }

    private string? Move(string from, string place, out string to)
    {
        to = place;
        string name = Path.Combine(Path.GetDirectoryName(place)!, Path.GetFileNameWithoutExtension(place));
        for (int n = 2; File.Exists(to); n++)
            to = $"{name} ({n}){Path.GetExtension(place)}";
        try
        {
            AddToMusic.MakeFolder(Path.GetDirectoryName(to)!, _made);
            AddToMusic.Transfer(from, to, move: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return CdRip.IsFull(e) ? "the drive is full" : !File.Exists(from) ? "the file isn't there"
                : e is UnauthorizedAccessException ? "it can't be moved there" : "it's in use";
        }
    }

    /// <summary>Puts every copy back. The ones that couldn't be. Run off the window's thread, with GZJam closed.</summary>
    public IReadOnlyList<(string Path, string Why)> Undo(IProgress<int>? progress = null)
    {
        var failed = new List<(string, string)>();
        var scanner = new LibraryScanner(_library);
        int done = 0;
        foreach (var (from, to, joined) in Enumerable.Reverse(_done))
        {
            try
            {
                if (!File.Exists(to))
                    failed.Add((to, "the file isn't there"));
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(from)!);
                    AddToMusic.Transfer(to, from, move: true);
                    scanner.AddFiles([from]);
                    _library.PartSongs(joined);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add((to, File.Exists(from) ? "a file is there now" : "it's in use"));
            }
            progress?.Report(++done);
        }
        foreach (string folder in Enumerable.Reverse(_made))
            AddToMusic.RemoveIfEmpty(folder);
        return failed;
    }
}
