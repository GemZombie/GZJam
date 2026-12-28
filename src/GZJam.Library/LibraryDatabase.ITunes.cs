using Microsoft.Data.Sqlite;

namespace GZJam.Library;

/// <summary>What reading an iTunes or Music library found (#97).</summary>
/// <param name="Songs">Its songs that are files on this computer.</param>
/// <param name="InLibrary">How many of them are in GZJam's music folders.</param>
/// <param name="OutsideFolders">
/// Folders holding its other songs, outermost only, most songs first (iTunes' Media folder for all
/// of its own): for offering to add them to GZJam's music folders.
/// </param>
/// <param name="Protected">Copy-protected purchases (.m4p), which can't be played outside iTunes.</param>
/// <param name="Playlists">Its playlists (not folders).</param>
/// <param name="Hearts">Songs given a ♥ or broken heart from their stars this time.</param>
/// <param name="Bpms">Songs given iTunes' BPM this time.</param>
public sealed record ITunesSync(int Songs, int InLibrary, IReadOnlyList<string> OutsideFolders, int Protected, int Playlists, int Hearts, int Bpms);

/// <summary>Which iTunes or Music library file was last read, and how it was then.</summary>
public sealed record ITunesLibraryStamp(string File, long FileSize, DateTime ModifiedUtc, string? MusicFolder, DateTime ReadUtc);

public sealed partial class LibraryDatabase
{
    // ───────────── An iTunes or Music library (#97) ─────────────

    /// <summary>The library file last read, if any: to tell whether it has changed since.</summary>
    public ITunesLibraryStamp? GetITunesStamp()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT file, file_size, modified_utc, music_folder, read_utc FROM itunes_library WHERE id = 1;";
        using var r = cmd.ExecuteReader();
        return r.Read()
            ? new ITunesLibraryStamp(r.GetString(0), r.GetInt64(1), new DateTime(r.GetInt64(2), DateTimeKind.Utc),
                r.IsDBNull(3) ? null : r.GetString(3), new DateTime(r.GetInt64(4), DateTimeKind.Utc))
            : null;
    }

    /// <summary>
    /// Takes in the iTunes or Music library read from <paramref name="file"/>, in place of the one
    /// read before: its songs' plays, its playlists, and, kept in step, a heart from its stars
    /// (4-5 ♥, 1-2 broken heart, as for Mixxx's) and its typed BPM as the song's own. A heart or BPM
    /// the DJ set in GZJam always stands: iTunes' only fills in, and follows changes in iTunes only
    /// while the DJ leaves what it gave alone. Nothing is written to iTunes.
    /// </summary>
    public ITunesSync SyncITunes(ITunesLibrary library, FileInfo file, DateTime nowUtc) =>
        SyncITunes(library, file.FullName, file.Length, file.LastWriteTimeUtc, nowUtc);

    /// <summary>As above, for a library read from <paramref name="source"/>, as it was at that size and time.</summary>
    public ITunesSync SyncITunes(ITunesLibrary library, string source, long size, DateTime modifiedUtc, DateTime nowUtc)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();

        // Each song by the path GZJam knows it by: on Windows and the Mac, iTunes may spell a
        // folder's case differently, and an accent may be one character or a letter and a mark
        // (the Mac keeps names either way).
        var comparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var known = new Dictionary<string, string>(comparer);
        foreach (string path in Strings(c, "SELECT path FROM tracks;"))
        {
            known.TryAdd(path, path);
            known.TryAdd(Composed(path), path);
        }
        var given = new Dictionary<string, (int Rating, double? Bpm)>(StringComparer.Ordinal);
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT path, given_rating, given_bpm FROM itunes_songs;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                given[r.GetString(0)] = (r.GetInt32(1), r.IsDBNull(2) ? null : r.GetDouble(2));
        }
        var ratings = new Dictionary<string, int>(StringComparer.Ordinal);
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT path, rating FROM marks WHERE rating <> 0;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                ratings[r.GetString(0)] = r.GetInt32(1);
        }
        var bpms = new Dictionary<string, double>(StringComparer.Ordinal);
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT path, bpm FROM manual_bpm;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                bpms[r.GetString(0)] = r.GetDouble(1);
        }

        var givenNames = ReadGivenNames(c);
        Execute(c, "DELETE FROM itunes_songs;");
        using var insert = c.CreateCommand();
        insert.CommandText = """
            INSERT OR IGNORE INTO itunes_songs (path, song_id, stars, play_count, last_played, bpm, protected, given_rating, given_bpm,
                title, artist, album, genre, year, grouping, comment)
            VALUES ($path, $id, $stars, $plays, $last, $bpm, $protected, $givenRating, $givenBpm, $title, $artist, $album, $genre, $year,
                $grouping, $comment);
            """;
        string[] names = ["$path", "$id", "$stars", "$plays", "$last", "$bpm", "$protected", "$givenRating", "$givenBpm",
            "$title", "$artist", "$album", "$genre", "$year", "$grouping", "$comment"];
        foreach (string name in names)
            insert.Parameters.Add(new SqliteParameter(name, null));
        using var rate = c.CreateCommand();
        rate.CommandText = """
            INSERT INTO marks (path, rating) VALUES ($path, $rating) ON CONFLICT(path) DO UPDATE SET rating = excluded.rating;
            DELETE FROM marks WHERE path = $path AND rating = 0 AND energy = 0;
            """;
        rate.Parameters.Add(new SqliteParameter("$path", null));
        rate.Parameters.Add(new SqliteParameter("$rating", null));
        using var setBpm = c.CreateCommand();
        setBpm.CommandText = "INSERT INTO manual_bpm (path, bpm) VALUES ($path, $bpm) ON CONFLICT(path) DO UPDATE SET bpm = excluded.bpm;";
        setBpm.Parameters.Add(new SqliteParameter("$path", null));
        setBpm.Parameters.Add(new SqliteParameter("$bpm", null));
        using var clearBpm = c.CreateCommand();
        clearBpm.CommandText = "DELETE FROM manual_bpm WHERE path = $path;";
        clearBpm.Parameters.Add(new SqliteParameter("$path", null));

        var paths = new Dictionary<int, string>();
        var outside = new List<string>();
        int inLibrary = 0, locked = 0, hearts = 0, typed = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (ITunesSong song in library.Songs)
        {
            string path = known.TryGetValue(song.Path, out string? mine) || known.TryGetValue(Composed(song.Path), out mine) ? mine : song.Path;
            paths[song.Id] = path;
            if (!seen.Add(path))
                continue;   // the same file twice in iTunes: the first stands
            if (mine is not null)
                inLibrary++;
            else if (!song.Protected)
                outside.Add(path);
            if (song.Protected)
                locked++;

            // A heart from the stars, while the DJ's heart is still the one iTunes gave.
            (int givenRating, double? givenBpm) = given.GetValueOrDefault(path);
            int rating = ratings.GetValueOrDefault(path);
            int fromStars = (int)FileRatings.RatingFromStars(song.Stars ?? 0);
            if (rating == givenRating)
            {
                if (fromStars != rating)
                {
                    rate.Parameters["$path"].Value = path;
                    rate.Parameters["$rating"].Value = fromStars;
                    rate.ExecuteNonQuery();
                    hearts++;
                }
                givenRating = fromStars;
            }

            // The typed BPM, the same way.
            double? bpm = bpms.TryGetValue(path, out double b) ? b : null;
            if (SameBpm(bpm, givenBpm))
            {
                double? fromITunes = song.Bpm;
                if (!SameBpm(bpm, fromITunes))
                {
                    var cmd = fromITunes is null ? clearBpm : setBpm;
                    cmd.Parameters["$path"].Value = path;
                    if (fromITunes is { } value)
                        setBpm.Parameters["$bpm"].Value = value;
                    cmd.ExecuteNonQuery();
                    if (fromITunes is not null)
                        typed++;
                }
                givenBpm = fromITunes;
            }

            ITunesNames? n = song.Names;
            object?[] values = [path, song.Id, song.Stars, song.PlayCount, song.LastPlayedUtc?.Ticks, song.Bpm,
                song.Protected ? 1 : 0, givenRating, givenBpm, Named(n?.Title), Named(n?.Artist), Named(n?.Album), Named(n?.Genre), n?.Year,
                Named(n?.Grouping), Named(n?.Comment) is { } comment && !TagReader.IsJunkComment(comment) ? comment : null];
            for (int i = 0; i < names.Length; i++)
                insert.Parameters[names[i]].Value = values[i] ?? DBNull.Value;
            insert.ExecuteNonQuery();
        }

        long? root;
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT folder_id FROM itunes_library WHERE id = 1;";
            root = cmd.ExecuteScalar() as long?;
        }
        GiveITunesNames(c, before: givenNames);   // its names for files with none of their own
        root = SyncITunesPlaylists(c, library.Playlists, paths, root);
        int playlists = library.Playlists.Count(p => p.Kind != ITunesPlaylistKind.Folder);

        using (var stamp = c.CreateCommand())
        {
            stamp.CommandText = """
                INSERT OR REPLACE INTO itunes_library (id, file, file_size, modified_utc, music_folder, read_utc, folder_id)
                VALUES (1, $file, $size, $modified, $folder, $now, $root);
                """;
            stamp.Parameters.AddWithValue("$file", source);
            stamp.Parameters.AddWithValue("$size", size);
            stamp.Parameters.AddWithValue("$modified", modifiedUtc.Ticks);
            stamp.Parameters.AddWithValue("$folder", (object?)library.MusicFolder ?? DBNull.Value);
            stamp.Parameters.AddWithValue("$now", nowUtc.Ticks);
            stamp.Parameters.AddWithValue("$root", (object?)root ?? DBNull.Value);
            stamp.ExecuteNonQuery();
        }
        tx.Commit();
        return new ITunesSync(seen.Count, inLibrary, OutermostFolders(outside, library.MusicFolder, comparer), locked, playlists, hearts, typed);
    }

    private static string? Named(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    /// <summary>
    /// Turns the iTunes or Music library off: its plays, playlists and names go (a folder of them stays if
    /// the DJ put a playlist of their own in it). Hearts and BPMs it gave stay, as the DJ's own now:
    /// they may have played by them.
    /// </summary>
    public void ForgetITunes()
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        long? root;
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT folder_id FROM itunes_library WHERE id = 1;";
            root = cmd.ExecuteScalar() as long?;
        }
        SyncITunesPlaylists(c, [], new Dictionary<int, string>(), root, keepRoot: false);
        GiveITunesNames(c, forget: true);   // its names go: the files' own, or none, again
        Execute(c, "DELETE FROM itunes_songs; DELETE FROM itunes_playlists; DELETE FROM itunes_library;");
        tx.Commit();
    }

    /// <summary>The name of the folder iTunes' playlists go in.</summary>
    public const string ITunesFolderName = "iTunes";

    /// <summary>How many of the songs iTunes or Music has are in the library (#97).</summary>
    public int CountITunesSongs()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM tracks t JOIN itunes_songs its ON its.path = t.path;";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// <summary>The folder iTunes' playlists are in, while it's on and has been read.</summary>
    public long? GetITunesFolder()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT folder_id FROM itunes_library WHERE id = 1;";
        return cmd.ExecuteScalar() as long?;
    }

    /// <summary>
    /// Makes GZJam's playlists and folders, in the folder <paramref name="root"/> (made again if it's
    /// gone), match iTunes' <paramref name="playlists"/>: each keeps its GZJam playlist from one
    /// reading to the next, renamed, moved and its songs changed as in iTunes; those gone from
    /// iTunes go. Returns the folder they're in (null with <paramref name="keepRoot"/> off: it went).
    /// </summary>
    private static long? SyncITunesPlaylists(SqliteConnection c, IReadOnlyList<ITunesPlaylist> playlists,
        IReadOnlyDictionary<int, string> paths, long? root, bool keepRoot = true)
    {
        var old = new Dictionary<string, (long GzId, ITunesPlaylistKind Kind)>(StringComparer.Ordinal);
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT id, gz_id, kind FROM itunes_playlists;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                old[r.GetString(0)] = (r.GetInt64(1), (ITunesPlaylistKind)r.GetInt32(2));
        }
        var folderIds = ReadFolders(c).Select(f => f.Id).ToHashSet();
        var playlistIds = new HashSet<long>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT id FROM playlists;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                playlistIds.Add(r.GetInt64(0));
        }

        if (keepRoot && (root is null || !folderIds.Contains(root.Value)))
        {
            root = InsertFolder(c, ITunesFolderName, null);
            folderIds.Add(root.Value);
        }

        var byId = new Dictionary<string, ITunesPlaylist>(StringComparer.Ordinal);
        foreach (ITunesPlaylist p in playlists)
            byId.TryAdd(p.Id, p);
        var made = new Dictionary<string, (long GzId, ITunesPlaylistKind Kind)>(StringComparer.Ordinal);

        long? FolderOf(string? parentId, int depth) =>
            parentId is not null && depth < 64 && byId.TryGetValue(parentId, out var parent) && parent.Kind == ITunesPlaylistKind.Folder
                ? Folder(parent, depth + 1)
                : root;

        long Folder(ITunesPlaylist p, int depth)
        {
            if (made.TryGetValue(p.Id, out var done))
                return done.GzId;
            long? parent = FolderOf(p.ParentId, depth);
            long id;
            if (old.TryGetValue(p.Id, out var was) && was.Kind == ITunesPlaylistKind.Folder && folderIds.Contains(was.GzId))
            {
                id = was.GzId;
                using var cmd = c.CreateCommand();
                cmd.CommandText = "UPDATE playlist_folders SET parent_id = $parent, name = $name WHERE id = $id AND (parent_id IS NOT $parent OR name IS NOT $name);";
                cmd.Parameters.AddWithValue("$parent", (object?)parent ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$name", UniqueFolderName(c, p.Name, parent, except: id));
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
            else
            {
                id = InsertFolder(c, p.Name, parent);
            }
            folderIds.Add(id);
            made[p.Id] = (id, ITunesPlaylistKind.Folder);
            return id;
        }

        foreach (ITunesPlaylist p in byId.Values)
        {
            if (p.Kind == ITunesPlaylistKind.Folder)
            {
                Folder(p, 0);
                continue;
            }
            long? folder = FolderOf(p.ParentId, 0);
            long id;
            if (old.TryGetValue(p.Id, out var was) && was.Kind != ITunesPlaylistKind.Folder && playlistIds.Contains(was.GzId))
            {
                id = was.GzId;
                using var cmd = c.CreateCommand();
                cmd.CommandText = "UPDATE playlists SET folder_id = $folder, name = $name WHERE id = $id AND (folder_id IS NOT $folder OR name IS NOT $name);";
                cmd.Parameters.AddWithValue("$folder", (object?)folder ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$name", UniqueName(c, p.Name, except: id, folder));
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
            else
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = "INSERT INTO playlists (name, folder_id) VALUES ($name, $folder); SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$name", UniqueName(c, p.Name, except: null, folder));
                cmd.Parameters.AddWithValue("$folder", (object?)folder ?? DBNull.Value);
                id = (long)cmd.ExecuteScalar()!;
            }
            made[p.Id] = (id, p.Kind);

            // Its songs, written only if they changed: otherwise its entries stay as they are.
            var songs = p.SongIds.Select(s => paths.GetValueOrDefault(s)).OfType<string>().ToList();
            if (!ReadEntries(c, id).Select(e => e.Path).SequenceEqual(songs, StringComparer.Ordinal))
                WriteEntries(c, id, songs.Select(s => (0L, s)).ToList());
        }

        // Those gone from iTunes: playlists, then folders from the innermost out, each only once
        // it's empty (a playlist of the DJ's own put in one keeps it).
        foreach (var (key, (gzId, kind)) in old)
        {
            if (kind != ITunesPlaylistKind.Folder && !made.ContainsKey(key))
                ExecuteWith(c, "DELETE FROM playlists WHERE id = $id;", gzId);
        }
        var goneFolders = old.Where(o => o.Value.Kind == ITunesPlaylistKind.Folder && !made.ContainsKey(o.Key)).Select(o => o.Value.GzId).ToList();
        if (!keepRoot && root is { } top)
            goneFolders.Add(top);
        for (bool removed = true; removed && goneFolders.Count > 0; )
        {
            removed = false;
            foreach (long id in goneFolders.ToList())
            {
                int deleted = ExecuteWith(c, """
                    DELETE FROM playlist_folders WHERE id = $id
                        AND NOT EXISTS (SELECT 1 FROM playlists WHERE folder_id = $id)
                        AND NOT EXISTS (SELECT 1 FROM playlist_folders WHERE parent_id = $id);
                    """, id);
                if (deleted > 0 || !folderIds.Contains(id))
                {
                    goneFolders.Remove(id);
                    removed = true;
                }
            }
        }

        Execute(c, "DELETE FROM itunes_playlists;");
        using var insert = c.CreateCommand();
        insert.CommandText = "INSERT INTO itunes_playlists (id, gz_id, kind) VALUES ($id, $gz, $kind);";
        var idParameter = insert.Parameters.Add("$id", SqliteType.Text);
        var gzParameter = insert.Parameters.Add("$gz", SqliteType.Integer);
        var kindParameter = insert.Parameters.Add("$kind", SqliteType.Integer);
        foreach (var (key, (gzId, kind)) in made)
        {
            (idParameter.Value, gzParameter.Value, kindParameter.Value) = (key, gzId, (int)kind);
            insert.ExecuteNonQuery();
        }
        return keepRoot ? root : null;
    }

    private static long InsertFolder(SqliteConnection c, string name, long? parent)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO playlist_folders (parent_id, name) VALUES ($parent, $name); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$parent", (object?)parent ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$name", UniqueFolderName(c, name, parent, except: null));
        return (long)cmd.ExecuteScalar()!;
    }

    private static int ExecuteWith(SqliteConnection c, string sql, long id)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteNonQuery();
    }

    /// <summary>Whether iTunes calls the song at <paramref name="path"/> copy-protected (.m4p): it can't be played here.</summary>
    public bool IsITunesProtected(string path)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT protected FROM itunes_songs WHERE path = $path;";
        cmd.Parameters.AddWithValue("$path", path);
        return cmd.ExecuteScalar() is long p && p != 0;
    }

    private static bool SameBpm(double? a, double? b) =>
        a is null ? b is null : b is not null && Math.Abs(a.Value - b.Value) < 0.05;

    private static List<string> Strings(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var values = new List<string>();
        while (r.Read())
            values.Add(r.GetString(0));
        return values;
    }

    /// <summary>
    /// The folders holding <paramref name="songs"/>: iTunes' Media folder for those in it, else each
    /// song's folder's parent (an artist's, above the album), then only the outermost of them, most
    /// songs first.
    /// </summary>
    private static string Composed(string path) =>
        path.IsNormalized(System.Text.NormalizationForm.FormC) ? path : path.Normalize(System.Text.NormalizationForm.FormC);

    internal static IReadOnlyList<string> OutermostFolders(IEnumerable<string> songs, string? musicFolder, StringComparer comparer)
    {
        StringComparison comparison = comparer == StringComparer.Ordinal ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        bool Under(string path, string folder) =>
            path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, comparison)
            || path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + '/', comparison)
            || path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + '\\', comparison);
        var counts = new Dictionary<string, int>(comparer);
        // iTunes and Music keep songs in their Media folder's Music folder, beside podcasts and the like.
        string? songsFolder = musicFolder is null ? null : Path.Combine(musicFolder, "Music");
        foreach (string song in songs)
        {
            string? folder = songsFolder is not null && Under(song, songsFolder) ? songsFolder
                : musicFolder is not null && Under(song, musicFolder) ? musicFolder
                : Path.GetDirectoryName(Path.GetDirectoryName(song)) ?? Path.GetDirectoryName(song);
            if (string.IsNullOrEmpty(folder))
                continue;
            counts[folder] = counts.GetValueOrDefault(folder) + 1;
        }
        var folders = counts.Keys.OrderBy(f => f.Length).ToList();
        var outermost = new List<string>();
        foreach (string folder in folders)
        {
            if (outermost.Find(o => Under(folder, o)) is { } outer)
                counts[outer] += counts[folder];
            else
                outermost.Add(folder);
        }
        return outermost.OrderByDescending(f => counts[f]).ThenBy(f => f, comparer).ToList();
    }
}
