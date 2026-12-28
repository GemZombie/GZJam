using Microsoft.Data.Sqlite;

namespace GZJam.Library;

/// <summary>
/// iTunes' names for its songs (#97), and its Grouping and Comments (#488): a file with no tags of
/// its own (a WAV, usually) takes the title, artist, album, genre, year, Grouping and Comments
/// iTunes or Music keeps for it, into its own row, so it shows, sorts and is found by them as by
/// tags. Only where the file has none, field by field: its own tags win, and so do the DJ's edits.
/// </summary>
public sealed partial class LibraryDatabase
{
    /// <summary>
    /// The fields, as <c>tracks</c>, <c>itunes_songs</c> and <see cref="SongFields"/> all name them. <c>named</c> has a
    /// bit for each, in this order: only ever add at the end.
    /// </summary>
    private static readonly string[] NameFields = ["title", "artist", "album", "genre", "year", "grouping", "comment"];

    private static string NameColumns(string table) => string.Join(", ", NameFields.Select(f => $"{table}.{f}"));

    private static object?[] NamesAt(SqliteDataReader r, int first) =>
        Enumerable.Range(first, NameFields.Length).Select(i => NameAt(r, i)).ToArray();

    /// <summary>What iTunes gave each song, as last read: which fields (<c>named</c>'s bits) and what.</summary>
    private static Dictionary<string, (int Named, object?[] Values)> ReadGivenNames(SqliteConnection c)
    {
        var given = new Dictionary<string, (int, object?[])>(StringComparer.Ordinal);
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT its.path, its.named, {NameColumns("its")} FROM itunes_songs its WHERE its.named <> 0;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            given[r.GetString(0)] = (r.GetInt32(1), NamesAt(r, 2));
        return given;
    }

    /// <summary>The fields iTunes has something in for a song, by <see cref="SongFields"/> name.</summary>
    private static HashSet<string> FieldsITunesHas(SqliteConnection c, string path)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {NameColumns("its")} FROM itunes_songs its WHERE its.path = $path;";
        cmd.Parameters.AddWithValue("$path", path);
        using var r = cmd.ExecuteReader();
        object?[] its = r.Read() ? NamesAt(r, 0) : [];
        return NameFields.Zip(its).Where(f => f.Second is not null).Select(f => f.First).ToHashSet(StringComparer.Ordinal);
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
    /// Each song iTunes has a name for: a field the file leaves empty takes iTunes' name, and one
    /// iTunes gave before (<paramref name="before"/>, as last read; null: as kept now) follows
    /// iTunes, while it's still what iTunes gave (one read from the file since stands). A field the DJ
    /// edited in GZJam is theirs, even one they emptied.
    /// </summary>
    /// <param name="forget">iTunes turned off, its names taken back.</param>
    /// <param name="justRead">
    /// Only these songs, whose tags have just been read from their files: nothing in them is iTunes' yet,
    /// so a tag that says the same as iTunes is the file's own, and stays when iTunes is turned off.
    /// </param>
    private static void GiveITunesNames(SqliteConnection c, Dictionary<string, (int Named, object?[] Values)>? before = null,
        bool forget = false, IReadOnlyList<string>? justRead = null)
    {
        if (Scalar(c, "SELECT EXISTS (SELECT 1 FROM itunes_songs);") is not (long and not 0))
            return;   // iTunes isn't on, as for most

        var changes = new List<(string Path, object?[] Values, string FileName)>();
        var named = new List<(string Path, int Named)>();
        using (var edits = EditsReader.For(c))
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = $"""
                SELECT t.path, t.file_name, its.named, {NameColumns("t")}, {NameColumns("its")}
                FROM tracks t JOIN itunes_songs its ON its.path = t.path
                WHERE (its.named <> 0 OR coalesce({NameColumns("its")}) IS NOT NULL)
                """;
            if (justRead is null)
            {
                Look(cmd);
            }
            else
            {
                cmd.CommandText += " AND t.path = $path";
                var one = cmd.Parameters.Add("$path", SqliteType.Text);
                foreach (string path in justRead)
                {
                    one.Value = path;
                    Look(cmd);
                }
            }

            void Look(SqliteCommand songs)
            {
                using var r = songs.ExecuteReader();
                while (r.Read())
                {
                    string path = r.GetString(0);
                    int kept = r.GetInt32(2), wasNamed = justRead is null ? kept : 0;
                    object?[] values = NamesAt(r, 3), its = NamesAt(r, 3 + NameFields.Length), prev = its;
                    if (before is not null)
                        (wasNamed, prev) = before.TryGetValue(path, out var had) ? had : (0, its);
                    Dictionary<string, string?>? edited = null;
                    int nowNamed = 0;
                    bool differs = false;
                    for (int i = 0; i < NameFields.Length; i++)
                    {
                        bool ours = (wasNamed & (1 << i)) != 0 && Equals(values[i], prev[i]);
                        if (values[i] is not null && !ours)
                            continue;   // the file's own: it stands
                        object? mine = forget ? null : its[i];
                        if (values[i] is null && mine is null)
                            continue;
                        if (edits is not null && (edited ??= edits.Read(path)).ContainsKey(NameFields[i]))
                            continue;   // the DJ's edit, even to nothing
                        differs |= !Equals(values[i], mine);
                        values[i] = mine;
                        if (mine is not null)
                            nowNamed |= 1 << i;
                    }
                    if (differs)
                        changes.Add((path, values, r.GetString(1)));
                    if (nowNamed != kept)
                        named.Add((path, nowNamed));
                }
            }
        }

        if (changes.Count > 0)
        {
            using var update = c.CreateCommand();
            update.CommandText = $"""
                UPDATE tracks SET {string.Join(", ", NameFields.Select(f => $"{f} = ${f}"))}, version_key = {VersionKeyOf("$path", "$key")}
                WHERE path = $path;
                """;
            foreach (string name in NameFields.Select(f => "$" + f).Append("$path").Append("$key"))
                update.Parameters.Add(new SqliteParameter(name, null));
            foreach (var (path, values, fileName) in changes)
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
