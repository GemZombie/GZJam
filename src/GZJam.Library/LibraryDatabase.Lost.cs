using Microsoft.Data.Sqlite;

namespace GZJam.Library;

/// <summary>
/// A song GZJam keeps something for (a heart, a cue, a playlist entry, a play) whose file isn't in
/// the library (#490), and what's known of it from then, to know it again by.
/// </summary>
public sealed record LostSong
{
    public required string Path { get; init; }
    public string? Title { get; init; }
    public string? Artist { get; init; }

    /// <summary>Zero when it isn't known.</summary>
    public TimeSpan Length { get; init; }

    /// <summary>Its size and date when it was analyzed; null if it never was.</summary>
    public FileVersion? Version { get; init; }

    public Rating Rating { get; init; }

    /// <summary>The DJ gave it something else: energy, a label, a cue, a BPM, EQ or tags edited in GZJam.</summary>
    public bool HasMore { get; init; }

    /// <summary>How many playlists it's in.</summary>
    public int Playlists { get; init; }

    /// <summary>How many times it's in History.</summary>
    public int Plays { get; init; }

    /// <summary>More than its plays: a playlist shows it missing, or a mark of the DJ's is on nothing.</summary>
    public bool IsMissed => Rating != Rating.Unrated || HasMore || Playlists > 0;
}

/// <summary>What <see cref="LibraryDatabase.JoinSongs"/> changed, to put back.</summary>
public sealed class JoinedSongs
{
    internal sealed record Row(string Table, IReadOnlyList<string> Columns, object[] Values);

    internal sealed record Join(string From, string To, IReadOnlyList<Row> Rows, IReadOnlyList<(string Table, long Id)> Listed);

    internal List<Join> Joins { get; } = [];

    /// <summary>The songs joined: from, to.</summary>
    public IReadOnlyList<(string From, string To)> Songs => Joins.Select(j => (j.From, j.To)).ToList();
}

public sealed partial class LibraryDatabase
{
    /// <summary>The tables with one row a song, and those with several, that the DJ filled in: not the analysis, a cache.</summary>
    private static readonly string[] GivenTables = SongDataTables.Where(t => t is not "analysis").ToArray();

    /// <summary>Of those, the ones whose rows belong together: a song that has its own keeps them, and none are mixed in.</summary>
    private static readonly string[] WholeTables = ["cues", "jumps"];

    /// <summary>
    /// The songs GZJam keeps something for that aren't in the library, by path. Songs from a server
    /// aren't counted (a sync brings them back). Whether each file is there is for the caller to
    /// see: a song played from Files, outside the music folders, isn't in the library either.
    /// </summary>
    public IReadOnlyList<LostSong> GetSongsNotInLibrary()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        string more = string.Join(" OR ", GivenTables.Where(t => t is not "marks").Select(t => $"EXISTS (SELECT 1 FROM {t} x WHERE x.path = k.path)"));
        cmd.CommandText = $"""
            WITH kept(path) AS (
                {string.Join(" UNION ", GivenTables.Select(t => t is "marks" ? "SELECT path FROM marks WHERE rating <> 0 OR energy <> 0" : $"SELECT path FROM {t}"))}
                UNION SELECT path FROM playlist_entries UNION SELECT path FROM plays)
            SELECT k.path, IFNULL(m.rating, 0), IFNULL(m.energy, 0) <> 0 OR {more},
                   IFNULL(e.playlists, 0),
                   (SELECT COUNT(*) FROM plays p WHERE p.path = k.path),
                   COALESCE(p.title, i.title), COALESCE(p.artist, i.artist), COALESCE(NULLIF(a.length_ms, 0), p.duration_ms, 0), a.file_size, a.modified_utc
            FROM kept k
            LEFT JOIN marks m ON m.path = k.path
            LEFT JOIN (SELECT path, COUNT(DISTINCT playlist_id) AS playlists FROM playlist_entries GROUP BY path) e ON e.path = k.path
            LEFT JOIN analysis a ON a.path = k.path
            LEFT JOIN itunes_songs i ON i.path = k.path
            LEFT JOIN plays p ON p.id = (SELECT MAX(id) FROM plays WHERE path = k.path)
            WHERE NOT EXISTS (SELECT 1 FROM tracks t WHERE t.path = k.path)
              AND NOT EXISTS (SELECT 1 FROM server_songs s WHERE s.path = k.path)
            ORDER BY k.path;
            """;
        using var r = cmd.ExecuteReader();
        var lost = new List<LostSong>();
        while (r.Read())
        {
            string path = r.GetString(0);
            if (!Path.IsPathFullyQualified(path))
                continue;   // a song on a server, by its name there
            lost.Add(new LostSong
            {
                Path = path,
                Rating = (Rating)r.GetInt32(1),
                HasMore = r.GetBoolean(2),
                Playlists = r.GetInt32(3),
                Plays = r.GetInt32(4),
                Title = GetString(r, 5),
                Artist = GetString(r, 6),
                Length = TimeSpan.FromMilliseconds(r.GetInt64(7)),
                Version = r.IsDBNull(8) ? null : new FileVersion(r.GetInt64(8), r.GetInt64(9)),
            });
        }
        return lost;
    }

    /// <summary>
    /// What GZJam keeps for each song at <c>From</c> goes to the one at <c>To</c>, which is the same
    /// song (#490): the file it is now, or the copy the DJ keeps. Playlist entries and plays point
    /// there. Of the DJ's marks, the song at <c>To</c> keeps its own, and takes the ones it hasn't
    /// got. Neither song's file is touched, nor the index.
    /// </summary>
    public JoinedSongs JoinSongs(IReadOnlyList<(string From, string To)> songs)
    {
        var joined = new JoinedSongs();
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            using var cmd = c.CreateCommand();
            var pFrom = cmd.Parameters.Add("$from", SqliteType.Text);
            var pTo = cmd.Parameters.Add("$to", SqliteType.Text);
            foreach (var (from, to) in songs)
            {
                if (from == to)
                    continue;
                (pFrom.Value, pTo.Value) = (from, to);
                var rows = SongDataTables.SelectMany(t => RowsOf(cmd, t)).ToList();
                var listed = new List<(string, long)>();
                foreach (string table in SongListTables)
                {
                    cmd.CommandText = $"SELECT rowid FROM {table} WHERE path = $from;";
                    using (var r = cmd.ExecuteReader())
                        while (r.Read())
                            listed.Add((table, r.GetInt64(0)));
                    cmd.CommandText = $"UPDATE {table} SET path = $to WHERE path = $from;";
                    cmd.ExecuteNonQuery();
                }
                cmd.CommandText = """
                    UPDATE marks SET rating = CASE WHEN rating = 0 THEN (SELECT rating FROM marks WHERE path = $from) ELSE rating END,
                                     energy = CASE WHEN energy = 0 THEN (SELECT energy FROM marks WHERE path = $from) ELSE energy END
                    WHERE path = $to AND EXISTS (SELECT 1 FROM marks WHERE path = $from);
                    """;
                cmd.ExecuteNonQuery();
                foreach (string table in SongDataTables)
                {
                    string whole = WholeTables.Contains(table) ? $" AND NOT EXISTS (SELECT 1 FROM {table} WHERE path = $to)" : "";
                    cmd.CommandText = (whole.Length > 0
                            ? $"INSERT INTO {table} (path, {string.Join(", ", DataColumns(c, table))}) SELECT $to, {string.Join(", ", DataColumns(c, table))} FROM {table} WHERE path = $from{whole};"
                            : $"UPDATE OR IGNORE {table} SET path = $to WHERE path = $from;")
                        + $" DELETE FROM {table} WHERE path = $from;";
                    cmd.ExecuteNonQuery();
                }
                KeepVersionChoice(c, to);
                joined.Joins.Add(new JoinedSongs.Join(from, to, rows, listed));
            }
            tx.Commit();
        }
        ReadTagsAgain(songs.Select(s => s.To));   // tags edited in GZJam came along
        return joined;
    }

    /// <summary>Puts back what <see cref="JoinSongs"/> changed; plays and playlist entries added since stay where they are.</summary>
    public void PartSongs(JoinedSongs joined)
    {
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            foreach (var join in Enumerable.Reverse(joined.Joins))
            {
                using var cmd = c.CreateCommand();
                cmd.Parameters.AddWithValue("$from", join.From);
                cmd.Parameters.AddWithValue("$to", join.To);
                foreach (string table in SongDataTables)
                {
                    cmd.CommandText = $"DELETE FROM {table} WHERE path = $from OR path = $to;";
                    cmd.ExecuteNonQuery();
                }
                foreach (var row in join.Rows)
                {
                    using var insert = c.CreateCommand();
                    insert.CommandText = $"INSERT INTO {row.Table} ({string.Join(", ", row.Columns)}) VALUES ({string.Join(", ", row.Columns.Select((_, i) => $"$v{i}"))});";
                    for (int i = 0; i < row.Values.Length; i++)
                        insert.Parameters.AddWithValue($"$v{i}", row.Values[i]);
                    insert.ExecuteNonQuery();
                }
                var id = cmd.Parameters.Add("$id", SqliteType.Integer);
                foreach (var (table, rowId) in join.Listed)
                {
                    id.Value = rowId;
                    cmd.CommandText = $"UPDATE {table} SET path = $from WHERE rowid = $id AND path = $to;";
                    cmd.ExecuteNonQuery();
                }
            }
            tx.Commit();
        }
        ReadTagsAgain(joined.Joins.SelectMany(j => new[] { j.From, j.To }));
    }

    /// <summary>Both songs' rows in a table, whole.</summary>
    private static List<JoinedSongs.Row> RowsOf(SqliteCommand cmd, string table)
    {
        cmd.CommandText = $"SELECT * FROM {table} WHERE path = $from OR path = $to;";
        using var r = cmd.ExecuteReader();
        var rows = new List<JoinedSongs.Row>();
        var columns = Enumerable.Range(0, r.FieldCount).Select(r.GetName).ToList();
        while (r.Read())
        {
            var values = new object[r.FieldCount];
            r.GetValues(values);
            rows.Add(new JoinedSongs.Row(table, columns, values));
        }
        return rows;
    }
}
