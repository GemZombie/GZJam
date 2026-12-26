using GZJam.Library;

namespace GZCrate.App;

/// <summary>A song on the CD to rip: its track, the tags its file gets, and where it goes (null and why when it can't).</summary>
internal sealed record RipStep(CdTrack Track, IReadOnlyDictionary<string, string?> Tags, string? To, string? Why)
{
    /// <summary>A file is there by that name already: it's left alone, and the song isn't ripped again.</summary>
    public bool IsThere { get; init; }

    public bool Rips => To is not null && !IsThere;
}

/// <summary>What the album's files get beside the songs' own tags.</summary>
internal sealed record RipAlbum(byte[]? Cover = null, int Disc = 0, int Discs = 0);

/// <summary>How far a rip got: the track it's on, and how much of it is done (1: all, and saved).</summary>
internal sealed record RipProgress(int Track, double Done);

/// <summary>
/// Rips songs from a CD, or a recording's (#523), into a folder (#41). Each is read, encoded and tagged under a name ending in
/// <c>.partial</c>, and takes its own name only when it's whole, so stopping, or a drive unplugged,
/// never leaves half a song. A file that's there is never written over.
/// </summary>
internal sealed class CdRip
{
    /// <summary>More of a song unreadable than this, and it isn't kept.</summary>
    private const double MostUnreadable = 0.1;

    private readonly List<string> _done = [];
    private int _rate = 44100;
    private readonly List<(int Track, string Why)> _failed = [], _troubled = [];

    /// <summary>The songs' files, in the order they were made.</summary>
    public IReadOnlyList<string> Done => _done;

    /// <summary>The tracks that couldn't be ripped, and why.</summary>
    public IReadOnlyList<(int Track, string Why)> Failed => _failed;

    /// <summary>The tracks ripped that the drive had trouble reading, and how much: worth a listen.</summary>
    public IReadOnlyList<(int Track, string Why)> Troubled => _troubled;

    /// <summary>Stopped before the last song (Stop, or GZJam opening).</summary>
    public bool Stopped { get; private set; }

    /// <summary>Why the rest weren't tried: "the CD was taken out", "the drive is full". Null: they were.</summary>
    public string? GaveUp { get; private set; }

    private static StringComparer PathComparer => OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// Where each song goes: <paramref name="folder"/> and the pattern. Two songs of one name get
    /// " (2)"; one whose file is there already stays off. Looks at the drive.
    /// </summary>
    public static IReadOnlyList<RipStep> Plan(IReadOnlyList<(CdTrack Track, IReadOnlyDictionary<string, string?> Tags)> songs,
        string folder, string pattern, RipFormat format)
    {
        var steps = new List<RipStep>();
        var taken = new HashSet<string>(PathComparer);
        foreach (var (track, tags) in songs)
        {
            string placeholder = Path.Combine(folder, "song" + format.Extension());
            var row = new SongRow(new Track { Path = placeholder, Folder = "", FileName = Path.GetFileName(placeholder) });
            foreach (var (field, value) in tags)
                row.Set(field, value);
            var (to, why) = FileNamePattern.PathFor(pattern, row, folder);
            if (to is not null)
            {
                string name = Path.Combine(Path.GetDirectoryName(to)!, Path.GetFileNameWithoutExtension(to));
                for (int n = 2; !taken.Add(to); n++)
                    to = $"{name} ({n}){format.Extension()}";
            }
            steps.Add(new RipStep(track, tags, to, why) { IsThere = to is not null && File.Exists(to) });
        }
        return steps;
    }

    /// <summary>
    /// Rips each step that can be. Run on a thread of its own, below normal priority: reading and
    /// encoding take minutes.
    /// </summary>
    public static CdRip Run(ICdDrive drive, CdContents contents, IReadOnlyList<RipStep> steps, RipFormat format, RipAlbum album,
        IProgress<RipProgress>? progress = null, IProgress<int>? songsDone = null, CancellationToken stop = default)
    {
        var rip = new CdRip();
        var rips = steps.Where(s => s.Rips).ToList();
        try
        {
            if (drive.Read() is not { } now)
                rip.GaveUp = "the CD isn't in the drive";
            else if (now.DiscId != contents.DiscId)
                rip.GaveUp = "another CD is in the drive now";
            else
                rip.GaveUp = NoRoom(rips, format, contents.Rate);
            rip._rate = contents.Rate;
            foreach (var step in rips)
            {
                if (rip.GaveUp is not null)
                    break;
                if (stop.IsCancellationRequested)
                {
                    rip.Stopped = true;
                    break;
                }
                rip.One(drive, step, format, album, progress, stop);
                songsDone?.Report(rip._done.Count + rip._failed.Count);
                if (rip.Stopped)
                    break;
            }
        }
        finally
        {
            drive.Release();
        }
        return rip;
    }

    private void One(ICdDrive drive, RipStep step, RipFormat format, RipAlbum album, IProgress<RipProgress>? progress, CancellationToken stop)
    {
        string to = step.To!, folder = Path.GetDirectoryName(to)!, partial = to + ".partial";
        int track = step.Track.Number;
        var made = new List<string>();   // folders made for it, the innermost last
        bool whole = false;
        try
        {
            for (string? up = folder; up is not null && !Directory.Exists(up); up = Path.GetDirectoryName(up))
                made.Insert(0, up);
            Directory.CreateDirectory(folder);
            var (unreadable, doubtful) = Encode(drive, step.Track, _rate, partial, format, progress, stop);
            if (unreadable > step.Track.Frames * MostUnreadable)
            {
                _failed.Add((track, $"{Seconds(unreadable)} of it can't be read: the CD is too scratched, or needs a clean"));
                return;
            }
            Tag(partial, format, step.Tags, album);
            BusyFile.Move(partial, to);   // never over a file: one there since stops it
            whole = true;
            _done.Add(to);
            if (unreadable > 0)
                _troubled.Add((track, $"{Seconds(unreadable)} couldn't be read, and is silent"));
            else if (doubtful > 0)
                _troubled.Add((track, $"{Seconds(doubtful)} was hard to read"));
            if (made.Count > 0)
                SaveFolderPicture(folder, album.Cover);
            progress?.Report(new RipProgress(track, 1));
        }
        catch (OperationCanceledException)
        {
            Stopped = true;
        }
        catch (CdReadException e)
        {
            _failed.Add((track, e.Message));
            if (drive.Read() is null)
                GaveUp = "the CD was taken out";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The next song would have nowhere to go either, and takes minutes to find out.
            GaveUp = e is UnauthorizedAccessException ? "the folder can't be written to"
                : File.Exists(to) ? $"{Path.GetFileName(to)} is there now"
                : IsFull(e) ? "the drive is full" : $"the file couldn't be written ({e.Message.TrimEnd('.')})";
            _failed.Add((track, GaveUp));
        }
        catch (Exception e) when (e is InvalidOperationException or TagLib.CorruptFileException or TagLib.UnsupportedFormatException)
        {
            GaveUp = e.Message.TrimEnd('.');
            _failed.Add((track, GaveUp));
        }
        finally
        {
            if (!whole)
                CleanUp(partial, made);
        }
    }

    private static (int Unreadable, int Doubtful) Encode(ICdDrive drive, CdTrack track, int rate, string partial, RipFormat format,
        IProgress<RipProgress>? progress, CancellationToken stop)
    {
        using var reader = drive.Open(track);
        using var file = new FileStream(partial, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 16);
        int samples = rate / CdTrack.FramesPerSecond, frame = samples * 4;   // in a frame, 16-bit stereo
        using var encoder = new SongEncoder(format, file, (long)track.Frames * samples, rate);
        var sound = new byte[frame * 32];
        long bytes = 0, all = (long)track.Frames * frame, next = 0;
        progress?.Report(new RipProgress(track.Number, 0));
        for (int read; (read = reader.Read(sound, stop)) > 0;)
        {
            encoder.Write(sound, read);
            bytes += read;
            if (Environment.TickCount64 >= next)
            {
                next = Environment.TickCount64 + 200;
                progress?.Report(new RipProgress(track.Number, Math.Min(0.99, (double)bytes / all)));
            }
        }
        if (bytes != all)
            throw new CdReadException("the drive stopped before its end");
        encoder.Finish();
        return (reader.Unreadable, reader.Doubtful);
    }

    private static void Tag(string partial, RipFormat format, IReadOnlyDictionary<string, string?> tags, RipAlbum album)
    {
        // An antivirus may be looking at the new file.
        BusyFile.Retry(() =>
        {
            using var file = TagLib.File.Create(partial, format.MimeType(), TagLib.ReadStyle.None);
            if (format != RipFormat.Flac)
            {
                file.RemoveTags(TagLib.TagTypes.Id3v1);
                ((TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2, create: true)).Version = 3;   // read by everything
            }
            TagWriter.Apply(file, tags);
            if (album.Discs > 1)
            {
                file.Tag.Disc = (uint)album.Disc;
                file.Tag.DiscCount = (uint)album.Discs;
            }
            if (album.Cover is { } cover)
                SongCovers.Put(file, cover);
            file.Save();
            return 0;
        });
    }

    /// <summary>The cover beside the songs too, in a folder made for this album: never in one that holds other songs.</summary>
    private static void SaveFolderPicture(string folder, byte[]? cover)
    {
        if (cover is null)
            return;
        try
        {
            using var file = new FileStream(Path.Combine(folder, AlbumCover.NewName(null, cover)), FileMode.CreateNew, FileAccess.Write);
            file.Write(cover);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Every song has it in it all the same.
        }
    }

    /// <summary>Takes away the half-made file, and the folders made for it if nothing's in them.</summary>
    private static void CleanUp(string partial, List<string> made)
    {
        try
        {
            if (File.Exists(partial))
                BusyFile.Delete(partial);
            foreach (string folder in Enumerable.Reverse(made))
            {
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                    Directory.Delete(folder);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string? NoRoom(IReadOnlyList<RipStep> rips, RipFormat format, int rate)
    {
        if (rips.Count == 0)
            return null;
        try
        {
            string? there = Path.GetDirectoryName(rips[0].To);
            while (there is not null && !Directory.Exists(there))
                there = Path.GetDirectoryName(there);
            if (there is null)
                return "the folder isn't there";
            long needed = (long)(rips.Sum(r => r.Track.Length.TotalSeconds) * format.BytesPerSecond(rate));
            long free = new DriveInfo(there).AvailableFreeSpace;
            return free < needed ? $"there may not be room for it: it can take {CoverImages.Bytes(needed)}, and the drive has {CoverImages.Bytes(free)} free" : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;   // a network folder that can't say: the writing will
        }
    }

    // ERROR_DISK_FULL and ERROR_HANDLE_DISK_FULL on Windows, ENOSPC elsewhere.
    internal static bool IsFull(Exception e) => (e.HResult & 0xFFFF) is 0x70 or 0x27 || (!OperatingSystem.IsWindows() && e.HResult == 28);

    /// <summary>"1 moment" under a tenth of a second, then "0.4 seconds".</summary>
    private static string Seconds(int frames)
    {
        double seconds = (double)frames / CdTrack.FramesPerSecond;
        return seconds < 0.1 ? "a moment" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{seconds:0.0} seconds");
    }
}
