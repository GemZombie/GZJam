using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// GZCrate's tools on the songs selected (#76): each makes changes that aren't saved yet, shown
/// in the table, for the DJ to check and save, or revert.
/// </summary>
internal static class SongTools
{
    /// <summary>What the tag panel shows for a field the selected songs don't agree on.</summary>
    public const string Keep = "< keep >";

    /// <summary>The selected songs' value of a field: theirs if they all have it, else <see cref="Keep"/> ("" for none).</summary>
    public static string Common(IReadOnlyList<SongRow> rows, string field)
    {
        if (rows.Count == 0)
            return "";
        string? first = rows[0].Value(field);
        return rows.All(r => r.Value(field) == first) ? first ?? "" : Keep;
    }

    /// <summary>Track numbers 1, 2, 3 in the order given (the table's).</summary>
    public static void NumberInOrder(IReadOnlyList<SongRow> rows)
    {
        for (int i = 0; i < rows.Count; i++)
            rows[i].Set(SongFields.Track, (i + 1).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Track numbers from the file names ("01 - Caldonia.mp3"). How many songs had one.</summary>
    public static int NumbersFromFileNames(IReadOnlyList<SongRow> rows)
    {
        int found = 0;
        foreach (var row in rows)
        {
            if (FileNameTags.Guess(row.FileName).Track is { } number)
            {
                row.Set(SongFields.Track, number.ToString(CultureInfo.InvariantCulture));
                found++;
            }
        }
        return found;
    }

    /// <summary>
    /// Takes a release MusicBrainz knows as the album of these songs: its name, artist and first
    /// year on each, and each song's number on it, matched by title (a folder may be one disc of
    /// several). The songs no title matches keep their numbers. With <paramref name="songYears"/>,
    /// a song whose recording came out before the album has that year instead (#76): swing and
    /// blues DJs care when it was recorded, not when it was collected. How many matched, and how
    /// many of those got their own year.
    /// </summary>
    public static (int Matched, int OwnYears) TakeRelease(IReadOnlyList<SongRow> rows, Release release, IReadOnlyList<ReleaseTrack> tracks,
        string? firstReleaseDate, bool songYears = true)
    {
        int ownYears = 0;
        int? year = (release with { FirstReleaseDate = firstReleaseDate ?? release.FirstReleaseDate }).Year;
        var unused = tracks.ToList();
        int matched = 0;
        foreach (var row in rows)
        {
            row.Set(SongFields.Album, release.Title);
            row.Set(SongFields.AlbumArtist, release.Artist);
            if (year is { } y)
                row.Set(SongFields.Year, y.ToString(CultureInfo.InvariantCulture));

            string title = TitleKey(row.Title ?? FileNameTags.Guess(row.FileName).Title ?? row.FileName);
            if (title.Length == 0)
                continue;
            var match = unused.FirstOrDefault(t => TitleKey(t.Title) == title)
                ?? unused.FirstOrDefault(t => TitleKey(t.Title) is { Length: >= 8 } key && title.Length >= 8
                    && (key.StartsWith(title, StringComparison.Ordinal) || title.StartsWith(key, StringComparison.Ordinal)));
            if (match is null)
                continue;
            unused.Remove(match);
            row.Set(SongFields.Track, match.Number.ToString(CultureInfo.InvariantCulture));
            matched++;
            if (songYears && match.Year is { } own && (year is null || own < year))
            {
                row.Set(SongFields.Year, own.ToString(CultureInfo.InvariantCulture));
                ownYears++;
            }
        }
        return (matched, ownYears);
    }

    /// <summary>A title to compare: no accents, case, punctuation, bracketed notes ("(Remastered)") or leading "The".</summary>
    internal static string TitleKey(string title)
    {
        string plain = Regex.Replace(title, @"\([^)]*\)|\[[^\]]*\]", " ");
        var sb = new StringBuilder();
        foreach (char ch in plain.Normalize(NormalizationForm.FormD))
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

    /// <summary>Why a value can't be saved in a field ("The year must be a number"); null: it can.</summary>
    public static string? Problem(string field, string? value) => field switch
    {
        _ when string.IsNullOrWhiteSpace(value) => null,
        SongFields.Year when SongFields.ParseWhole(value) is not (>= 1 and <= 9999) => "The year must be a number, like 1957",
        SongFields.Track when SongFields.ParseWhole(value) is not (>= 1 and <= 999) => "The track must be a number, like 4",
        _ => null,
    };
}
