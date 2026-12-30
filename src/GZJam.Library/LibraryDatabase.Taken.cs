using Microsoft.Data.Sqlite;

namespace GZJam.Library;

/// <summary>What the DJ gave some songs, said before they're deleted (#570).</summary>
/// <param name="Hearts">How many have a heart.</param>
/// <param name="InPlaylists">How many are in a playlist.</param>
/// <param name="More">How many have something else: a cue, a label, energy, EQ, or tags edited in GZJam.</param>
/// <param name="Any">How many have any of these.</param>
public readonly record struct GivenToSongs(int Hearts, int InPlaylists, int More, int Any);

/// <summary>Songs taken out of the library with all GZJam kept for them, to put back.</summary>
public sealed class TakenSongs
{
    internal List<JoinedSongs.Row> Rows { get; } = [];
}

public sealed partial class LibraryDatabase
{
    /// <summary>The tables a deleted song's rows are taken from: all it's known by but its plays, which stay in History.</summary>
    private static readonly string[] TakenTables = ["tracks", .. SongDataTables, "playlist_entries"];

    /// <summary>What the DJ gave these songs, whether the library has them or not.</summary>
    public GivenToSongs GivenTo(IReadOnlyList<string> paths)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        string more = string.Join(" OR ", GivenTables.Where(t => t is not "marks").Select(t => $"EXISTS (SELECT 1 FROM {t} WHERE path = $path)"));
        cmd.CommandText = $"""
            SELECT IFNULL((SELECT rating FROM marks WHERE path = $path), 0) = {(int)Rating.Loved},
                   EXISTS (SELECT 1 FROM playlist_entries WHERE path = $path),
                   IFNULL((SELECT energy <> 0 OR rating < 0 FROM marks WHERE path = $path), 0) OR {more};
            """;
        var path = cmd.Parameters.Add("$path", SqliteType.Text);
        int hearts = 0, playlists = 0, others = 0, any = 0;
        foreach (string song in paths)
        {
            path.Value = song;
            using var r = cmd.ExecuteReader();
            r.Read();
            var (heart, listed, other) = (r.GetBoolean(0), r.GetBoolean(1), r.GetBoolean(2));
            hearts += heart ? 1 : 0;
            playlists += listed ? 1 : 0;
            others += other ? 1 : 0;
            any += heart || listed || other ? 1 : 0;
        }
        return new GivenToSongs(hearts, playlists, others, any);
    }

    /// <summary>
    /// Songs whose files were deleted (#570): out of the library and its playlists, with what the DJ
    /// gave them, so nothing shows as missing. Their plays stay in History. What's returned puts it all back.
    /// </summary>
    public TakenSongs TakeOut(IReadOnlyList<string> paths)
    {
        var taken = new TakenSongs();
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            using var cmd = c.CreateCommand();
            var pFrom = cmd.Parameters.Add("$from", SqliteType.Text);
            var pTo = cmd.Parameters.Add("$to", SqliteType.Text);
            foreach (string path in paths)
            {
                (pFrom.Value, pTo.Value) = (path, path);
                foreach (string table in TakenTables)
                {
                    taken.Rows.AddRange(RowsOf(cmd, table));
                    cmd.CommandText = $"DELETE FROM {table} WHERE path = $from;";
                    cmd.ExecuteNonQuery();
                }
            }
            tx.Commit();
        }
        ForgetTagNames();
        return taken;
    }

    /// <summary>
    /// Puts back what <see cref="TakeOut"/> took. A song in <paramref name="gone"/>, whose file couldn't
    /// be put back, gets all but its place in the library, for when the DJ puts the file back by hand.
    /// What GZJam has for a song since then is kept.
    /// </summary>
    public void PutBack(TakenSongs taken, IReadOnlySet<string>? gone = null)
    {
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            foreach (var rows in taken.Rows.GroupBy(r => (r.Table, Path: PathOf(r))))
            {
                var (table, path) = rows.Key;
                if (table is "tracks" && gone?.Contains(path) == true)
                    continue;
                using (var there = c.CreateCommand())
                {
                    there.CommandText = $"SELECT EXISTS (SELECT 1 FROM {table} WHERE path = $path);";
                    there.Parameters.AddWithValue("$path", path);
                    if (table is not "playlist_entries" && there.ExecuteScalar() is long and not 0)
                        continue;
                }
                // Its number may be another song's by now, and a music folder, playlist or label may be gone.
                string? parent = table switch
                {
                    "tracks" => "roots WHERE id = $root_id",
                    "playlist_entries" => "playlists WHERE id = $playlist_id",
                    "track_labels" => "labels WHERE id = $label_id",
                    _ => null,
                };
                foreach (var row in rows)
                {
                    using var insert = c.CreateCommand();
                    var columns = row.Columns.Select((name, i) => (Name: name, Value: row.Values[i])).ToList();
                    foreach (var (name, value) in columns)
                        insert.Parameters.AddWithValue("$" + name, value);
                    var kept = columns.Select(k => k.Name).Where(n => n is not "id" || table is not ("tracks" or "playlist_entries")).ToList();
                    insert.CommandText = $"INSERT INTO {table} ({string.Join(", ", kept)}) SELECT {string.Join(", ", kept.Select(n => "$" + n))}"
                        + (parent is null ? ";" : $" WHERE EXISTS (SELECT 1 FROM {parent});");
                    insert.ExecuteNonQuery();
                }
            }
            tx.Commit();
        }
        ForgetTagNames();
    }

    private static string PathOf(JoinedSongs.Row row) => (string)row.Values[row.Columns.ToList().IndexOf("path")];
}
