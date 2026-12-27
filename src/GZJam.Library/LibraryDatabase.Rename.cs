using Microsoft.Data.Sqlite;

namespace GZJam.Library;

/// <summary>
/// Songs renamed or moved within their music folder by GZCrate (#332): the index follows at once,
/// with no scan, and so does everything kept by a song's path.
/// </summary>
public sealed partial class LibraryDatabase
{
    /// <summary>
    /// Each song at <c>From</c> is now the file at <c>To</c>, in the same music folder: its row in
    /// the index takes the new path, folder and file name, and its hearts, cues, labels, EQ,
    /// analysis, playlist entries, plays and the rest go with it. A song that isn't in the index,
    /// or whose new path is outside its music folder, is left out. Returns how many followed.
    /// </summary>
    public int RenameSongFiles(IReadOnlyList<(string From, string To)> renames)
    {
        var roots = GetRoots().ToDictionary(r => r.Id, r => r.Path);
        using var c = Open();
        using var tx = c.BeginTransaction();
        int renamed = 0;
        foreach (var (from, to) in renames)
        {
            long rootId;
            using (var find = c.CreateCommand())
            {
                find.CommandText = "SELECT root_id FROM tracks WHERE path = $from;";
                find.Parameters.AddWithValue("$from", from);
                if (find.ExecuteScalar() is not long id)
                    continue;
                rootId = id;
            }
            if (!roots.TryGetValue(rootId, out string? rootPath) || !LibraryScanner.IsInside(to, rootPath))
                continue;

            using var cmd = c.CreateCommand();
            cmd.Parameters.AddWithValue("$from", from);
            cmd.Parameters.AddWithValue("$to", to);
            cmd.Parameters.AddWithValue("$folder", TagReader.RelativeFolder(rootPath, Path.GetDirectoryName(to)!));
            cmd.Parameters.AddWithValue("$name", Path.GetFileName(to));
            cmd.CommandText = "DELETE FROM tracks WHERE path = $to AND path <> $from;"
                + " UPDATE tracks SET path = $to, folder = $folder, file_name = $name WHERE path = $from;";
            cmd.ExecuteNonQuery();
            foreach (string table in SongDataTables)
            {
                cmd.CommandText = $"DELETE FROM {table} WHERE path = $to AND path <> $from; UPDATE {table} SET path = $to WHERE path = $from;";
                cmd.ExecuteNonQuery();
            }
            foreach (string table in SongListTables)
            {
                cmd.CommandText = $"UPDATE {table} SET path = $to WHERE path = $from;";
                cmd.ExecuteNonQuery();
            }
            renamed++;
        }
        tx.Commit();
        return renamed;
    }

    /// <summary>
    /// Of these files, the ones GZJam keeps something for that would be missed: a heart, a cue, a
    /// playlist entry, a play. A song outside the music folders can have those too, from Files or a
    /// USB stick, and a move has to take them along (#515).
    /// </summary>
    public IReadOnlyList<string> KeptFor(IReadOnlyList<string> paths)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT " + string.Join(" OR ", MovedTables.Where(t => t is not "analysis").Select(t => $"EXISTS (SELECT 1 FROM {t} WHERE path = $path)")) + ";";
        var path = cmd.Parameters.Add("$path", SqliteType.Text);
        return paths.Where(p =>
        {
            path.Value = p;
            return cmd.ExecuteScalar() is long and not 0;
        }).ToList();
    }
}
