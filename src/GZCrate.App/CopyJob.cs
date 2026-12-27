using System.Buffers.Binary;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>A song to save a changed copy of: a cleaned one, or a trimmed one.</summary>
internal abstract record CopyOrder(string Path)
{
    /// <summary>What the copy is, in its name and title: "cleaned" for "Song (cleaned)".</summary>
    public abstract string Kind { get; }

    /// <summary>The copy's sound. Throws <see cref="SongReadException"/> when the song can't be read.</summary>
    public abstract Recording Make(CancellationToken stop);

    /// <summary>The copy is in the library: gives it what GZJam keeps for the song, if it should have that.</summary>
    public virtual void Added(LibraryDatabase library, string copy) { }

    /// <summary>The copy was taken away again: gives the song back what the copy took from it.</summary>
    public virtual void Undone(LibraryDatabase library) { }
}

/// <summary>A song to save a cleaned copy of, and how strongly to clean it (<see cref="SongCleaner.Clean"/>).</summary>
internal sealed record CleanOrder(string Path, double Strength) : CopyOrder(Path)
{
    public override string Kind => "cleaned";

    public override Recording Make(CancellationToken stop) => SongCleaner.Listen(SongReader.Read(Path, stop), stop).Clean(Strength, stop);
}

/// <summary>
/// Saves cleaned copies of songs from worn records (#275), or a song's trimmed copy (#526): a FLAC
/// beside each song, named and titled "… (cleaned)", with its tags and cover. The song itself is
/// only read. A copy takes its name when it's whole, never over a file that's there; Undo takes
/// the copies away again.
/// </summary>
internal sealed class CopyJob
{
    private readonly LibraryDatabase _database;
    private readonly LibraryDatabase _library;
    private readonly List<(string Path, long Size, DateTime Written)> _made = [];
    private readonly List<(CopyOrder Order, string Copy)> _orders = [];
    private readonly List<(string Path, string Why)> _failed = [];

    private CopyJob(LibraryDatabase database, LibraryDatabase library, string kind) => (_database, _library, Kind) = (database, library, kind);

    /// <summary>What the copies are: "cleaned" or "trimmed".</summary>
    public string Kind { get; }

    /// <summary>The copies made.</summary>
    public IReadOnlyList<string> Made => _made.Select(m => m.Path).ToList();

    /// <summary>The songs with no copy, and why.</summary>
    public IReadOnlyList<(string Path, string Why)> Failed => _failed;

    /// <summary>The copies are in the library, with what they should have of their songs'. False when GZJam opened first.</summary>
    public bool IsAdded { get; private set; }

    /// <summary>Stopped before the last song (Stop, or GZJam opening).</summary>
    public bool Stopped { get; private set; }

    /// <summary>Makes each copy, until <paramref name="stop"/>. Run off the window's thread: a few seconds a song.</summary>
    /// <param name="database">Where the songs are listed: GZJam's library, or the folder that's open.</param>
    /// <param name="mayAdd">Whether the copies can go into the library now: not once GZJam is open, which finds them itself.</param>
    /// <param name="library">GZJam's library, with the cues and the rest it keeps for songs, when <paramref name="database"/> is a folder's.</param>
    public static CopyJob Run(LibraryDatabase database, IReadOnlyList<CopyOrder> orders, IProgress<int>? progress = null,
        CancellationToken stop = default, Func<bool>? mayAdd = null, LibraryDatabase? library = null)
    {
        var job = new CopyJob(database, library ?? database, orders.Count > 0 ? orders[0].Kind : "");
        int done = 0;
        foreach (var order in orders)
        {
            if (stop.IsCancellationRequested || !job.One(order, stop))
            {
                job.Stopped = stop.IsCancellationRequested;
                break;
            }
            progress?.Report(++done);
        }
        if (job._made.Count > 0 && mayAdd?.Invoke() != false)
        {
            new LibraryScanner(database).AddFiles(job.Made);
            foreach (var (order, copy) in job._orders)
                order.Added(job._library, copy);
            job.IsAdded = true;
        }
        return job;
    }

    /// <summary>One song. False when the rest needn't be tried: stopped, or there's no room.</summary>
    private bool One(CopyOrder order, CancellationToken stop)
    {
        string? partial = null;
        try
        {
            var sound = order.Make(stop);
            string to = NameFor(order.Path, order.Kind);
            partial = to + ".partial";
            Encode(sound, partial, stop);
            Tag(order.Path, partial, $" ({order.Kind})");
            BusyFile.Move(partial, to);
            partial = null;
            var file = new FileInfo(to);
            _made.Add((to, file.Length, file.LastWriteTimeUtc));
            _orders.Add((order, to));
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception e) when (e is SongReadException or InvalidOperationException or TagLib.CorruptFileException or TagLib.UnsupportedFormatException)
        {
            _failed.Add((order.Path, e.Message.TrimEnd('.')));
            return true;
        }
        catch (OutOfMemoryException)
        {
            _failed.Add((order.Path, "there isn't enough memory free"));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            bool full = CdRip.IsFull(e);
            _failed.Add((order.Path, full ? "the drive is full" : e is UnauthorizedAccessException ? "its folder can't be written to"
                : $"the copy couldn't be written ({e.Message.TrimEnd('.')})"));
            return !full;
        }
        finally
        {
            if (partial is not null)
                TakeAway(partial);
        }
    }

    /// <summary>"Song (cleaned).flac" beside the song, or "Song (cleaned 2).flac" when that's taken.</summary>
    internal static string NameFor(string song, string kind)
    {
        string mark = $" ({kind})";
        string name = Path.GetFileNameWithoutExtension(song), folder = Path.GetDirectoryName(song)!;
        if (name.EndsWith(mark, StringComparison.OrdinalIgnoreCase))
            name = name[..^mark.Length];
        string path = Path.Combine(folder, $"{name}{mark}.flac");
        for (int n = 2; File.Exists(path); n++)
            path = Path.Combine(folder, $"{name} ({kind} {n}).flac");
        return path;
    }

    /// <summary>
    /// As 16-bit FLAC at the song's own rate, turned down only if a peak wouldn't fit. Sound that
    /// was 16-bit and wasn't changed (a FLAC or a WAV that's only cut) comes out exactly as it was.
    /// </summary>
    private static void Encode(Recording song, string path, CancellationToken stop)
    {
        const float Full = 32768;
        float low = 0, high = 0;
        foreach (var channel in song.Channels)
            foreach (float sample in channel)
                (low, high) = (Math.Min(low, sample), Math.Max(high, sample));
        float level = low < -1 || high > (Full - 1) / Full ? (Full - 2) / Math.Max(-low, high) : Full;

        using var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 16);
        using var encoder = new SongEncoder(RipFormat.Flac, file, song.Samples, song.Rate, song.Channels.Length);
        // A little noise (dither), so the quietest moments fade out smoothly in 16 bits.
        var noise = new Random(275);
        var bytes = new byte[65_536 * 2 * song.Channels.Length];
        for (int at = 0; at < song.Samples;)
        {
            stop.ThrowIfCancellationRequested();
            int count = Math.Min(65_536, song.Samples - at), to = 0;
            for (int i = at; i < at + count; i++)
            {
                foreach (var channel in song.Channels)
                {
                    double value = channel[i] * level;
                    if (value != Math.Round(value))
                        value += noise.NextSingle() - noise.NextSingle();
                    BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(to), (short)Math.Clamp(Math.Round(value), short.MinValue, short.MaxValue));
                    to += 2;
                }
            }
            encoder.Write(bytes, to);
            at += count;
        }
        encoder.Finish();
    }

    /// <summary>The song's tags as GZJam shows them, and its cover; the title says what it is.</summary>
    private void Tag(string song, string copy, string mark)
    {
        if (_database.FindTrack(song) is not { } track)
            return;
        var tags = SongFields.Usual.Concat(track.Tags.Select(t => SongFields.ForTag(t.Name)))
            .Select(f => (Field: f, Value: SongFields.ValueOf(track, f)))
            .Where(t => !string.IsNullOrEmpty(t.Value))
            .ToDictionary(t => t.Field, t => t.Value, StringComparer.Ordinal);
        if (tags.TryGetValue(SongFields.Title, out string? title) && !title!.EndsWith(mark, StringComparison.OrdinalIgnoreCase))
            tags[SongFields.Title] = title + mark;
        byte[]? cover = Cover(song);
        BusyFile.Retry(() =>
        {
            using var tagged = TagLib.File.Create(copy, RipFormat.Flac.MimeType(), TagLib.ReadStyle.None);
            TagWriter.Apply(tagged, tags);
            if (cover is not null)
                SongCovers.Put(tagged, cover);
            tagged.Save();
            return 0;
        });
    }

    private static byte[]? Cover(string song)
    {
        var (file, _) = SafeTagWrite.Open(song);
        if (file is null)
            return null;
        using (file)
        {
            try
            {
                return SongCovers.Pictures(file).FirstOrDefault()?.Data.Data;
            }
            catch (Exception e) when (e is TagLib.CorruptFileException or NotSupportedException or ArgumentException or InvalidOperationException)
            {
                return null;   // the folder's picture still shows
            }
        }
    }

    /// <summary>Takes the copies away again. The ones it left, and why: changed since they were made, or in use.</summary>
    public IReadOnlyList<(string Path, string Why)> Undo(IProgress<int>? progress = null)
    {
        var left = new List<(string, string)>();
        var gone = new List<string>();
        int done = 0;
        foreach (var (path, size, written) in _made)
        {
            var file = new FileInfo(path);
            if (file.Exists && (file.Length != size || file.LastWriteTimeUtc != written))
                left.Add((path, "it changed since"));
            else if (file.Exists && TakeAway(path) is { } why)
                left.Add((path, why));
            else
                gone.Add(path);
            progress?.Report(++done);
        }
        _library.ForgetSongFiles(gone);
        if (!ReferenceEquals(_library, _database))
            _database.ForgetSongFiles(gone);
        _database.RemoveSongFiles(gone);
        foreach (var (order, copy) in _orders)
        {
            if (gone.Contains(copy))
                order.Undone(_library);
        }
        return left;
    }

    private static string? TakeAway(string path)
    {
        try
        {
            if (File.Exists(path))
                BusyFile.Delete(path);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "it couldn't be taken away";
        }
    }
}
