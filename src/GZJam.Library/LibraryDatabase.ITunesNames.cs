using Microsoft.Data.Sqlite;

namespace GZJam.Library;

/// <summary>
/// iTunes' names for its songs (#97): a file with no tags of its own (a WAV, usually) takes the
/// title, artist, album, genre and year iTunes or Music keeps for it, into its own row, so it
/// shows, sorts and is found by them as by tags. Only where the file has none: its own tags win.
/// </summary>
public sealed partial class LibraryDatabase
{
    private static readonly string[] NameFields = ["title", "artist", "album", "genre", "year"];

    /// <summary>What iTunes gave each song, as last read: which fields (<c>named</c>'s bits) and what.</summary>
    private static Dictionary<string, (int Named, object?[] Values)> ReadGivenNames(SqliteConnection c)
    {
        var given = new Dictionary<string, (int, object?[])>(StringComparer.Ordinal);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT path, named, title, artist, album, genre, year FROM itunes_songs WHERE named <> 0;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            given[r.GetString(0)] = (r.GetInt32(1), [NameAt(r, 2), NameAt(r, 3), NameAt(r, 4), NameAt(r, 5), NameAt(r, 6)]);
        return given;
    }

    /// <summary>
    /// Read before iTunes' names were kept (1.12.0-beta.1): none of its songs has one, which a read
    /// always gives (every song has a name). Read it again, even unchanged.
    /// </summary>
    public bool ITunesNamesMissing()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT EXISTS (SELECT 1 FROM itunes_songs) AND NOT EXISTS (SELECT 1 FROM itunes_songs WHERE title IS NOT NULL);";
        return Convert.ToInt64(cmd.ExecuteScalar()) != 0;
    }

    /// <summary>
    /// Fills in iTunes' names where a song's file has none (after a scan, which reads the file's own
    /// again). Returns how many songs changed.
    /// </summary>
    public int GiveITunesNames()
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        int changed = GiveITunesNames(c, null);
        tx.Commit();
        return changed;
    }

    /// <summary>
    /// Each song iTunes has a name for: a field the file leaves empty takes iTunes' name, and one
    /// iTunes gave before (<paramref name="before"/>, as last read; null: as kept now) follows
    /// iTunes, while it's still what iTunes gave (a tag edited in GZJam, or read from the file since,
    /// stands). <paramref name="forget"/>: iTunes turned off, its names taken back.
    /// </summary>
    private static int GiveITunesNames(SqliteConnection c, Dictionary<string, (int Named, object?[] Values)>? before, bool forget = false)
    {
        var changes = new List<(string Path, object?[] Values, string FileName, int Named)>();
        var named = new List<(string Path, int Named)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                SELECT t.path, t.title, t.artist, t.album, t.genre, t.year, t.file_name,
                       its.title, its.artist, its.album, its.genre, its.year, its.named
                FROM tracks t JOIN itunes_songs its ON its.path = t.path
                WHERE its.named <> 0 OR its.title IS NOT NULL OR its.artist IS NOT NULL OR its.album IS NOT NULL
                   OR its.genre IS NOT NULL OR its.year IS NOT NULL;
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                string path = r.GetString(0);
                int wasNamed = r.GetInt32(12);
                object?[] prev = [NameAt(r, 7), NameAt(r, 8), NameAt(r, 9), NameAt(r, 10), NameAt(r, 11)];
                if (before is not null)
                    (wasNamed, prev) = before.TryGetValue(path, out var had) ? had : (0, prev);
                var values = new object?[NameFields.Length];
                int nowNamed = 0;
                bool differs = false;
                for (int i = 0; i < NameFields.Length; i++)
                {
                    object? current = NameAt(r, 1 + i), mine = forget ? null : NameAt(r, 7 + i);
                    bool ours = (wasNamed & (1 << i)) != 0 && Equals(current, prev[i]);
                    values[i] = current;
                    if (current is not null && !ours)
                        continue;   // the file's own: it stands
                    values[i] = mine;
                    differs |= !Equals(current, mine);
                    if (mine is not null)
                        nowNamed |= 1 << i;
                }
                if (differs)
                    changes.Add((path, values, r.GetString(6), nowNamed));
                if (nowNamed != r.GetInt32(12))
                    named.Add((path, nowNamed));
            }
        }

        if (changes.Count > 0)
        {
            using var update = c.CreateCommand();
            update.CommandText = $"""
                UPDATE tracks SET title = $title, artist = $artist, album = $album, genre = $genre, year = $year,
                    version_key = {VersionKeyOf("$path", "$key")}
                WHERE path = $path;
                """;
            foreach (string name in new[] { "$path", "$key", "$title", "$artist", "$album", "$genre", "$year" })
                update.Parameters.Add(new SqliteParameter(name, null));
            foreach (var (path, values, fileName, _) in changes)
            {
                update.Parameters["$path"].Value = path;
                update.Parameters["$key"].Value = (object?)SongVersions.Key(values[0] as string, values[1] as string, fileName) ?? DBNull.Value;
                for (int i = 0; i < NameFields.Length; i++)
                    update.Parameters["$" + NameFields[i]].Value = values[i] ?? DBNull.Value;
                update.ExecuteNonQuery();
            }
        }
        if (named.Count > 0)
        {
            using var mark = c.CreateCommand();
            mark.CommandText = "UPDATE itunes_songs SET named = $named WHERE path = $path;";
            mark.Parameters.Add(new SqliteParameter("$path", null));
            mark.Parameters.Add(new SqliteParameter("$named", null));
            foreach (var (path, bits) in named)
            {
                mark.Parameters["$path"].Value = path;
                mark.Parameters["$named"].Value = bits;
                mark.ExecuteNonQuery();
            }
        }
        return changes.Count;
    }

    /// <summary>A name as kept, or null for none: an empty one, or a year of 0, is none.</summary>
    private static object? NameAt(SqliteDataReader r, int ordinal) =>
        r.IsDBNull(ordinal) ? null
        : r.GetValue(ordinal) switch
        {
            string text => string.IsNullOrWhiteSpace(text) ? null : text,
            long number => number <= 0 ? null : number,
            var other => other,
        };
}
