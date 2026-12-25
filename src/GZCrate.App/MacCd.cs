using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace GZCrate.App;

/// <summary>
/// Audio CDs on a Mac. BASSCD has no Mac version, and needs none: macOS shows an audio CD as a disk
/// in <c>/Volumes</c> with each track as an AIFF file, and the disc's contents in <c>.TOC.plist</c>.
/// </summary>
internal sealed class MacCdDrives(string volumes) : ICdDrives
{
    private readonly MacCdText _text = new();

    public IReadOnlyList<ICdDrive> Find()
    {
        try
        {
            return Directory.EnumerateDirectories(volumes)
                .Where(v => File.Exists(Path.Combine(v, MacCdDrive.TocFile)))
                .Select(v => new MacCdDrive(v, _text)).ToList<ICdDrive>();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}

internal sealed class MacCdDrive(string volume, MacCdText text) : ICdDrive
{
    public const string TocFile = ".TOC.plist";

    public string Name => "Audio CD";

    public CdContents? Read()
    {
        try
        {
            using var stream = File.OpenRead(Path.Combine(volume, TocFile));
            using var xml = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            // The names on the disc itself first: macOS shows them without the artists, and changes some letters.
            var names = NamesOf(Path.GetFileName(volume), Files().Select(f => (f.Key, Path.GetFileNameWithoutExtension(f.Value))));
            return ContentsOf(XDocument.Load(xml)) is { } contents
                ? contents with { Text = text.Of(volume, contents.Toc)?.Or(names) ?? names } : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException or FormatException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>The disc's contents from macOS's property list: its sessions, each with its tracks.</summary>
    internal static CdContents? ContentsOf(XDocument plist)
    {
        if (plist.Root?.Element("dict") is not { } root || Value(root, "Sessions") is not { } sessions)
            return null;
        var starts = new List<(int Number, int Start, bool IsAudio)>();
        int end = 0;
        foreach (var session in sessions.Elements("dict"))
        {
            end = Math.Max(end, Number(session, "Leadout Block"));
            foreach (var track in Value(session, "Track Array")?.Elements("dict") ?? [])
            {
                if (Number(track, "Point") is >= 1 and <= 99 and var number)
                    starts.Add((number, Number(track, "Start Block"), Value(track, "Data")?.Name.LocalName != "true"));
            }
        }
        if (starts.Count == 0)
            return null;
        starts.Sort((a, b) => a.Start.CompareTo(b.Start));
        // Counted from two seconds before the first track; GZCrate counts from the first track, as BASSCD does.
        int from = starts[0].Start >= 150 ? 150 : 0;
        var contents = CdContents.Of(starts.Select(s => (s.Number, s.Start - from, s.IsAudio)).ToList(), end - from);
        return contents.Songs.Count > 0 ? contents : null;
    }

    /// <summary>
    /// The names macOS gave the disc and its tracks, where it knew them ("3 Caldonia.aiff"): not the
    /// stand-ins it gives the rest ("Audio CD", "3 Audio Track.aiff").
    /// </summary>
    internal static CdText? NamesOf(string disc, IEnumerable<(int Number, string FileName)> tracks)
    {
        var titles = new Dictionary<int, string>();
        foreach (var (number, name) in tracks)
        {
            string title = name[name.TakeWhile(char.IsAsciiDigit).Count()..].Trim();
            if (title.Length > 0 && !title.StartsWith("Audio Track", StringComparison.OrdinalIgnoreCase) && !title.StartsWith("Track ", StringComparison.OrdinalIgnoreCase))
                titles[number] = title;
        }
        return titles.Count == 0 ? null
            : new CdText(disc.StartsWith("Audio CD", StringComparison.OrdinalIgnoreCase) ? null : disc, null, titles, new Dictionary<int, string>());
    }

    private static XElement? Value(XElement dict, string key) =>
        dict.Elements("key").FirstOrDefault(k => k.Value == key)?.ElementsAfterSelf().FirstOrDefault();

    private static int Number(XElement dict, string key) =>
        Value(dict, key) is { } value ? int.Parse(value.Value, NumberStyles.Integer, CultureInfo.InvariantCulture) : 0;

    /// <summary>The disc's AIFF files by track number, which each name starts with.</summary>
    private Dictionary<int, string> Files()
    {
        var files = new Dictionary<int, string>();
        foreach (string file in Directory.EnumerateFiles(volume))
        {
            string name = Path.GetFileName(file);
            if (Path.GetExtension(name).ToLowerInvariant() is ".aiff" or ".aif" or ".aifc" && !name.StartsWith('.')
                && int.TryParse(name.AsSpan(0, name.TakeWhile(char.IsAsciiDigit).Count()), NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                files[number] = file;
        }
        return files;
    }

    public ICdTrackReader Open(CdTrack track)
    {
        try
        {
            if (!Files().TryGetValue(track.Number, out string? file))
                throw new CdReadException("the track isn't on the CD as macOS shows it");
            return new AiffReader(File.OpenRead(file), track.Frames);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new CdReadException(Directory.Exists(volume) ? "the drive can't read it" : "the CD was taken out");
        }
    }

    public void Release() { }

    public void Eject()
    {
        try
        {
            using var eject = Process.Start(new ProcessStartInfo("/usr/sbin/diskutil", ["eject", volume]) { RedirectStandardOutput = true, RedirectStandardError = true });
            eject?.WaitForExit(20_000);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            // It stays in: the DJ can take it out in Finder.
        }
    }
}

/// <summary>The sound in an AIFF file of CD audio, in either byte order (macOS has used both).</summary>
internal sealed class AiffReader : ICdTrackReader
{
    private readonly Stream _file;
    private readonly bool _bigEndian;
    private long _left;

    /// <summary>Takes <paramref name="file"/>, and closes it. Throws <see cref="CdReadException"/> if it isn't CD audio.</summary>
    public AiffReader(Stream file, int frames)
    {
        _file = file;
        try
        {
            _bigEndian = FindSound(out long bytes);
            _left = Math.Min(bytes / CdTrack.BytesPerFrame, frames);
            if (_left < frames)
                throw new CdReadException("the track is shorter than the CD says");
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public int Unreadable => 0;

    public int Doubtful => 0;

    /// <summary>Goes to where the sound starts. Whether its samples have their high byte first.</summary>
    private bool FindSound(out long bytes)
    {
        Span<byte> head = stackalloc byte[26];
        try
        {
            _file.ReadExactly(head[..12]);
            if (!head[..4].SequenceEqual("FORM"u8) || !(head[8..12].SequenceEqual("AIFF"u8) || head[8..12].SequenceEqual("AIFC"u8)))
                throw new CdReadException("the track isn't in a form GZCrate knows");
            bool packed = head[8..12].SequenceEqual("AIFC"u8), bigEndian = true, known = false;
            while (true)
            {
                _file.ReadExactly(head[..8]);
                long size = BinaryPrimitives.ReadUInt32BigEndian(head[4..8]);
                long next = _file.Position + size + (size & 1);
                if (head[..4].SequenceEqual("COMM"u8))
                {
                    int have = (int)Math.Min(size, 22);
                    _file.ReadExactly(head[..have]);
                    if (BinaryPrimitives.ReadInt16BigEndian(head) != 2 || BinaryPrimitives.ReadInt16BigEndian(head[6..]) != 16)
                        throw new CdReadException("the track isn't CD audio");
                    if (packed && have == 22)
                    {
                        if (head[18..22].SequenceEqual("sowt"u8))
                            bigEndian = false;
                        else if (!head[18..22].SequenceEqual("NONE"u8) && !head[18..22].SequenceEqual("twos"u8))
                            throw new CdReadException("the track isn't in a form GZCrate knows");
                    }
                    known = true;
                }
                else if (head[..4].SequenceEqual("SSND"u8))
                {
                    if (!known)
                        throw new CdReadException("the track isn't in a form GZCrate knows");
                    _file.ReadExactly(head[..8]);
                    long offset = BinaryPrimitives.ReadUInt32BigEndian(head);
                    _file.Position += offset;
                    bytes = size - 8 - offset;
                    return bigEndian;
                }
                _file.Position = next;
            }
        }
        catch (EndOfStreamException)
        {
            throw new CdReadException("the track has no sound");
        }
    }

    public int Read(byte[] buffer, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        int want = (int)Math.Min(_left, buffer.Length / CdTrack.BytesPerFrame) * CdTrack.BytesPerFrame;
        if (want == 0)
            return 0;
        try
        {
            _file.ReadExactly(buffer, 0, want);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new CdReadException("the drive couldn't read it all");   // macOS has tried again itself
        }
        if (_bigEndian)
        {
            for (int i = 0; i < want; i += 2)
                (buffer[i], buffer[i + 1]) = (buffer[i + 1], buffer[i]);
        }
        _left -= want / CdTrack.BytesPerFrame;
        return want;
    }

    public void Dispose() => _file.Dispose();
}
