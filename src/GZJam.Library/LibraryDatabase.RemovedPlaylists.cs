using Microsoft.Data.Sqlite;

namespace GZJam.Library;

/// <summary>Playlists and folders of them that were deleted (#596), with what's needed to put them back as they were.</summary>
public sealed class RemovedPlaylists
{
    internal List<(long Id, long? Parent, string Name)> Folders { get; init; } = [];

    internal List<Removed> Playlists { get; init; } = [];

    public IReadOnlyCollection<long> Ids => Playlists.Select(p => p.Id).ToList();

    /// <param name="Kept">The server playlists it was the copy of.</param>
    /// <param name="Sent">The servers it was sent to, and what it is there.</param>
    internal sealed record Removed(long Id, string Name, long? Folder, string? Search, string? SearchIn, IReadOnlyList<string> Songs,
        IReadOnlyList<(long Server, string Kind, string Remote)> Kept, IReadOnlyList<(long Server, string Remote)> Sent);
}

public sealed partial class LibraryDatabase
{
    /// <summary>Deletes a playlist, as <see cref="DeletePlaylist"/> does. What it returns puts it back.</summary>
    public RemovedPlaylists RemovePlaylist(long id)
    {
        using var c = Open();
        using var transaction = c.BeginTransaction();
        var removed = new RemovedPlaylists { Playlists = ReadWhole(c, "id = $id", id) };
        Change(c, "DELETE FROM playlists WHERE id = $id;", ("$id", id));
        transaction.Commit();
        return removed;
    }

    /// <summary>Deletes a folder with everything in it, as <see cref="DeletePlaylistFolder"/> does. What it returns puts it all back.</summary>
    public RemovedPlaylists RemovePlaylistFolder(long id)
    {
        using var c = Open();
        using var transaction = c.BeginTransaction();
        var all = ReadFolders(c).ToLookup(f => f.ParentId);
        // From the folder down, each before those in it.
        var folders = all.SelectMany(f => f).Where(f => f.Id == id).ToList();
        for (int i = 0; i < folders.Count; i++)
            folders.AddRange(all[folders[i].Id].Where(f => folders.All(have => have.Id != f.Id)));
        var removed = new RemovedPlaylists { Folders = folders, Playlists = folders.SelectMany(f => ReadWhole(c, "folder_id = $id", f.Id)).ToList() };
        Change(c, "DELETE FROM playlist_folders WHERE id = $id;", ("$id", id));
        transaction.Commit();
        return removed;
    }

    /// <summary>
    /// Puts back what was deleted, where it was and under the number it had, which GZJam's queue and
    /// GZCrate's keys may know it by. A name or number taken since gets another; a folder gone since, the top.
    /// </summary>
    public void PutBack(RemovedPlaylists removed)
    {
        using var c = Open();
        using var transaction = c.BeginTransaction();
        var folders = ReadFolders(c).Select(f => f.Id).ToHashSet();
        var now = new Dictionary<long, long>();
        long? Where(long? folder) => folder is not { } f ? null : now.TryGetValue(f, out long other) ? other : folders.Contains(f) ? f : null;
        foreach (var (id, parent, name) in removed.Folders)
        {
            long? into = Where(parent);
            now[id] = Insert(c, "INSERT INTO playlist_folders (id, parent_id, name) VALUES ($id, $parent, $name);", Free(c, "playlist_folders", id),
                ("$parent", into), ("$name", UniqueFolderName(c, name, into, except: null)));
        }
        foreach (var playlist in removed.Playlists)
        {
            long? into = Where(playlist.Folder);
            long id = Insert(c, "INSERT INTO playlists (id, name, folder_id, search, search_in) VALUES ($id, $name, $folder, $search, $in);", Free(c, "playlists", playlist.Id),
                ("$name", UniqueName(c, playlist.Name, except: null, into)), ("$folder", into), ("$search", playlist.Search), ("$in", playlist.SearchIn));
            WriteEntries(c, id, playlist.Songs.Select(s => (0L, s)).ToList());
            foreach (var (server, kind, remote) in playlist.Kept)
                Change(c, "UPDATE server_choices SET playlist_id = $id WHERE server_id = $server AND kind = $kind AND remote_id = $remote AND playlist_id IS NULL;",
                    ("$id", id), ("$server", server), ("$kind", kind), ("$remote", remote));
            foreach (var (server, remote) in playlist.Sent)
                Change(c, "INSERT OR IGNORE INTO server_sent_playlists (playlist_id, server_id, remote_id) SELECT $id, id, $remote FROM servers WHERE id = $server;",
                    ("$id", id), ("$server", server), ("$remote", remote));
        }
        transaction.Commit();
    }

    /// <summary>Puts a playlist's entries in this order. Those not named stay behind them, as they were.</summary>
    public void OrderPlaylist(long id, IReadOnlyList<long> entryIds)
    {
        using var c = Open();
        using var transaction = c.BeginTransaction();
        var entries = ReadEntries(c, id);
        var by = entries.ToDictionary(e => e.EntryId);
        var first = entryIds.Distinct().Where(by.ContainsKey).ToList();
        WriteEntries(c, id, [.. first.Select(e => by[e]), .. entries.Where(e => !first.Contains(e.EntryId))]);
        transaction.Commit();
    }

    private static List<RemovedPlaylists.Removed> ReadWhole(SqliteConnection c, string where, long id)
    {
        var playlists = Read(c, $"SELECT id, name, folder_id, search, search_in FROM playlists WHERE {where};", id,
            r => (Id: r.GetInt64(0), Name: r.GetString(1), Folder: r.IsDBNull(2) ? (long?)null : r.GetInt64(2), Search: r.IsDBNull(3) ? null : r.GetString(3), In: r.IsDBNull(4) ? null : r.GetString(4)));
        return playlists.Select(p => new RemovedPlaylists.Removed(p.Id, p.Name, p.Folder, p.Search, p.In, ReadEntries(c, p.Id).Select(e => e.Path).ToList(),
            Read(c, "SELECT server_id, kind, remote_id FROM server_choices WHERE playlist_id = $id;", p.Id, r => (r.GetInt64(0), r.GetString(1), r.GetString(2))),
            Read(c, "SELECT server_id, remote_id FROM server_sent_playlists WHERE playlist_id = $id;", p.Id, r => (r.GetInt64(0), r.GetString(1))))).ToList();
    }

    private static List<T> Read<T>(SqliteConnection c, string sql, long id, Func<SqliteDataReader, T> row)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        var rows = new List<T>();
        while (r.Read())
            rows.Add(row(r));
        return rows;
    }

    /// <summary>The number, or null if another has it now.</summary>
    private static long? Free(SqliteConnection c, string table, long id) =>
        Read(c, $"SELECT 1 FROM {table} WHERE id = $id;", id, _ => true).Count == 0 ? id : null;

    private static long Insert(SqliteConnection c, string sql, long? id, params (string Name, object? Value)[] values)
    {
        Change(c, sql, [("$id", id), .. values]);
        using var last = c.CreateCommand();
        last.CommandText = "SELECT last_insert_rowid();";
        return (long)last.ExecuteScalar()!;
    }

    private static void Change(SqliteConnection c, string sql, params (string Name, object? Value)[] values)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in values)
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }
}
