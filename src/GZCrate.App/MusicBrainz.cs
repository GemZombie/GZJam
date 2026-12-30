using System.Globalization;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace GZCrate.App;

/// <summary>A record MusicBrainz knows: one release of an album (a CD, an LP, a reissue).</summary>
internal sealed record Release(
    string Id,
    string Title,
    string Artist,
    string? Date,
    string? FirstReleaseDate,
    string? Country,
    string? Format,
    int TrackCount)
{
    /// <summary>The year to write: the album's first release, else this release's.</summary>
    public int? Year => YearOf(FirstReleaseDate) ?? YearOf(Date);

    /// <summary>"Count Basie · 1958 · US · CD · 12 songs", to tell releases apart.</summary>
    public string Summary => string.Join(" · ", new[]
    {
        Artist,
        YearOf(Date)?.ToString(CultureInfo.InvariantCulture),
        Country,
        Format,
        TrackCount == 1 ? "1 song" : $"{TrackCount} songs",
    }.Where(p => !string.IsNullOrEmpty(p)));

    internal static int? YearOf(string? date) =>
        date is { Length: >= 4 } && int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int y) && y > 0 ? y : null;
}

/// <summary>A song on a release: which disc, its number on that disc, its title and artist.</summary>
/// <summary>
/// One song on a release. <see cref="FirstReleaseDate"/> is when its recording first came out,
/// on any release: a 1975 collection of 1940s records knows many of them were out in 1946.
/// </summary>
internal sealed record ReleaseTrack(int Disc, int Number, string Title, string Artist, string? FirstReleaseDate = null, TimeSpan? Length = null)
{
    public int? Year => Release.YearOf(FirstReleaseDate);
}

/// <summary>
/// A release a CD may be (#41): the songs on that disc of it, which disc of how many, and whether
/// MusicBrainz knows the very disc (else it's one whose songs are about as long).
/// </summary>
internal sealed record DiscMatch(Release Release, IReadOnlyList<ReleaseTrack> Tracks, int Disc, int Discs, bool IsExact)
{
    /// <summary>"Jumpin' Like Mad · Various Artists · 1990 · GB · CD · 3 songs", as the list of releases shows it.</summary>
    public string Text => string.Join(" · ", new[] { Release.Title, Discs > 1 ? $"disc {Disc} of {Discs}" : "", Release.Summary }.Where(t => t.Length > 0));
}

/// <summary>
/// Looks albums up in MusicBrainz (#76): free, open, no account. Its rules: a User-Agent naming
/// the program and a way to reach its makers, and no more than one request a second. Nothing about
/// the DJ is sent: only the album and artist names searched for. <c>gap</c>: the time between
/// requests (tests make it nothing).
/// </summary>
internal sealed class MusicBrainz(HttpClient http, TimeSpan? gap = null)
{
    public const string Api = "https://musicbrainz.org/ws/2/";
    public const string CoverArt = "https://coverartarchive.org/release/";

    private static readonly SemaphoreSlim OneAtATime = new(1, 1);
    private static DateTime s_last = DateTime.MinValue;

    /// <summary>Tries when MusicBrainz says it's busy, before giving up.</summary>
    private const int MaxAttempts = 6;

    /// <summary>The client GZCrate uses, named as MusicBrainz asks.</summary>
    public static HttpClient NewClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        string version = typeof(MusicBrainz).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GZCrate", version));
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("(+https://github.com/GemZombie/GZJam)"));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return http;
    }

    /// <summary>The releases that best fit an album name and artist, the best first.</summary>
    public async Task<IReadOnlyList<Release>> SearchAsync(string album, string? artist, CancellationToken cancellationToken = default)
    {
        album = WithoutDisc(album);
        // The name as written first, then its words in any order: "Alto Sax Story" before "Alto Sax Christmas".
        var query = new StringBuilder($"(release:\"{Phrase(album)}\"^4 OR release:({Quoted(album)}))");
        if (!string.IsNullOrWhiteSpace(artist) && !IsVarious(artist))
            query.Append($" AND artist:({Quoted(artist)})");
        using var json = await GetAsync($"{Api}release?fmt=json&limit=10&query={Uri.EscapeDataString(query.ToString())}", cancellationToken);
        var releases = new List<Release>();
        if (json.RootElement.TryGetProperty("releases", out var list))
        {
            foreach (var r in list.EnumerateArray())
            {
                releases.Add(ReleaseOf(r));
            }
        }
        return releases;
    }

    /// <summary>A release's songs, disc by disc, and its group's first release date (the search doesn't always have it).</summary>
    public async Task<(IReadOnlyList<ReleaseTrack> Tracks, string? FirstReleaseDate)> TracksAsync(string releaseId, CancellationToken cancellationToken = default)
    {
        using var json = await GetAsync($"{Api}release/{Uri.EscapeDataString(releaseId)}?fmt=json&inc=recordings+artist-credits+release-groups", cancellationToken);
        var root = json.RootElement;
        var tracks = TracksOf(root);
        string? first = root.TryGetProperty("release-group", out var group) ? Text(group, "first-release-date") : null;
        return (tracks, first);
    }

    /// <summary>
    /// The releases with this very CD in them, by its disc ID; or, when MusicBrainz doesn't know it,
    /// those whose songs are about as long (<see cref="DiscMatch.IsExact"/> false): often another
    /// pressing, sometimes another record.
    /// </summary>
    public async Task<IReadOnlyList<DiscMatch>> DiscAsync(CdContents disc, CancellationToken cancellationToken = default)
    {
        string id = disc.DiscId;
        using var json = await GetAsync($"{Api}discid/{Uri.EscapeDataString(id)}?fmt=json&cdstubs=no&inc=recordings+artist-credits+release-groups&toc={disc.Toc}", cancellationToken);
        var matches = new List<DiscMatch>();
        if (!json.RootElement.TryGetProperty("releases", out var releases))
            return matches;
        int songs = disc.Songs.Count;
        foreach (var release in releases.EnumerateArray())
        {
            if (!release.TryGetProperty("media", out var media))
                continue;
            int exact = 0, near = 0, position = 0;
            foreach (var medium in media.EnumerateArray())
            {
                position = medium.TryGetProperty("position", out var p) && p.TryGetInt32(out int at) ? at : position + 1;
                if (medium.TryGetProperty("discs", out var discs) && discs.EnumerateArray().Any(d => Text(d, "id") == id))
                    exact = position;
                else if (near == 0 && medium.TryGetProperty("track-count", out var count) && count.TryGetInt32(out int n) && n == songs)
                    near = position;
            }
            int which = exact > 0 ? exact : near;
            var tracks = TracksOf(release).Where(t => t.Disc == which).ToList();
            if (tracks.Count > 0)
                matches.Add(new DiscMatch(ReleaseOf(release) with { TrackCount = tracks.Count }, tracks, which, media.GetArrayLength(), exact > 0));
        }
        return matches.OrderByDescending(m => m.IsExact).ToList();
    }

    private static Release ReleaseOf(JsonElement r)
    {
        string? format = null;
        if (r.TryGetProperty("media", out var media))
        {
            var formats = media.EnumerateArray().Select(m => Text(m, "format")).Where(f => f is not null).Distinct().ToList();
            format = formats.Count == 0 ? null : (media.GetArrayLength() > 1 ? $"{media.GetArrayLength()}×" : "") + string.Join("+", formats);
        }
        return new Release(
            Text(r, "id")!,
            Text(r, "title") ?? "",
            Credit(r),
            Text(r, "date"),
            r.TryGetProperty("release-group", out var group) ? Text(group, "first-release-date") : null,
            Text(r, "country"),
            format,
            r.TryGetProperty("track-count", out var count) && count.TryGetInt32(out int n) ? n : 0);
    }

    /// <summary>A release's songs, disc by disc.</summary>
    private static List<ReleaseTrack> TracksOf(JsonElement root)
    {
        var tracks = new List<ReleaseTrack>();
        if (!root.TryGetProperty("media", out var media))
            return tracks;
        int disc = 0;
        foreach (var medium in media.EnumerateArray())
        {
            disc = medium.TryGetProperty("position", out var p) && p.TryGetInt32(out int d) ? d : disc + 1;
            if (!medium.TryGetProperty("tracks", out var list))
                continue;
            int i = 0;
            foreach (var t in list.EnumerateArray())
            {
                i++;
                int number = t.TryGetProperty("position", out var pos) && pos.TryGetInt32(out int n) ? n : i;
                bool hasRecording = t.TryGetProperty("recording", out var recording);
                string title = Text(t, "title") ?? (hasRecording ? Text(recording, "title") : null) ?? "";
                tracks.Add(new ReleaseTrack(disc, number, title, Credit(t) is { Length: > 0 } a ? a : Credit(root),
                    hasRecording ? Text(recording, "first-release-date") : null,
                    t.TryGetProperty("length", out var length) && length.ValueKind == JsonValueKind.Number && length.TryGetInt32(out int ms) && ms > 0 ? TimeSpan.FromMilliseconds(ms) : null));
            }
        }
        return tracks;
    }

    /// <summary>
    /// The release's front cover from the Cover Art Archive: about 1200 pixels, or 500 where it
    /// has no bigger copy (older pictures). Null if the release has no cover.
    /// </summary>
    public async Task<byte[]?> FrontCoverAsync(string releaseId, CancellationToken cancellationToken = default)
    {
        foreach (int size in (int[])[1200, 500])
        {
            using var response = await http.GetAsync($"{CoverArt}{Uri.EscapeDataString(releaseId)}/front-{size}", cancellationToken);
            if (response.IsSuccessStatusCode)
                return await response.Content.ReadAsByteArrayAsync(cancellationToken);
            if (response.StatusCode != System.Net.HttpStatusCode.NotFound)
                response.EnsureSuccessStatusCode();
        }
        return null;
    }

    public static bool IsVarious(string artist) =>
        artist.Trim().Equals("Various Artists", StringComparison.OrdinalIgnoreCase)
        || artist.Trim().Equals("Various", StringComparison.OrdinalIgnoreCase);

    private async Task<JsonDocument> GetAsync(string url, CancellationToken cancellationToken)
    {
        await OneAtATime.WaitAsync(cancellationToken);
        try
        {
            // "Busy" (503) is MusicBrainz asking to slow down: wait longer each time, then try again.
            for (int attempt = 1; ; attempt++)
            {
                var wait = s_last + (gap ?? TimeSpan.FromSeconds(1.1)) * attempt - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                    await Task.Delay(wait, cancellationToken);
                s_last = DateTime.UtcNow;
                using var response = await http.GetAsync(url, cancellationToken);
                if (response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable && attempt < MaxAttempts)
                    continue;
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            }
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    /// <summary>An album name without its disc ("Born to Swing - Disc 2", "(CD 1)"): MusicBrainz names the set, its discs inside.</summary>
    internal static string WithoutDisc(string album)
    {
        string name = System.Text.RegularExpressions.Regex.Replace(album, @"[\(\[]?\b(dis[ck]|cd)\s*\d+\b[\)\]]?", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        name = System.Text.RegularExpressions.Regex.Replace(name, @"\s+", " ").Trim(' ', '-', ',', ':', '–');
        return name.Length > 0 ? name : album;
    }

    /// <summary>Text inside a Lucene phrase's quotes.</summary>
    private static string Phrase(string text) => text.Trim().Replace("\\", "\\\\").Replace("\"", "\\\"");

    /// <summary>A Lucene phrase: the words, with the query language's own characters escaped.</summary>
    private static string Quoted(string text)
    {
        var sb = new StringBuilder();
        foreach (char ch in text.Trim())
        {
            if ("+-&|!(){}[]^\"~*?:\\/".Contains(ch))
                sb.Append('\\');
            sb.Append(ch);
        }
        return sb.ToString();
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>An artist credit as it's printed: "Louis Jordan and His Tympany Five".</summary>
    private static string Credit(JsonElement e)
    {
        if (!e.TryGetProperty("artist-credit", out var credit) || credit.ValueKind != JsonValueKind.Array)
            return "";
        var sb = new StringBuilder();
        foreach (var part in credit.EnumerateArray())
            sb.Append(Text(part, "name") ?? (part.TryGetProperty("artist", out var a) ? Text(a, "name") : null)).Append(Text(part, "joinphrase"));
        return sb.ToString();
    }
}
