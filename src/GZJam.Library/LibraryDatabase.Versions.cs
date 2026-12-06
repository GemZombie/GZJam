using Microsoft.Data.Sqlite;

namespace GZJam.Library;

/// <summary>
/// What the DJ chose about a song's versions (#9): <paramref name="GroupKey"/>, the versions it's
/// with when they split it off or joined it to others (null: as its title and artist match), and
/// whether it's the version to play first.
/// </summary>
public sealed record VersionChoice(string? GroupKey, bool First);

/// <summary>Versions of the same song (#9): see <see cref="SongVersions"/>.</summary>
public sealed partial class LibraryDatabase
{
    /// <summary>SQL for a song's version key: the DJ's own group if they chose one, otherwise <paramref name="matched"/>.</summary>
    private static string VersionKeyOf(string path, string matched) =>
        $"COALESCE((SELECT group_key FROM song_versions WHERE path = {path}), {matched})";

    /// <summary>
    /// Brings every song's version key up to date: as its title and artist match, or as the DJ
    /// chose. Run as the library opens, so the songs an upgrade finds get theirs, and so do songs
    /// an older GZJam read or edited, which leaves the key as it was. Returns how many changed.
    /// </summary>
    public int RefreshVersionKeys()
    {
        using var c = Open();
        var chosen = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT path, group_key FROM song_versions WHERE group_key IS NOT NULL;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                chosen[r.GetString(0)] = r.GetString(1);
        }

        var changes = new List<(long Id, string? Key)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT id, path, title, artist, file_name, version_key FROM tracks;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                string? key = chosen.TryGetValue(r.GetString(1), out string? own)
                    ? own
                    : SongVersions.Key(GetString(r, 2), GetString(r, 3), r.GetString(4));
                if (!string.Equals(key, GetString(r, 5), StringComparison.Ordinal))
                    changes.Add((r.GetInt64(0), key));
            }
        }
        if (changes.Count == 0)
            return 0;

        using var tx = c.BeginTransaction();
        using (var update = c.CreateCommand())
        {
            update.CommandText = "UPDATE tracks SET version_key = $key WHERE id = $id;";
            var id = update.Parameters.Add("$id", SqliteType.Integer);
            var key = update.Parameters.Add("$key", SqliteType.Text);
            foreach (var change in changes)
            {
                id.Value = change.Id;
                key.Value = Db(change.Key);
                update.ExecuteNonQuery();
            }
        }
        tx.Commit();
        return changes.Count;
    }

    /// <summary>
    /// Every version of a song in the library, by its <see cref="Track.VersionKey"/>: the one to
    /// play first, then the most played, then a hearted one, then in folder order.
    /// </summary>
    public IReadOnlyList<Track> VersionsOf(string versionKey)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"""
            SELECT {OneTrackColumns} FROM tracks t {OneTrackJoins}
            WHERE t.version_key = $key
            ORDER BY IFNULL(sv.first, 0) DESC, play_count DESC, IFNULL(m.rating, 0) = {(int)Rating.Loved} DESC,
                     t.folder COLLATE NOCASE, t.file_name COLLATE NOCASE;
            """;
        cmd.Parameters.AddWithValue("$key", versionKey);
        using var r = cmd.ExecuteReader();
        var ordinals = new TrackOrdinals(r);
        var versions = new List<Track>();
        while (r.Read())
            versions.Add(ReadTrack(r, ordinals));
        return versions;
    }

    /// <summary>How many versions each of these songs has, by <see cref="Track.VersionKey"/>: those with none are left out.</summary>
    public Dictionary<string, int> VersionCounts(IEnumerable<string> versionKeys)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM tracks WHERE version_key = $key;";
        var key = cmd.Parameters.Add("$key", SqliteType.Text);
        foreach (string k in versionKeys.Distinct(StringComparer.Ordinal))
        {
            key.Value = k;
            if (Convert.ToInt32(cmd.ExecuteScalar()) is > 0 and var n)
                counts[k] = n;
        }
        return counts;
    }

    /// <summary>What the DJ chose about a song's versions, or null if nothing (as matched, none first).</summary>
    public VersionChoice? VersionChoiceOf(string path)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT group_key, first FROM song_versions WHERE path = $path;";
        cmd.Parameters.AddWithValue("$path", path);
        using var r = cmd.ExecuteReader();
        return r.Read() ? new VersionChoice(GetString(r, 0), r.GetInt64(1) != 0) : null;
    }

    /// <summary>
    /// "Not a version of this": the song on its own, whatever its title and artist say. Returns
    /// what was chosen before, for Undo (<see cref="SetVersionChoice"/>).
    /// </summary>
    public VersionChoice? SplitVersion(string path)
    {
        VersionChoice? before = VersionChoiceOf(path);
        SetVersionChoice(path, new VersionChoice(SongVersions.Alone(path), First: false));
        return before;
    }

    /// <summary>
    /// "Versions of…": the song joins <paramref name="toPath"/>'s versions, for songs the match
    /// missed (a misspelled title). A song with no versions of its own (no title or artist) is
    /// given a group of its own first. Returns what was chosen before, for Undo.
    /// </summary>
    public VersionChoice? JoinVersion(string path, string toPath)
    {
        VersionChoice? before = VersionChoiceOf(path);
        string? key = KeyAt(toPath);
        if (key is null)
        {
            key = SongVersions.Alone(toPath);
            VersionChoice? theirs = VersionChoiceOf(toPath);
            SetVersionChoice(toPath, new VersionChoice(key, theirs?.First ?? false));
        }
        SetVersionChoice(path, new VersionChoice(key, before?.First ?? false));
        return before;
    }

    /// <summary>
    /// "Play this version first": the version on the song's row, ahead of the most played. Any
    /// other version that was first no longer is. Returns what was chosen before, for Undo.
    /// </summary>
    public VersionChoice? SetFirstVersion(string path)
    {
        VersionChoice? before = VersionChoiceOf(path);
        SetVersionChoice(path, new VersionChoice(before?.GroupKey, First: true));
        return before;
    }

    /// <summary>
    /// Sets what the DJ chose about a song's versions (null: nothing, as its title and artist
    /// match), and its version key to suit. First, it's the only first among its versions.
    /// </summary>
    public void SetVersionChoice(string path, VersionChoice? choice)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Parameters.AddWithValue("$path", path);
        if (choice is null or { GroupKey: null, First: false })
        {
            cmd.CommandText = "DELETE FROM song_versions WHERE path = $path;";
        }
        else
        {
            cmd.CommandText = """
                INSERT INTO song_versions (path, group_key, first) VALUES ($path, $group, $first)
                ON CONFLICT(path) DO UPDATE SET group_key = excluded.group_key, first = excluded.first;
                """;
            cmd.Parameters.AddWithValue("$group", Db(choice.GroupKey));
            cmd.Parameters.AddWithValue("$first", choice.First ? 1 : 0);
        }
        cmd.ExecuteNonQuery();

        string? key = choice?.GroupKey ?? MatchedKey(c, path);
        cmd.Parameters.Clear();
        cmd.CommandText = "UPDATE tracks SET version_key = $key WHERE path = $path;";
        cmd.Parameters.AddWithValue("$path", path);
        cmd.Parameters.AddWithValue("$key", Db(key));
        cmd.ExecuteNonQuery();

        if (choice is { First: true } && key is not null)
        {
            // One first among a song's versions; a row left choosing nothing goes.
            cmd.CommandText = """
                UPDATE song_versions SET first = 0
                WHERE path <> $path AND first <> 0 AND path IN (SELECT path FROM tracks WHERE version_key = $key);
                DELETE FROM song_versions WHERE group_key IS NULL AND first = 0;
                """;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>A song's version key as the library has it now.</summary>
    private string? KeyAt(string path)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT version_key FROM tracks WHERE path = $path;";
        cmd.Parameters.AddWithValue("$path", path);
        return cmd.ExecuteScalar() as string;
    }

    /// <summary>A song's version key by its title and artist alone, as <see cref="SongVersions.Key"/> matches them.</summary>
    private static string? MatchedKey(SqliteConnection c, string path)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT title, artist, file_name FROM tracks WHERE path = $path;";
        cmd.Parameters.AddWithValue("$path", path);
        using var r = cmd.ExecuteReader();
        return r.Read() ? SongVersions.Key(GetString(r, 0), GetString(r, 1), r.GetString(2)) : null;
    }

    /// <summary>A song moved or copied with the DJ's choice about its versions: its key follows the choice.</summary>
    private static void KeepVersionChoice(SqliteConnection c, string path)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            UPDATE tracks SET version_key = (SELECT group_key FROM song_versions WHERE path = $path)
            WHERE path = $path AND EXISTS (SELECT 1 FROM song_versions WHERE path = $path AND group_key IS NOT NULL);
            """;
        cmd.Parameters.AddWithValue("$path", path);
        cmd.ExecuteNonQuery();
    }
}
