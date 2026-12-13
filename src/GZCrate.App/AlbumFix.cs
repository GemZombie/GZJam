using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Fixing one album (#76, step 3): its album-wide tags as they'll be (album, album artist, year,
/// genre), each song's track number as it'll be, and what that changes in which files, before
/// anything is written. GZCrate proposes; the DJ changes anything, then saves, and can undo.
/// </summary>
internal sealed class AlbumFix
{
    public AlbumFix(Album album)
    {
        Album = album;
        Songs = album.Songs.OrderBy(s => s.FileName, StringComparer.OrdinalIgnoreCase).ToList()
            is var ordered ? ProposeNumbers(ordered) : [];
        Fields =
        [
            Field(SongFields.Album, "Album", album.IsMixed ? null : album.Name),
            Field(SongFields.AlbumArtist, "Album artist", AlbumArtistFor(album)),
            Field(SongFields.Year, "Year", null),
            Field(SongFields.Genre, "Genre", null),
        ];
        foreach (var field in Fields)
            field.PropertyChanged += (_, _) => Changed?.Invoke();
        foreach (var song in Songs)
            song.PropertyChanged += (_, _) => Changed?.Invoke();
    }

    public Album Album { get; }

    public IReadOnlyList<AlbumField> Fields { get; }

    /// <summary>The songs in file-name order, the order they were ripped in.</summary>
    public IReadOnlyList<SongNumber> Songs { get; }

    /// <summary>A field or a song's number changed.</summary>
    public event Action? Changed;

    /// <summary>
    /// Takes a release MusicBrainz knows as the album: its name, artist and first year, and each
    /// song's number on it, matched by title (a folder may be one disc of several). The songs no
    /// title matches keep what they had. How many songs matched.
    /// </summary>
    public int Take(Release release, IReadOnlyList<ReleaseTrack> tracks, string? firstReleaseDate)
    {
        Fields[0].Value = release.Title;
        Fields[1].Value = release.Artist;
        if ((release with { FirstReleaseDate = firstReleaseDate ?? release.FirstReleaseDate }).Year is { } year)
            Fields[2].Value = year.ToString(CultureInfo.InvariantCulture);

        var unused = tracks.ToList();
        int matched = 0;
        foreach (var song in Songs)
        {
            string title = TitleKey(song.Track.Title ?? FileNameTags.Guess(song.Track.FileName).Title ?? song.Track.FileName);
            if (title.Length == 0)
                continue;
            var match = unused.FirstOrDefault(t => TitleKey(t.Title) == title)
                ?? unused.FirstOrDefault(t => TitleKey(t.Title) is { Length: >= 8 } key && title.Length >= 8 && (key.StartsWith(title, StringComparison.Ordinal) || title.StartsWith(key, StringComparison.Ordinal)));
            if (match is null)
                continue;
            unused.Remove(match);
            song.Number = match.Number.ToString(CultureInfo.InvariantCulture);
            matched++;
        }
        return matched;
    }

    /// <summary>A title to compare: no accents, case, punctuation, bracketed notes ("(Remastered)") or leading "The".</summary>
    internal static string TitleKey(string title)
    {
        string plain = System.Text.RegularExpressions.Regex.Replace(title, @"\([^)]*\)|\[[^\]]*\]", " ");
        var sb = new System.Text.StringBuilder();
        foreach (char ch in plain.Normalize(System.Text.NormalizationForm.FormD))
        {
            if (char.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                continue;
            if (char.IsLetterOrDigit(ch))
                sb.Append(char.ToLowerInvariant(ch));
            else if (ch == '&')
                sb.Append("and");
        }
        string key = sb.ToString();
        return key.StartsWith("the", StringComparison.Ordinal) && key.Length > 6 && title.TrimStart().StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? key[3..] : key;
    }

    /// <summary>Why it can't be saved as it is ("The year must be a number"); null: it can.</summary>
    public string? Problem =>
        Fields.FirstOrDefault(f => f.Problem is not null)?.Problem
        ?? Songs.FirstOrDefault(s => s.Problem is not null)?.Problem;

    /// <summary>What saving writes, by file: each field that changes and its new value (null takes it off).</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> Changes()
    {
        var changes = new Dictionary<string, IReadOnlyDictionary<string, string?>>(StringComparer.Ordinal);
        foreach (var song in Songs)
        {
            var mine = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var field in Fields)
            {
                if (field.WillBe is { } value && value != SongFields.ValueOf(song.Track, field.Field))
                    mine[field.Field] = value;
            }
            if (song.WillBe is { } number && number != song.Track.TrackNumber)
                mine[SongFields.Track] = number.ToString(CultureInfo.InvariantCulture);
            if (mine.Count > 0)
                changes[song.Track.Path] = mine;
        }
        return changes;
    }

    private AlbumField Field(string field, string label, string? proposed)
    {
        var values = Album.Songs.Select(s => SongFields.ValueOf(s, field)).ToList();
        var distinct = values.Where(v => !string.IsNullOrWhiteSpace(v)).GroupBy(v => v!.Trim())
            .OrderByDescending(g => g.Count()).ToList();
        int none = values.Count(string.IsNullOrWhiteSpace);
        // What the songs have now: "Jump on 2 songs, Jump! on 1", "none".
        var parts = distinct.Take(3).Select(g => distinct.Count == 1 && none == 0 ? g.Key : $"{g.Key} on {Count(g.Count())}").ToList();
        if (distinct.Count > 3)
            parts.Add($"{distinct.Count - 3} more");
        if (none > 0 && distinct.Count > 0)
            parts.Add($"none on {Count(none)}");
        string now = parts.Count == 0 ? "None yet" : string.Join(", ", parts);
        return new AlbumField(field, label, now, proposed ?? (distinct.Count > 0 ? distinct[0].Key : ""));
    }

    private static string Count(int n) => n == 1 ? "1 song" : $"{n} songs";

    /// <summary>A compilation without an album artist: "Various Artists", as most players group them.</summary>
    private static string? AlbumArtistFor(Album album) =>
        album.Songs.All(s => string.IsNullOrWhiteSpace(s.AlbumArtist))
        && album.Songs.Select(s => s.Artist?.Trim()).Where(a => !string.IsNullOrEmpty(a)).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1
            ? "Various Artists"
            : null;

    /// <summary>
    /// Track numbers as they'll be: the songs' own when every song has one and none repeats; else
    /// the file names' when they give each song its own; else the songs' own, as they are. Never
    /// made up: file names in A-Z order are seldom the record's order (the DJ types them, or a
    /// lookup finds them).
    /// </summary>
    private static IReadOnlyList<SongNumber> ProposeNumbers(IReadOnlyList<Track> songs)
    {
        static bool Good(IReadOnlyList<int?> numbers) =>
            numbers.All(n => n is > 0) && numbers.Distinct().Count() == numbers.Count;

        var own = songs.Select(s => s.TrackNumber).ToList();
        var named = songs.Select(s => FileNameTags.Guess(s.FileName).Track).ToList();
        var proposed = songs.Count > 1 && !Good(own) && Good(named) ? named : own;
        return songs.Select((s, i) => new SongNumber(s, proposed[i])).ToList();
    }
}

/// <summary>One album-wide tag: what the songs have now, and what every song will have. Empty: left as each song has it.</summary>
internal sealed class AlbumField(string fieldName, string label, string now, string proposed) : Bindable
{
    public string Field { get; } = fieldName;
    public string Label { get; } = label;
    public string Now { get; } = now;

    public string Value
    {
        get => field;
        set => Set(ref field, value ?? "", nameof(Value), nameof(Problem));
    } = proposed;

    /// <summary>What every song will have; null: left as each song has it.</summary>
    public string? WillBe => Value.Trim() is { Length: > 0 } v ? v : null;

    public string? Problem => Field == SongFields.Year && WillBe is { } year && SongFields.ParseWhole(year) is not (>= 1 and <= 9999)
        ? "The year must be a number, like 1957"
        : null;
}

/// <summary>A song's track number now and as it'll be.</summary>
internal sealed class SongNumber(Track track, int? willBe) : Bindable
{
    public Track Track { get; } = track;

    public string Now => Track.TrackNumber is > 0 and var n ? n.ToString(CultureInfo.InvariantCulture) : "–";

    /// <summary>The number as typed.</summary>
    public string Number
    {
        get => field;
        set => Set(ref field, value ?? "", nameof(Number), nameof(WillBe), nameof(Changes), nameof(Problem));
    } = willBe?.ToString(CultureInfo.InvariantCulture) ?? "";

    public int? WillBe => SongFields.ParseWhole(Number) is > 0 and var n ? n : null;

    public bool Changes => WillBe is { } n && n != Track.TrackNumber;

    public string? Problem => Number.Trim().Length > 0 && WillBe is null ? $"\"{Number.Trim()}\" isn't a track number" : null;
}

internal abstract class Bindable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, params string[] names)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        foreach (string name in names)
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
