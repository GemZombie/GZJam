using TagLib;

namespace GZJam.Library;

/// <summary>A file's tags as they were before GZCrate changed them, to put back (Undo).</summary>
public sealed class TagBackup
{
    private byte[]? _head, _tail;
    private string? _onDisk;
    private int _headLength;

    internal TagBackup(string path, byte[] head, byte[] tail, long audioLength, FileVersion before, FileVersion written)
    {
        Path = path;
        _head = head;
        _tail = tail;
        AudioLength = audioLength;
        Before = before;
        Written = written;
    }

    public string Path { get; }

    /// <summary>The file as it was before.</summary>
    public FileVersion Before { get; }

    /// <summary>The file as it was written: it's put back only while it's still like this.</summary>
    public FileVersion Written { get; }

    /// <summary>The bytes kept: the tags before and after the music, with any pictures in them.</summary>
    internal long Size => _head is null ? 0 : _head.Length + _tail!.Length;

    internal long AudioLength { get; }

    /// <summary>The tags before and after the music, from memory or from the file they were moved to.</summary>
    internal (byte[] Head, byte[] Tail) Tags()
    {
        if (_head is not null)
            return (_head, _tail!);
        byte[] bytes = System.IO.File.ReadAllBytes(_onDisk!);
        return (bytes[.._headLength], bytes[_headLength..]);
    }

    /// <summary>Moves the bytes kept out of memory into <paramref name="file"/>, for a job over many songs.</summary>
    internal void MoveTo(string file)
    {
        if (_head is null)
            return;
        using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
        {
            stream.Write(_head);
            stream.Write(_tail);
        }
        _headLength = _head.Length;
        _onDisk = file;
        _head = _tail = null;
    }
}

/// <summary>
/// The backups of a job's files, for its Undo. A job over a whole collection can't keep every
/// file's tags and pictures in memory, so past <see cref="InMemory"/> bytes they go into a
/// folder of GZCrate's among the system's temporary files, which <see cref="Dispose"/> deletes.
/// </summary>
public sealed class TagBackups : IDisposable
{
    /// <summary>Bytes kept in memory before backups go to disk.</summary>
    public const long InMemory = 64L * 1024 * 1024;

    private readonly List<TagBackup> _backups = [];
    private readonly long _inMemory;
    private long _kept;
    private string? _folder;

    public TagBackups() : this(InMemory) { }

    /// <summary>With a smaller budget, for tests.</summary>
    public TagBackups(long inMemory) => _inMemory = inMemory;

    /// <summary>Where every job's folder of backups goes.</summary>
    public static string Root => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "GZCrate", "undo");

    public int Count => _backups.Count;

    public IReadOnlyList<TagBackup> All => _backups;

    /// <summary>Whether any backup is on disk.</summary>
    public bool OnDisk => _folder is not null;

    /// <summary>The folder of the backups on disk (tests look in it).</summary>
    internal string? Folder => _folder;

    /// <summary>Keeps <paramref name="backup"/>: in memory while there's room, else on disk (in memory still if the disk refuses).</summary>
    public void Add(TagBackup backup)
    {
        _backups.Add(backup);
        if (_kept + backup.Size <= _inMemory)
        {
            _kept += backup.Size;
            return;
        }
        try
        {
            _folder ??= Directory.CreateDirectory(System.IO.Path.Combine(Root, $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}")).FullName;
            backup.MoveTo(System.IO.Path.Combine(_folder, $"{_backups.Count}.tags"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _kept += backup.Size;
        }
    }

    /// <summary>Deletes the backups kept on disk: the job can't be undone after this.</summary>
    public void Dispose()
    {
        if (_folder is null)
            return;
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left among the temporary files; CleanUp takes it next time.
        }
        _folder = null;
    }

    /// <summary>Deletes backups left by a GZCrate that didn't close (a crash, a power cut) over a day ago.</summary>
    public static void CleanUp()
    {
        try
        {
            if (!Directory.Exists(Root))
                return;
            foreach (var folder in new DirectoryInfo(Root).EnumerateDirectories())
            {
                if (folder.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1))
                    folder.Delete(recursive: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Temporary files: the system clears them in time.
        }
    }
}

/// <summary>
/// Changing a song's tags with nothing left to chance (GZCrate, #76), for the jobs that rewrite
/// many files at once: the new file is made in memory, its music checked to be the very same
/// bytes, then written in full beside the old one and moved into its place, so a file is never
/// half written and the music never changes. The bytes before and after the music are kept, so
/// Undo puts the old tags back exactly, as long as nothing else changed the file since.
/// </summary>
public static class SafeTagWrite
{
    /// <summary>
    /// Changes <paramref name="path"/>'s tags by <paramref name="change"/>, which changes the file
    /// in memory and says whether it changed anything. The backup to put it back, or why it
    /// couldn't be done ("the file is read-only"); neither when there was nothing to change.
    /// </summary>
    public static (TagBackup? Backup, string? Why) Make(string path, Func<TagLib.File, bool> change)
    {
        try
        {
            if (FileVersion.Of(path) is not { } before)
                return (null, "the file isn't there");
            if (IsReadOnly(path))
                return (null, "the file is read-only");
            byte[] original = BusyFile.ReadAllBytes(path);
            byte[] changed;
            using (var stream = new MemoryStream())
            {
                stream.Write(original);
                stream.Position = 0;
                using (var file = TagLib.File.Create(new InMemory(path, stream)))
                {
                    if (file.Writeable is false || file.PossiblyCorrupt)
                        return (null, "GZCrate can't safely write this file's tags");
                    if (!change(file))
                        return (null, null);
                    // TagLib# gives MP3 and AAC files an old ID3v1 tag to save; one the file hasn't got stays away.
                    if (!file.TagTypesOnDisk.HasFlag(TagTypes.Id3v1))
                        file.RemoveTags(TagTypes.Id3v1);
                    file.Save();
                }
                changed = stream.ToArray();
            }
            changed = TrimFlacPadding(path, changed);
            if (Audio(path, original) is not var (start, end) || end <= start || Audio(path, changed) is not var (newStart, newEnd)
                || !changed.AsSpan(newStart, newEnd - newStart).SequenceEqual(original.AsSpan(start, end - start)))
                return (null, "GZCrate couldn't change its tags without touching the music");
            if (FileVersion.Of(path) != before)
                return (null, "another program changed it meanwhile");
            Replace(path, changed);
            return (new TagBackup(path, original[..start], original[end..], end - start, before, FileVersion.Of(path) ?? before), null);
        }
        catch (Exception e) when (Why(e) is not null)
        {
            return (null, Why(e));
        }
    }

    /// <summary>Puts the file's old tags back, around its music as it is now. Null if it worked; else why not.</summary>
    public static string? Restore(TagBackup backup)
    {
        try
        {
            if (FileVersion.Of(backup.Path) is not { } now)
                return "the file isn't there";
            if (now != backup.Written)
                return "it changed since";
            if (IsReadOnly(backup.Path))
                return "the file is read-only";
            byte[] bytes = BusyFile.ReadAllBytes(backup.Path);
            if (Audio(backup.Path, bytes) is not var (start, end) || end - start != backup.AudioLength)
                return "it changed since";
            byte[] head, tail;
            try
            {
                (head, tail) = backup.Tags();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return "its old tags, kept among the temporary files, are gone";
            }
            Replace(backup.Path, [.. head, .. bytes.AsSpan(start, end - start), .. tail]);
            // The file is as it was byte for byte: its date too, so a job before this one (a
            // recipe's earlier step) still finds it as it left it, and can put it back in turn.
            try
            {
                System.IO.File.SetLastWriteTimeUtc(backup.Path, new DateTime(backup.Before.ModifiedTicks, DateTimeKind.Utc));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
            {
                // Only the date is new; the tags are back.
            }
            return null;
        }
        catch (Exception e) when (Why(e) is not null)
        {
            return Why(e);
        }
    }

    /// <summary>Opens <paramref name="path"/>'s tags to look at, never to save; null and why when it can't.</summary>
    public static (TagLib.File? File, string? Why) Open(string path)
    {
        try
        {
            return (TagLib.File.Create(path, ReadStyle.None), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, System.IO.File.Exists(path) ? "the file can't be read" : "the file isn't there");
        }
        catch (Exception e) when (e is UnsupportedFormatException or CorruptFileException or NotImplementedException or NotSupportedException
                                      or ArgumentException or InvalidOperationException)
        {
            return (null, "its tags can't be read");
        }
    }

    /// <summary>Where the music is in a file's bytes: after the tags at its start, before those at its end.</summary>
    private static (int Start, int End)? Audio(string path, byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var file = TagLib.File.Create(new InMemory(path, stream), ReadStyle.None);
            int start = (int)file.InvariantStartPosition, end = (int)file.InvariantEndPosition;
            // TagLib# counts a FLAC file's own metadata (its tags and pictures) as music: the music starts after it.
            if (file is not TagLib.Flac.File)
                return (start, end);
            return FlacAudioStart(bytes, start) is { } music ? (music, end) : null;
        }
        catch (Exception e) when (e is UnsupportedFormatException or CorruptFileException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// A FLAC file without the empty room TagLib# leaves where its tags got smaller (a 5 MB cover
    /// swapped for a small one leaves 5 MB of nothing): more than 32 KB of it is cut to 8 KB.
    /// </summary>
    private static byte[] TrimFlacPadding(string path, byte[] bytes)
    {
        int marker;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var file = TagLib.File.Create(new InMemory(path, stream), ReadStyle.None);
            if (file is not TagLib.Flac.File)
                return bytes;
            marker = (int)file.InvariantStartPosition;
        }
        catch (Exception e) when (e is UnsupportedFormatException or CorruptFileException or ArgumentException or InvalidOperationException)
        {
            return bytes;
        }
        if (FlacAudioStart(bytes, marker) is not { } music)
            return bytes;
        var blocks = new List<(int Start, int Length)>();
        long padding = 0;
        for (int at = marker + 4; at < music;)
        {
            int length = 4 + (bytes[at + 1] << 16 | bytes[at + 2] << 8 | bytes[at + 3]);
            if ((bytes[at] & 0x7F) == 1)
                padding += length;
            else
                blocks.Add((at, length));
            at += length;
        }
        const int Keep = 8 * 1024;
        if (padding <= 32 * 1024 || blocks.Count == 0)
            return bytes;
        using var trimmed = new MemoryStream(bytes.Length);
        trimmed.Write(bytes, 0, marker + 4);
        foreach (var (start, length) in blocks)
        {
            trimmed.WriteByte((byte)(bytes[start] & 0x7F));   // not the last any more: the padding is
            trimmed.Write(bytes, start + 1, length - 1);
        }
        trimmed.Write([0x81, 0, Keep >> 8 & 0xFF, Keep & 0xFF]);   // a last block, of padding
        trimmed.Write(new byte[Keep]);
        trimmed.Write(bytes, music, bytes.Length - music);
        return trimmed.ToArray();
    }

    /// <summary>Where a FLAC file's music starts: after "fLaC" and its metadata blocks, the last one marked as such.</summary>
    private static int? FlacAudioStart(byte[] bytes, int at)
    {
        if (at + 4 > bytes.Length || bytes[at] != 'f' || bytes[at + 1] != 'L' || bytes[at + 2] != 'a' || bytes[at + 3] != 'C')
            return null;
        at += 4;
        while (at + 4 <= bytes.Length)
        {
            bool last = (bytes[at] & 0x80) != 0;
            at += 4 + (bytes[at + 1] << 16 | bytes[at + 2] << 8 | bytes[at + 3]);
            if (last)
                return at <= bytes.Length ? at : null;
        }
        return null;
    }

    /// <summary>
    /// Puts <paramref name="bytes"/> in <paramref name="path"/>'s place: written in full beside it
    /// first, then moved over it, so the file is whole, old or new, however it ends.
    /// </summary>
    private static void Replace(string path, byte[] bytes)
    {
        string temp = path + ".gzcrate";
        for (int n = 2; System.IO.File.Exists(temp); n++)
            temp = $"{path}.gzcrate{n}";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            if (!OperatingSystem.IsWindows())
                System.IO.File.SetUnixFileMode(temp, System.IO.File.GetUnixFileMode(path));
            BusyFile.Replace(temp, path);
        }
        catch
        {
            try
            {
                System.IO.File.Delete(temp);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A stray copy beside the song does no harm; the song is as it was.
            }
            throw;
        }
    }

    private static bool IsReadOnly(string path) =>
        System.IO.File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly)
        || (!OperatingSystem.IsWindows() && !System.IO.File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserWrite));

    /// <summary>Why it failed, as the DJ reads it; null for a failure nobody expects (thrown on).</summary>
    private static string? Why(Exception e) => e switch
    {
        UnauthorizedAccessException => "it couldn't be replaced (another program may have it open, or its folder can't be written to)",
        IOException => "the file couldn't be written (another program may have it open, or its drive can't be written to)",
        UnsupportedFormatException or CorruptFileException or NotImplementedException or NotSupportedException
            or ArgumentException or InvalidOperationException => "GZCrate can't write this kind of file's tags",
        _ => null,
    };

    /// <summary>A file's bytes in memory, for TagLib# to read and save into.</summary>
    private sealed class InMemory(string name, Stream stream) : TagLib.File.IFileAbstraction
    {
        public string Name => name;
        public Stream ReadStream => stream;
        public Stream WriteStream => stream;
        public void CloseStream(Stream stream) { }
    }
}
