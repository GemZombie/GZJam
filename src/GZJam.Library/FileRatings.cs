using System.Collections.Concurrent;
using System.Globalization;

namespace GZJam.Library;

/// <summary>
/// Star ratings that other players keep in the song files themselves (MediaMonkey, foobar2000,
/// Windows Media Player and others), brought over as a one-time import rather than on every
/// scan: a rating set in GZJam always stands, and only unrated songs are filled in. Planned first
/// (reading the files takes a while in a big library), then applied. The files are only read.
/// <list type="bullet">
/// <item>MP3 (and WAV / AIFF with an ID3 tag): the <c>POPM</c> frame, 0-255, or a
/// <c>TXXX:RATING</c> / <c>TXXX:FMPS_Rating</c> frame.</item>
/// <item>FLAC, Ogg Vorbis and Opus: a <c>RATING</c> or <c>FMPS_RATING</c> comment.</item>
/// <item>WMA: <c>WM/SharedUserRating</c>, as Windows Media Player and MediaMonkey write it.</item>
/// <item>AAC / Apple Lossless: iTunes keeps ratings in its own library, not the file: nothing to read.</item>
/// </list>
/// Mapped as the Mixxx import does (<see cref="RatingFromStars"/>).
/// </summary>
public sealed class FileRatings
{
    private static readonly HashSet<string> Readable = new(StringComparer.OrdinalIgnoreCase)
        { ".mp3", ".flac", ".ogg", ".oga", ".opus", ".wav", ".aif", ".aiff", ".wma" };

    private readonly List<(string Path, Rating Rating)> _ratings = [];

    private FileRatings()
    {
    }

    /// <summary>Unrated songs whose files were read.</summary>
    public int SongsRead { get; private init; }

    /// <summary>Of those, songs given 4 or 5 stars: they become ♥.</summary>
    public int Loved => _ratings.Count(r => r.Rating == Rating.Loved);

    /// <summary>Songs given 1 or 2 stars: they get a broken heart.</summary>
    public int Rejected => _ratings.Count(r => r.Rating == Rating.Rejected);

    /// <summary>Songs given 3 stars, which stay unrated.</summary>
    public int ThreeStars { get; private init; }

    public int Count => _ratings.Count;

    /// <summary>The Mixxx import's mapping: 4-5 stars ♥, 1-2 a broken heart, 3 (or none) unrated.</summary>
    public static Rating RatingFromStars(int stars) => stars switch { >= 4 => Rating.Loved, 1 or 2 => Rating.Rejected, _ => Rating.Unrated };

    /// <summary>
    /// Reads the files of GZJam's unrated songs. <paramref name="progress"/> hears (songs read,
    /// songs to read) now and then.
    /// </summary>
    public static FileRatings Plan(LibraryDatabase gz, IProgress<(int Done, int Total)>? progress = null, CancellationToken cancel = default)
    {
        var songs = gz.Search(null)
            .Where(t => t.Rating == Rating.Unrated && Readable.Contains(Path.GetExtension(t.Path)))
            .Select(t => t.Path)
            .ToList();
        var found = new ConcurrentBag<(string, int)>();
        int done = 0;
        progress?.Report((0, songs.Count));
        // A few at once: most of the time goes on waiting for the disk.
        Parallel.ForEach(songs, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancel }, path =>
        {
            if (Read(path) is { } stars)
                found.Add((path, stars));
            int n = Interlocked.Increment(ref done);
            if (n % 250 == 0 || n == songs.Count)
                progress?.Report((n, songs.Count));
        });

        var plan = new FileRatings
        {
            SongsRead = songs.Count,
            ThreeStars = found.Count(f => f.Item2 == 3),
        };
        foreach (var (path, stars) in found.OrderBy(f => f.Item1, StringComparer.Ordinal))
        {
            if (RatingFromStars(stars) is var rating and not Rating.Unrated)
                plan._ratings.Add((path, rating));
        }
        return plan;
    }

    /// <summary>Gives the songs their hearts. Returns how many; one rated in GZJam since the plan keeps its rating.</summary>
    public int Apply(LibraryDatabase gz)
    {
        var still = _ratings.Where(r => gz.GetMarks(r.Path).Rating == Rating.Unrated).ToList();
        foreach (var group in still.GroupBy(r => r.Rating))
            gz.SetRating(group.Select(r => r.Path), group.Key);
        return still.Count;
    }

    /// <summary>The stars (1-5) a file's tags give it, or null for none (or unreadable).</summary>
    public static int? Read(string path)
    {
        try
        {
            using var file = TagLib.File.Create(path, TagLib.ReadStyle.None);
            return Stars(file);
        }
        catch (Exception ex) when (ex is TagLib.CorruptFileException or TagLib.UnsupportedFormatException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Whether a file of this kind keeps a rating GZJam reads and writes (not M4A: iTunes keeps those in its own library).</summary>
    public static bool CanHold(string path) => Readable.Contains(Path.GetExtension(path));

    /// <summary>The stars (1-5) an open file's tags give it, or null for none.</summary>
    public static int? Stars(TagLib.File file)
    {
        if (file.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3)
        {
            foreach (var popm in id3.GetFrames<TagLib.Id3v2.PopularimeterFrame>())
            {
                if (StarsFromPopm(popm.Rating) is { } stars)
                    return stars;
            }
            foreach (var txxx in id3.GetFrames<TagLib.Id3v2.UserTextInformationFrame>())
            {
                if (StarsFromText(txxx.Description, txxx.Text.FirstOrDefault()) is { } stars)
                    return stars;
            }
        }
        if (file.GetTag(TagLib.TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
        {
            foreach (string field in new[] { "RATING", "FMPS_RATING" })
            {
                if (StarsFromText(field, xiph.GetFirstField(field)) is { } stars)
                    return stars;
            }
        }
        if (file.GetTag(TagLib.TagTypes.Asf) is TagLib.Asf.Tag asf)
        {
            foreach (var rating in asf.GetDescriptors("WM/SharedUserRating"))
            {
                if (StarsFromWmp(rating.ToDWord()) is { } stars)
                    return stars;
            }
        }
        return null;
    }

    /// <summary>
    /// Gives an open file's tags <paramref name="stars"/> (1-5), where the players that read them
    /// look, for the caller to save (GZCrate, #76). A rating the file has already is changed in
    /// its own place and scale, so the player that wrote it reads the new one; a new one is
    /// written as Windows Media Player and MediaMonkey do (POPM, <c>WM/SharedUserRating</c>), or
    /// in FLAC and Ogg as foobar2000 does (<c>RATING</c> 1-5), with <c>FMPS_RATING</c> beside it.
    /// Only for a kind of file <see cref="CanHold"/> says keeps one.
    /// </summary>
    public static void Write(TagLib.File file, int stars)
    {
        stars = Math.Clamp(stars, 1, 5);
        switch (file)
        {
            case TagLib.Asf.File:
                var asf = (TagLib.Asf.Tag)file.GetTag(TagLib.TagTypes.Asf, create: true);
                asf.SetDescriptors(WmpRating, new TagLib.Asf.ContentDescriptor(WmpRating, (uint)WmpSteps[stars - 1]));
                return;
            case TagLib.Flac.File or TagLib.Ogg.File:
                var xiph = (TagLib.Ogg.XiphComment)file.GetTag(TagLib.TagTypes.Xiph, create: true);
                bool had = false;
                foreach (string field in new[] { "RATING", "FMPS_RATING" })
                {
                    if (xiph.GetFirstField(field) is { } old)
                    {
                        xiph.SetField(field, RatingText(field, old, stars));
                        had = true;
                    }
                }
                if (!had)
                {
                    xiph.SetField("RATING", RatingText("RATING", null, stars));
                    xiph.SetField("FMPS_RATING", RatingText("FMPS_RATING", null, stars));
                }
                return;
            default:   // MP3, WAV, AIFF: ID3
                var id3 = (TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2, create: true);
                var popms = id3.GetFrames<TagLib.Id3v2.PopularimeterFrame>().ToList();
                if (popms.Count == 0)
                    popms.Add(TagLib.Id3v2.PopularimeterFrame.Get(id3, "Windows Media Player 9 Series", create: true));
                foreach (var popm in popms)
                    popm.Rating = PopmSteps[stars - 1];
                foreach (var txxx in id3.GetFrames<TagLib.Id3v2.UserTextInformationFrame>())
                {
                    if (txxx.Description is { } field
                        && (field.Equals("RATING", StringComparison.OrdinalIgnoreCase) || field.Equals("FMPS_RATING", StringComparison.OrdinalIgnoreCase)))
                        txxx.Text = [RatingText(field, txxx.Text.FirstOrDefault(), stars)];
                }
                return;
        }
    }

    private const string WmpRating = "WM/SharedUserRating";

    /// <summary>The steps Windows Media Player and MediaMonkey write for 1-5 stars.</summary>
    private static readonly byte[] PopmSteps = [1, 64, 128, 196, 255];

    private static readonly int[] WmpSteps = [1, 25, 50, 75, 99];

    /// <summary>
    /// Stars as text for a <c>RATING</c> or <c>FMPS_RATING</c> field, in the scale of the value it
    /// replaces (<see cref="StarsFromText"/>): FMPS 0.0-1.0; RATING 0.0-1.0, 0-100, or 1-5 stars.
    /// </summary>
    internal static string RatingText(string field, string? old, int stars)
    {
        string fraction = (stars / 5.0).ToString("0.0##", CultureInfo.InvariantCulture);
        if (string.Equals(field, "FMPS_RATING", StringComparison.OrdinalIgnoreCase))
            return fraction;
        if (old is null || !double.TryParse(old.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || value <= 0)
            return stars.ToString(CultureInfo.InvariantCulture);
        return value < 1 || value <= 1 && old.Contains('.') ? fraction
            : value <= 5 ? stars.ToString(CultureInfo.InvariantCulture)
            : (stars * 20).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A POPM rating, 1-255 (0 is "not rated"). Players use their own steps: Windows Media Player
    /// and MediaMonkey write 1 / 64 / 128 / 196 / 255 for 1-5 stars, others spread them evenly.
    /// </summary>
    internal static int? StarsFromPopm(byte rating) => rating switch
    {
        0 => null,
        < 32 => 1,
        < 96 => 2,
        < 160 => 3,
        < 224 => 4,
        _ => 5,
    };

    /// <summary>
    /// A WMA file's <c>WM/SharedUserRating</c>, 0-99 (0 is "not rated"): Windows Media Player and
    /// MediaMonkey write 1 / 25 / 50 / 75 / 99 for 1-5 stars.
    /// </summary>
    internal static int? StarsFromWmp(uint rating) => rating switch
    {
        0 => null,
        < 13 => 1,
        < 38 => 2,
        < 63 => 3,
        < 87 => 4,
        _ => 5,
    };

    /// <summary>
    /// A rating written as text, in a field named <c>RATING</c> or <c>FMPS_RATING</c> (any case).
    /// FMPS is 0.0-1.0. RATING depends on the player: 1-5 stars, 0-100 (MediaMonkey), or 0.0-1.0.
    /// </summary>
    internal static int? StarsFromText(string? field, string? text)
    {
        if (text is null || !double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || value <= 0)
            return null;
        double stars;
        if (string.Equals(field, "FMPS_RATING", StringComparison.OrdinalIgnoreCase))
            stars = value <= 1 ? value * 5 : double.NaN;
        else if (string.Equals(field, "RATING", StringComparison.OrdinalIgnoreCase))
            stars = value < 1 || value <= 1 && text.Contains('.') ? value * 5   // "0.8", "1.0"
                : value <= 5 ? value
                : value <= 100 ? value / 20
                : double.NaN;
        else
            return null;
        return double.IsNaN(stars) ? null : Math.Clamp((int)Math.Round(stars, MidpointRounding.AwayFromZero), 1, 5);
    }
}
