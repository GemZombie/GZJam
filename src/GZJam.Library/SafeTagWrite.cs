using TagLib;

namespace GZJam.Library;

/// <summary>A file's tags as they were before GZCrate changed them, to put back (Undo).</summary>
public sealed class TagBackup
{
    internal TagBackup(string path, byte[] head, byte[] tail, long audioLength, FileVersion before, FileVersion written)
    {
        Path = path;
        Head = head;
        Tail = tail;
        AudioLength = audioLength;
        Before = before;
        Written = written;
    }

    public string Path { get; }

    /// <summary>The file as it was before.</summary>
    public FileVersion Before { get; }

    /// <summary>The file as it was written: it's put back only while it's still like this.</summary>
    public FileVersion Written { get; }

    internal byte[] Head { get; }
    internal byte[] Tail { get; }
    internal long AudioLength { get; }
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
            Replace(backup.Path, [.. backup.Head, .. bytes.AsSpan(start, end - start), .. backup.Tail]);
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
