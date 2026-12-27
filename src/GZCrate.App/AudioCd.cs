using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace GZCrate.App;

/// <summary>
/// A track on a CD: its number, where it starts and how long it is, in frames (75 a second, 2,352
/// bytes of sound each). A data track (an "enhanced" CD's videos) is counted, never ripped.
/// </summary>
internal sealed record CdTrack(int Number, int Start, int Frames, bool IsAudio)
{
    public const int FramesPerSecond = 75;
    public const int BytesPerFrame = 2352;

    /// <summary>How long a recording's song fades in and out (#526); a CD's never does.</summary>
    public int FadeIn { get; init; }

    public int FadeOut { get; init; }

    public TimeSpan Length => TimeSpan.FromSeconds((double)Frames / FramesPerSecond);
}

/// <summary>The names some CDs carry on them (CD-Text): the album's, and the songs' by track number.</summary>
internal sealed record CdText(string? Album, string? Artist, IReadOnlyDictionary<int, string> Titles, IReadOnlyDictionary<int, string> Artists)
{
    /// <summary>From "TITLE0=…", "PERFORMER3=…" lines (0 is the album); null when they name nothing.</summary>
    public static CdText? Of(IEnumerable<string> lines)
    {
        var titles = new Dictionary<int, string>();
        var artists = new Dictionary<int, string>();
        foreach (string line in lines)
        {
            int equals = line.IndexOf('=');
            if (equals < 0 || line[(equals + 1)..].Trim() is not { Length: > 0 } value)
                continue;
            string name = line[..equals];
            var into = name.StartsWith("TITLE", StringComparison.Ordinal) ? titles : name.StartsWith("PERFORMER", StringComparison.Ordinal) ? artists : null;
            if (into is not null && int.TryParse(name.AsSpan(into == titles ? 5 : 9), NumberStyles.None, CultureInfo.InvariantCulture, out int track))
                into[track] = value;
        }
        if (titles.Count == 0 && artists.Count == 0)
            return null;
        titles.Remove(0, out string? album);
        artists.Remove(0, out string? artist);
        return new CdText(album, artist, titles, artists);
    }

    private const int PackBytes = 18, PackText = 12;

    /// <summary>
    /// From CD-Text as a drive gives it: a size, then packs of 18 bytes. Each has what it is (0x80
    /// titles, 0x81 artists), the track its first letter belongs to, its number, its language with how
    /// many of that name's letters came before, then 12 bytes of text. The names run on from pack to
    /// pack, a zero after each. Only the first language, and not one written in two bytes a letter
    /// (Japanese, say). Null when it names nothing.
    /// </summary>
    public static CdText? OfPacks(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4)
            return null;
        data = data[4..Math.Clamp(2 + BinaryPrimitives.ReadUInt16BigEndian(data), 4, data.Length)];
        var lines = new List<string>();
        foreach (var (kind, name) in new[] { ((byte)0x80, "TITLE"), ((byte)0x81, "PERFORMER") })
        {
            var text = new List<byte>();
            string before = "";
            int track = -1;
            bool cut = false;
            for (int at = 0; at + PackBytes <= data.Length; at += PackBytes)
            {
                var pack = data.Slice(at, PackBytes);
                if (pack[0] != kind || (pack[3] & 0xF0) != 0)
                    continue;
                if (pack[1] != track)
                {
                    text.Clear();   // the first, or some went missing before it, maybe with the start of a name
                    track = pack[1];
                    cut = (pack[3] & 0x0F) != 0;
                }
                foreach (byte letter in pack.Slice(4, PackText))
                {
                    if (letter != 0)
                    {
                        text.Add(letter);
                        continue;
                    }
                    string value = BassCdDrive.TextOf(CollectionsMarshal.AsSpan(text));
                    before = value == "\t" ? before : value;   // a tab: the same as the track before
                    if (!cut)
                        lines.Add(string.Create(CultureInfo.InvariantCulture, $"{name}{track}={before}"));
                    cut = false;
                    text.Clear();
                    track++;
                }
            }
        }
        return Of(lines);
    }

    /// <summary>These names, with <paramref name="other"/>'s where they have none.</summary>
    public CdText Or(CdText? other) => other is null ? this
        : new CdText(Album ?? other.Album, Artist ?? other.Artist, Both(Titles, other.Titles), Both(Artists, other.Artists));

    private static Dictionary<int, string> Both(IReadOnlyDictionary<int, string> first, IReadOnlyDictionary<int, string> second)
    {
        var both = new Dictionary<int, string>(second);
        foreach (var (track, name) in first)
            both[track] = name;
        return both;
    }
}

/// <summary>What's on the CD in a drive: its tracks, where the last one ends, and its CD-Text if it has any.</summary>
internal sealed record CdContents(IReadOnlyList<CdTrack> Tracks, CdText? Text = null)
{
    /// <summary>
    /// The room between the last song and the data after it on an enhanced CD, in frames: the end
    /// of the music part and the start of the data part, silence that's on no track.
    /// </summary>
    private const int BetweenSessions = 11400;

    /// <summary>The tracks from where each starts, and where the disc ends (frames from the first track's start).</summary>
    public static CdContents Of(IReadOnlyList<(int Number, int Start, bool IsAudio)> starts, int end, CdText? text = null)
    {
        var tracks = new List<CdTrack>();
        for (int i = 0; i < starts.Count; i++)
        {
            var (number, start, isAudio) = starts[i];
            bool last = i == starts.Count - 1;
            int next = last ? end : starts[i + 1].Start;
            if (isAudio && !last && starts.Skip(i + 1).All(s => !s.IsAudio) && next - BetweenSessions > start)
                next -= BetweenSessions;
            tracks.Add(new CdTrack(number, start, Math.Max(0, next - start), isAudio));
        }
        return new CdContents(tracks, text);
    }

    /// <summary>Samples a second: a CD's, unless it's a recording (#523).</summary>
    public int Rate { get; init; } = 44100;

    /// <summary>The tracks with music on them.</summary>
    public IReadOnlyList<CdTrack> Songs { get; } = Tracks.Where(t => t.IsAudio && t.Frames > 0).ToList();

    public TimeSpan Length => TimeSpan.FromSeconds(Songs.Sum(t => t.Length.TotalSeconds));

    // MusicBrainz counts from two seconds (150 frames) before the first track, as the disc itself does.
    private const int LeadIn = 150;

    private int End => Songs.Count == 0 ? 0 : Songs[^1].Start + Songs[^1].Frames + LeadIn;

    /// <summary>
    /// The disc's MusicBrainz ID: made from where its songs start, so every copy of a pressing has
    /// the same one (https://musicbrainz.org/doc/Disc_ID_Calculation).
    /// </summary>
    public string DiscId
    {
        get
        {
            if (Songs.Count == 0)
                return "";
            var text = new StringBuilder();
            text.Append(CultureInfo.InvariantCulture, $"{Songs[0].Number:X2}{Songs[^1].Number:X2}{End:X8}");
            for (int number = 1; number <= 99; number++)
                text.Append(CultureInfo.InvariantCulture, $"{(Songs.FirstOrDefault(t => t.Number == number) is { } track ? track.Start + LeadIn : 0):X8}");
            return Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(text.ToString())))
                .Replace('+', '.').Replace('/', '_').Replace('=', '-');
        }
    }

    /// <summary>Where its songs start, as MusicBrainz takes it to find discs much like this one: "1+13+278653+150+17068…".</summary>
    public string Toc => string.Join('+', new[] { Songs[0].Number, Songs[^1].Number, End }.Concat(Songs.Select(t => t.Start + LeadIn))
        .Select(n => n.ToString(CultureInfo.InvariantCulture)));
}

/// <summary>The CD drives on this computer. Asked off the window's thread: a drive can take seconds to answer.</summary>
internal interface ICdDrives
{
    /// <summary>The drives there now (a USB one comes and goes).</summary>
    IReadOnlyList<ICdDrive> Find();
}

/// <summary>A CD drive: what's in it, and its songs' sound.</summary>
internal interface ICdDrive
{
    /// <summary>"Audio CD (D:)", as the window lists it.</summary>
    string Name { get; }

    /// <summary>The audio CD in it; null with none (or a disc with no music).</summary>
    CdContents? Read();

    /// <summary>
    /// Opens a track to read. Throws <see cref="CdReadException"/> when it can't be.
    /// </summary>
    ICdTrackReader Open(CdTrack track);

    /// <summary>Lets go of the drive, for other programs, until it's next asked.</summary>
    void Release();

    void Eject();
}

/// <summary>A track's sound, read from the start: 16-bit stereo at the disc's rate, a whole number of frames at a time.</summary>
internal interface ICdTrackReader : IDisposable
{
    /// <summary>Fills <paramref name="buffer"/> as far as it can; 0 at the track's end. Throws <see cref="CdReadException"/>.</summary>
    int Read(byte[] buffer, CancellationToken stop);

    /// <summary>Frames the drive couldn't read at all: silence stands in for them.</summary>
    int Unreadable { get; }

    /// <summary>Frames the drive read but wasn't sure of (a scratch it filled in), where it can tell.</summary>
    int Doubtful { get; }
}

/// <summary>The CD can't be read on: taken out, or the drive gave up. Says why, for the DJ.</summary>
internal sealed class CdReadException(string why) : Exception(why);

internal static class CdDrives
{
    /// <summary>How this system reads CDs: BASSCD on Windows and Linux, the disc as macOS shows it on a Mac.</summary>
    public static ICdDrives ForThisComputer() => OperatingSystem.IsMacOS() ? new MacCdDrives("/Volumes") : new BassCdDrives();
}
