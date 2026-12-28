using System.Text;
using Microsoft.Data.Sqlite;

namespace GZJam.Library;

/// <summary>
/// The library index: a SQLite database over the user's music folders. The folders on disk stay
/// the source of truth; this only caches tags and holds data the app owns.
/// Thread-safe: every call opens its own pooled connection, and WAL mode lets searches run
/// while a scan is writing.
/// </summary>
public sealed partial class LibraryDatabase
{

    private readonly string _connectionString;

    public LibraryDatabase(string databasePath)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(databasePath))!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            ForeignKeys = true,
            Pooling = true,
        }.ToString();
        DatabasePath = databasePath;
        CreateSchema();
        RefreshVersionKeys();
    }

    public string DatabasePath { get; }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        // For very large libraries: a bigger page cache, sorts in memory rather than a temp file, and
        // the file read through memory mapping. Limits, not allocations: a small library uses little.
        // synchronous NORMAL (#362): a write no longer waits for the disk to flush, which took up to
        // 50 ms each on the window's thread (an EQ step, a rating). In WAL mode the library can't be
        // damaged this way; a power cut may lose the last moment's writes, never the database.
        Execute(connection, "PRAGMA cache_size = -32768; PRAGMA temp_store = MEMORY; PRAGMA mmap_size = 268435456; PRAGMA synchronous = NORMAL;");
        // A search filter on one of a song's other tags (dance:waltz, #119): see SongTags.Matches.
        connection.CreateFunction<string?, string, string, long, bool>("gz_tag_matches",
            (tags, key, typed, phrase) => SongTags.Matches(tags, key, typed, phrase != 0), isDeterministic: true);
        return connection;
    }

    /// <summary>A setting of the connections the library works through (tests).</summary>
    internal object? Pragma(string name)
    {
        using var c = Open();
        return Scalar(c, $"PRAGMA {name};");
    }

    /// <summary>
    /// The oldest GZJam (by how many upgrades it knows) that can read a library this GZJam has
    /// upgraded. Most upgrades only add (a table, a column with a default), and an older GZJam
    /// reads such a library fine; raise this to <see cref="Migrations"/>' length only for an
    /// upgrade older ones can't live with (a column renamed, data moved). 19: the first that
    /// looks at <c>schema_compat</c> at all; GZJam 0.6 and before refuse any newer library.
    /// </summary>
    private const int OldestReader = 19;

    private void CreateSchema()
    {
        using var c = Open();
        Execute(c, "PRAGMA journal_mode = WAL;");

        long version = (long)(Scalar(c, "PRAGMA user_version;") ?? 0L);
        if (version == Migrations.Length)
            return;
        if (version > Migrations.Length)
        {
            // A newer GZJam upgraded it. If it says this one can still read it, open it as it is.
            if (OldestReaderOf(c) is { } oldest && oldest <= Migrations.Length)
                return;
            throw new LibraryTooNewException(version, Migrations.Length);
        }

        // Apply each upgrade the database hasn't had yet: a run of them at a time, all or nothing.
        // One that makes a table again (Rebuilds) runs on its own with foreign keys off, which
        // can't change inside a transaction.
        long step = version;
        while (step < Migrations.Length)
        {
            bool rebuild = Rebuilds.Contains((int)step + 1);
            long end = step + 1;
            while (!rebuild && end < Migrations.Length && !Rebuilds.Contains((int)end + 1))
                end++;
            if (rebuild)
                Execute(c, "PRAGMA foreign_keys = OFF;");
            try
            {
                using var tx = c.BeginTransaction();
                for (long s = step; s < end; s++)
                    Execute(c, Migrations[s]);
                if (rebuild && Scalar(c, "PRAGMA foreign_key_check;") is not null)
                    throw new InvalidOperationException($"Upgrade {end} of the library left a reference broken; nothing was changed.");
                Execute(c, $"PRAGMA user_version = {end};");
                if (end >= 19)
                    Execute(c, $"UPDATE schema_compat SET oldest_reader = max(oldest_reader, {OldestReader});");
                tx.Commit();
            }
            finally
            {
                if (rebuild)
                    Execute(c, "PRAGMA foreign_keys = ON;");   // the connection goes back to the pool
            }
            step = end;
        }
    }

    /// <summary>
    /// For tests of an upgrade: a new library as a GZJam that knew only the first
    /// <paramref name="upgrades"/> upgrades left it, made the way that GZJam made it.
    /// </summary>
    internal static void CreateAsOf(string path, int upgrades)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, Pooling = false }.ToString());
        c.Open();
        Execute(c, "PRAGMA journal_mode = WAL;");
        using var tx = c.BeginTransaction();
        for (int step = 0; step < upgrades; step++)
            Execute(c, Migrations[step]);
        Execute(c, $"PRAGMA user_version = {upgrades};");
        tx.Commit();
    }

    /// <summary>The oldest GZJam that can read this library, as the newest one to upgrade it said; null if none said.</summary>
    private static long? OldestReaderOf(SqliteConnection c)
    {
        if (Scalar(c, "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'schema_compat';") is null)
            return null;
        return Scalar(c, "SELECT oldest_reader FROM schema_compat;") as long?;
    }

    /// <summary>
    /// Whether this GZJam can open the library at <paramref name="databasePath"/>, looked at
    /// without changing anything: null if it can (or there's none yet), else why not.
    /// </summary>
    public static LibraryTooNewException? CheckCanOpen(string databasePath)
    {
        if (!File.Exists(databasePath))
            return null;
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        c.Open();
        long version = (long)(Scalar(c, "PRAGMA user_version;") ?? 0L);
        if (version <= Migrations.Length || OldestReaderOf(c) is { } oldest && oldest <= Migrations.Length)
            return null;
        return new LibraryTooNewException(version, Migrations.Length);
    }

    /// <summary>
    /// How the library at <paramref name="databasePath"/> compares with the upgrades this code
    /// knows, looked at without changing anything. GZCrate (#76) works only on a library at exactly
    /// this version: it never upgrades one (that's GZJam's to do, with the same code), and never
    /// writes one a newer GZJam left, even one GZJam itself could still read.
    /// </summary>
    public static LibraryVersionMatch CompareVersion(string databasePath)
    {
        if (!File.Exists(databasePath))
            return LibraryVersionMatch.Missing;
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        c.Open();
        long version = (long)(Scalar(c, "PRAGMA user_version;") ?? 0L);
        return version == Migrations.Length ? LibraryVersionMatch.Same
            : version < Migrations.Length ? LibraryVersionMatch.Older
            : LibraryVersionMatch.Newer;
    }

    /// <summary>
    /// Copies the whole library to <paramref name="path"/> (a new file), consistently, while it
    /// may be in use: what a scan writes meanwhile is in the copy or not, never half of it.
    /// </summary>
    public void BackUpTo(string path)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "VACUUM INTO $path;";
        cmd.Parameters.AddWithValue("$path", path);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Schema upgrades in order; the database's user_version says how many have been applied.
    /// Only ever append: existing databases depend on the earlier steps staying as they are.
    /// </summary>
    private static readonly string[] Migrations =
    [
        // 1: the library index.
        """
            CREATE TABLE roots (
                id   INTEGER PRIMARY KEY,
                path TEXT NOT NULL UNIQUE
            );

            CREATE TABLE tracks (
                id           INTEGER PRIMARY KEY,
                root_id      INTEGER NOT NULL REFERENCES roots(id) ON DELETE CASCADE,
                path         TEXT NOT NULL UNIQUE,
                folder       TEXT NOT NULL,
                file_name    TEXT NOT NULL,
                file_size    INTEGER NOT NULL,
                modified_utc INTEGER NOT NULL,
                title        TEXT,
                artist       TEXT,
                album        TEXT,
                album_artist TEXT,
                genre        TEXT,
                comment      TEXT,
                year         INTEGER,
                track_number INTEGER,
                bpm          REAL,
                duration_ms  INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX ix_tracks_root_folder ON tracks(root_id, folder);

            -- Full-text index over tags *and* folder names, so 'balboa' finds tracks in a Balboa folder.
            CREATE VIRTUAL TABLE tracks_fts USING fts5(
                title, artist, album, album_artist, genre, comment, folder, file_name,
                content = 'tracks', content_rowid = 'id',
                tokenize = 'unicode61 remove_diacritics 2'
            );
            CREATE TRIGGER tracks_ai AFTER INSERT ON tracks BEGIN
                INSERT INTO tracks_fts(rowid, title, artist, album, album_artist, genre, comment, folder, file_name)
                VALUES (new.id, new.title, new.artist, new.album, new.album_artist, new.genre, new.comment, new.folder, new.file_name);
            END;
            CREATE TRIGGER tracks_ad AFTER DELETE ON tracks BEGIN
                INSERT INTO tracks_fts(tracks_fts, rowid, title, artist, album, album_artist, genre, comment, folder, file_name)
                VALUES ('delete', old.id, old.title, old.artist, old.album, old.album_artist, old.genre, old.comment, old.folder, old.file_name);
            END;
            CREATE TRIGGER tracks_au AFTER UPDATE ON tracks BEGIN
                INSERT INTO tracks_fts(tracks_fts, rowid, title, artist, album, album_artist, genre, comment, folder, file_name)
                VALUES ('delete', old.id, old.title, old.artist, old.album, old.album_artist, old.genre, old.comment, old.folder, old.file_name);
                INSERT INTO tracks_fts(rowid, title, artist, album, album_artist, genre, comment, folder, file_name)
                VALUES (new.id, new.title, new.artist, new.album, new.album_artist, new.genre, new.comment, new.folder, new.file_name);
            END;
            """,

        // 2: play history. Plays keep their own copy of the track details, so old sessions stay
        // readable after files are renamed, moved or removed from the library.
        """
            CREATE TABLE sessions (
                id          INTEGER PRIMARY KEY,
                started_utc INTEGER NOT NULL
            );

            CREATE TABLE plays (
                id          INTEGER PRIMARY KEY,
                session_id  INTEGER NOT NULL REFERENCES sessions(id) ON DELETE CASCADE,
                played_utc  INTEGER NOT NULL,
                path        TEXT NOT NULL,
                title       TEXT,
                artist      TEXT,
                album       TEXT,
                bpm         REAL,
                duration_ms INTEGER NOT NULL DEFAULT 0,
                deck        TEXT,
                tempo       REAL NOT NULL DEFAULT 0
            );
            CREATE INDEX ix_plays_session ON plays(session_id, played_utc);
            CREATE INDEX ix_plays_path ON plays(path);
            """,

        // 3: track analysis (waveform, audible start and end, detected BPM). Keyed by path, not
        // track id, so it also covers files played from outside the library. The file's size and
        // modified time say whether it still describes the file on disk.
        """
            CREATE TABLE analysis (
                path         TEXT PRIMARY KEY,
                file_size    INTEGER NOT NULL,
                modified_utc INTEGER NOT NULL,
                version      INTEGER NOT NULL,
                length_ms    INTEGER NOT NULL,
                start_ms     INTEGER NOT NULL,
                end_ms       INTEGER NOT NULL,
                bpm          REAL,
                waveform     BLOB
            );
            """,

        // 4: BPM ranges the DJ chose for tracks whose tempo was detected wrongly. Separate from
        // the analysis, which is only a cache: this survives re-analysis and file changes.
        """
            CREATE TABLE bpm_ranges (
                path TEXT PRIMARY KEY,
                min  INTEGER NOT NULL,
                max  INTEGER NOT NULL
            );
            """,

        // 5: The DJ's rating and energy marks per file (see Rating, Energy). User data, like
        // bpm_ranges: kept by path, never written into the music files.
        """
            CREATE TABLE marks (
                path   TEXT PRIMARY KEY,
                rating INTEGER NOT NULL DEFAULT 0,
                energy INTEGER NOT NULL DEFAULT 0
            );
            """,

        // 6: Where the DJ set a song to start or end by hand (e.g. after the applause on a live
        // recording), overriding the automatic silence trim. Null: automatic.
        """
            CREATE TABLE trims (
                path     TEXT PRIMARY KEY,
                start_ms INTEGER,
                end_ms   INTEGER
            );
            """,

        // 7: A deck's EQ for each file, in dB (see TrackEq), e.g. the treble cut that tames one
        // record transfer's hiss. Belongs to the recording, so it's kept per file. Flat: no row.
        """
            CREATE TABLE eq (
                path    TEXT PRIMARY KEY,
                low_db  REAL NOT NULL,
                mid_db  REAL NOT NULL,
                high_db REAL NOT NULL
            );
            """,

        // 8: Loudness matching. The analysis measures each file's loudness and peak (a cache, like
        // the rest of it); the DJ's own gain for a song sits with its EQ (user data).
        """
            ALTER TABLE analysis ADD COLUMN lufs REAL;
            ALTER TABLE analysis ADD COLUMN peak_db REAL;
            ALTER TABLE eq ADD COLUMN gain_db REAL NOT NULL DEFAULT 0;
            """,

        // 9: A name for a session, e.g. "Friday Night, Oct 14". Null: known by its date.
        """
            ALTER TABLE sessions ADD COLUMN name TEXT;
            """,

        // 10: Labels (Mixxx's crates): "Lindy", "Female vocals". Many per song, kept by path like
        // the other marks; never written into the files.
        """
            CREATE TABLE labels (
                id   INTEGER PRIMARY KEY,
                name TEXT NOT NULL UNIQUE COLLATE NOCASE
            );
            CREATE TABLE track_labels (
                path     TEXT NOT NULL,
                label_id INTEGER NOT NULL REFERENCES labels(id) ON DELETE CASCADE,
                PRIMARY KEY (path, label_id)
            );
            CREATE INDEX ix_track_labels_label ON track_labels(label_id);
            """,

        // 11: Jumps the DJ set in a song (see SongJump), up to two, by path.
        """
            CREATE TABLE jumps (
                path    TEXT NOT NULL,
                slot    INTEGER NOT NULL,
                from_ms INTEGER NOT NULL,
                to_ms   INTEGER NOT NULL,
                PRIMARY KEY (path, slot)
            );
            """,

        // 12: A BPM the DJ typed (or locked in Mixxx and imported), by path: it wins over the tag and detection.
        """
            CREATE TABLE manual_bpm (
                path TEXT PRIMARY KEY,
                bpm  REAL NOT NULL
            );
            """,

        // 13: Tags that store BPM x10 ("1180" for 118.0) or x100 are read correctly since
        // 2026-10-21 (TagReader.NormalizeBpm), but songs scanned before then kept the raw value,
        // and a rescan skips files that haven't changed. The same rule, once, for the stored tag
        // BPMs and History (issue #26).
        """
            UPDATE tracks SET bpm = bpm / 10 WHERE bpm > 400 AND bpm / 10 BETWEEN 40 AND 400;
            UPDATE tracks SET bpm = bpm / 100 WHERE bpm > 400 AND bpm / 100 BETWEEN 30 AND 400;
            UPDATE plays SET bpm = bpm / 10 WHERE bpm > 400 AND bpm / 10 BETWEEN 40 AND 400;
            UPDATE plays SET bpm = bpm / 100 WHERE bpm > 400 AND bpm / 100 BETWEEN 30 AND 400;
            """,

        // 14: Which way of reading tags each song was read with (TagReader.Version). When it's
        // raised, the next scan reads every song's tags again, not only changed files. 0: before.
        """
            ALTER TABLE tracks ADD COLUMN tag_version INTEGER NOT NULL DEFAULT 0;
            """,

        // 15: Cues the DJ marked in a song (see SongCue), numbered 1 to 4, by path.
        """
            CREATE TABLE cues (
                path   TEXT NOT NULL,
                number INTEGER NOT NULL,
                at_ms  INTEGER NOT NULL,
                PRIMARY KEY (path, number)
            );
            """,

        // 16: Which picture each song shows (see AlbumArtFinder), by path: art_key names the small
        // copy in the art folder, null for none. A cache, like the analysis: the file's size and
        // modified time, and its folder's modified time (a cover.jpg added later), say whether it's
        // still right.
        """
            CREATE TABLE art (
                path            TEXT PRIMARY KEY,
                file_size       INTEGER NOT NULL,
                modified_utc    INTEGER NOT NULL,
                folder_modified INTEGER NOT NULL,
                version         INTEGER NOT NULL,
                art_key         TEXT
            );
            """,

        // 17: Where a song's mid EQ band sits (Hz), and how much it's evened out (0 to 100, a
        // compressor): both set with its EQ, in the EQ panel.
        """
            ALTER TABLE eq ADD COLUMN mid_hz REAL NOT NULL DEFAULT 1000;
            ALTER TABLE eq ADD COLUMN even REAL NOT NULL DEFAULT 0;
            """,

        // 18: Playlists: a set planned in order, saved by name. Entries are by path, like the
        // DJ's other data, numbered from 0 in order; a song can be in one more than once.
        """
            CREATE TABLE playlists (
                id   INTEGER PRIMARY KEY,
                name TEXT NOT NULL UNIQUE COLLATE NOCASE
            );
            CREATE TABLE playlist_entries (
                id          INTEGER PRIMARY KEY,
                playlist_id INTEGER NOT NULL REFERENCES playlists(id) ON DELETE CASCADE,
                position    INTEGER NOT NULL,
                path        TEXT NOT NULL
            );
            CREATE INDEX ix_playlist_entries ON playlist_entries(playlist_id, position);
            """,

        // 19: Which GZJam can still read this library (see OldestReader): a newer GZJam whose
        // upgrades only added things records that, and this one opens its library rather than
        // refusing it.
        """
            CREATE TABLE schema_compat (oldest_reader INTEGER NOT NULL);
            INSERT INTO schema_compat (oldest_reader) VALUES (19);
            """,

        // 20: The song list's order as an index, so listing a very large library walks the index
        // rather than sorting every song first. Only adds: GZJam 19 reads it fine.
        """
            CREATE INDEX ix_tracks_order ON tracks(root_id, folder COLLATE NOCASE, track_number, file_name COLLATE NOCASE);
            """,

        // 21: The Grouping tag (#161), searchable like the comment, so the full-text index is made
        // again with it. Read at the next scan (TagReader.Version 2). Only adds: an older GZJam
        // leaves grouping as it was, and reads the library fine.
        """
            ALTER TABLE tracks ADD COLUMN grouping TEXT;
            DROP TRIGGER IF EXISTS tracks_ai;
            DROP TRIGGER IF EXISTS tracks_ad;
            DROP TRIGGER IF EXISTS tracks_au;
            DROP TABLE IF EXISTS tracks_fts;
            CREATE VIRTUAL TABLE tracks_fts USING fts5(
                title, artist, album, album_artist, genre, comment, folder, file_name, grouping,
                content = 'tracks', content_rowid = 'id',
                tokenize = 'unicode61 remove_diacritics 2'
            );
            CREATE TRIGGER tracks_ai AFTER INSERT ON tracks BEGIN
                INSERT INTO tracks_fts(rowid, title, artist, album, album_artist, genre, comment, folder, file_name, grouping)
                VALUES (new.id, new.title, new.artist, new.album, new.album_artist, new.genre, new.comment, new.folder, new.file_name, new.grouping);
            END;
            CREATE TRIGGER tracks_ad AFTER DELETE ON tracks BEGIN
                INSERT INTO tracks_fts(tracks_fts, rowid, title, artist, album, album_artist, genre, comment, folder, file_name, grouping)
                VALUES ('delete', old.id, old.title, old.artist, old.album, old.album_artist, old.genre, old.comment, old.folder, old.file_name, old.grouping);
            END;
            CREATE TRIGGER tracks_au AFTER UPDATE ON tracks BEGIN
                INSERT INTO tracks_fts(tracks_fts, rowid, title, artist, album, album_artist, genre, comment, folder, file_name, grouping)
                VALUES ('delete', old.id, old.title, old.artist, old.album, old.album_artist, old.genre, old.comment, old.folder, old.file_name, old.grouping);
                INSERT INTO tracks_fts(rowid, title, artist, album, album_artist, genre, comment, folder, file_name, grouping)
                VALUES (new.id, new.title, new.artist, new.album, new.album_artist, new.genre, new.comment, new.folder, new.file_name, new.grouping);
            END;
            INSERT INTO tracks_fts(tracks_fts) VALUES ('rebuild');
            """,

        // 22: Every other tag in the song files (#119): tags holds each name and value (see
        // SongTags.Encode), tag_text the values alone, searched by plain words, so the full-text
        // index is made again with it. Read at the next scan (TagReader.Version 5). Only adds: an
        // older GZJam leaves them as they were, and the next scan here reads those songs again.
        """
            ALTER TABLE tracks ADD COLUMN tags TEXT;
            ALTER TABLE tracks ADD COLUMN tag_text TEXT;
            DROP TRIGGER IF EXISTS tracks_ai;
            DROP TRIGGER IF EXISTS tracks_ad;
            DROP TRIGGER IF EXISTS tracks_au;
            DROP TABLE IF EXISTS tracks_fts;
            CREATE VIRTUAL TABLE tracks_fts USING fts5(
                title, artist, album, album_artist, genre, comment, folder, file_name, grouping, tag_text,
                content = 'tracks', content_rowid = 'id',
                tokenize = 'unicode61 remove_diacritics 2'
            );
            CREATE TRIGGER tracks_ai AFTER INSERT ON tracks BEGIN
                INSERT INTO tracks_fts(rowid, title, artist, album, album_artist, genre, comment, folder, file_name, grouping, tag_text)
                VALUES (new.id, new.title, new.artist, new.album, new.album_artist, new.genre, new.comment, new.folder, new.file_name, new.grouping, new.tag_text);
            END;
            CREATE TRIGGER tracks_ad AFTER DELETE ON tracks BEGIN
                INSERT INTO tracks_fts(tracks_fts, rowid, title, artist, album, album_artist, genre, comment, folder, file_name, grouping, tag_text)
                VALUES ('delete', old.id, old.title, old.artist, old.album, old.album_artist, old.genre, old.comment, old.folder, old.file_name, old.grouping, old.tag_text);
            END;
            CREATE TRIGGER tracks_au AFTER UPDATE ON tracks BEGIN
                INSERT INTO tracks_fts(tracks_fts, rowid, title, artist, album, album_artist, genre, comment, folder, file_name, grouping, tag_text)
                VALUES ('delete', old.id, old.title, old.artist, old.album, old.album_artist, old.genre, old.comment, old.folder, old.file_name, old.grouping, old.tag_text);
                INSERT INTO tracks_fts(rowid, title, artist, album, album_artist, genre, comment, folder, file_name, grouping, tag_text)
                VALUES (new.id, new.title, new.artist, new.album, new.album_artist, new.genre, new.comment, new.folder, new.file_name, new.grouping, new.tag_text);
            END;
            INSERT INTO tracks_fts(tracks_fts) VALUES ('rebuild');
            """,

        // 23: The DJ's edits to songs' tags (#129), kept in the library over what the files say: a
        // scan reads the file and puts these back on top, until the DJ clears them. By path, like
        // the marks, so they follow a song that's renamed or moved. Only adds: an older GZJam
        // reads the library fine (it shows the files' tags once it reads a song again).
        """
            CREATE TABLE tag_edits (
                path  TEXT NOT NULL,
                field TEXT NOT NULL,
                value TEXT,
                PRIMARY KEY (path, field)
            ) WITHOUT ROWID;
            """,

        // 24: A song's end set by hand can be where it starts to fade out, rather than where it
        // stops (#267): for a long or repetitive outro. Only adds: an older GZJam stops there.
        """
            ALTER TABLE trims ADD COLUMN fade_out INTEGER NOT NULL DEFAULT 0;
            """,

        // 25: Music servers the DJ signed in to (#184, #282): Navidrome and others that speak the
        // Subsonic API. What the last check found is kept with each, for Settings to show. Never
        // the password: that's in the computer's keychain (PasswordStore). Only adds: an older
        // GZJam doesn't look at it.
        """
            CREATE TABLE servers (
                id             INTEGER PRIMARY KEY,
                name           TEXT NOT NULL,
                address        TEXT NOT NULL,
                user_name      TEXT NOT NULL,
                can_download   INTEGER,
                server_type    TEXT,
                server_version TEXT,
                checked_utc    INTEGER,
                UNIQUE (address, user_name)
            );
            """,

        // 26: Songs from a server on this computer (#283): which file each server song became, by
        // its ID there, so a sync knows what it already has. own_copy: a song the DJ already had
        // (same title, artist and file size), used rather than downloaded again, and never
        // removed by GZJam. And what the DJ chose to keep on the computer: a server's playlists, and
        // what's starred there, each with the GZJam playlist it fills. Only adds.
        """
            CREATE TABLE server_songs (
                server_id      INTEGER NOT NULL REFERENCES servers(id) ON DELETE CASCADE,
                song_id        TEXT NOT NULL,
                path           TEXT NOT NULL,
                size           INTEGER,
                server_path    TEXT,
                own_copy       INTEGER NOT NULL DEFAULT 0,
                downloaded_utc INTEGER NOT NULL,
                PRIMARY KEY (server_id, song_id)
            );
            CREATE INDEX ix_server_songs_path ON server_songs(path);
            CREATE TABLE server_choices (
                server_id   INTEGER NOT NULL REFERENCES servers(id) ON DELETE CASCADE,
                kind        TEXT NOT NULL,
                remote_id   TEXT NOT NULL,
                name        TEXT NOT NULL,
                playlist_id INTEGER REFERENCES playlists(id) ON DELETE SET NULL,
                synced_utc  INTEGER,
                PRIMARY KEY (server_id, kind, remote_id)
            );
            """,

        // 27: Each server's catalog (#290): every song on it, with its tags and its place in the
        // server's folders, read a page at a time, so the server's folder tree and its songs can be
        // shown, searched and filtered like the library's, offline too. A copy of what the server
        // says, made again when it's read again. Only adds.
        """
            CREATE TABLE server_catalog (
                server_id    INTEGER NOT NULL REFERENCES servers(id) ON DELETE CASCADE,
                song_id      TEXT NOT NULL,
                folder       TEXT NOT NULL,
                file_name    TEXT NOT NULL,
                title        TEXT,
                artist       TEXT,
                album        TEXT,
                album_artist TEXT,
                album_id     TEXT,
                genre        TEXT,
                year         INTEGER,
                track        INTEGER,
                disc         INTEGER,
                bpm          REAL,
                duration_ms  INTEGER NOT NULL DEFAULT 0,
                size         INTEGER,
                path         TEXT,
                suffix       TEXT,
                PRIMARY KEY (server_id, song_id)
            );
            CREATE INDEX ix_server_catalog_folder ON server_catalog(server_id, folder);
            ALTER TABLE servers ADD COLUMN catalog_utc INTEGER;
            """,

        // 28: Freeing up space (#290): which downloads were fetched on the spot (a double-click, the
        // queue, a deck) rather than with a list kept on the computer, and the songs the DJ removed
        // from the computer, which a sync doesn't download again until they're asked for. Only adds.
        """
            ALTER TABLE server_songs ADD COLUMN on_the_spot INTEGER NOT NULL DEFAULT 0;
            CREATE TABLE server_removed (
                server_id   INTEGER NOT NULL REFERENCES servers(id) ON DELETE CASCADE,
                song_id     TEXT NOT NULL,
                removed_utc INTEGER NOT NULL,
                PRIMARY KEY (server_id, song_id)
            );
            """,

        // 29: A server's playlists in the library's tree (#290), read with its catalog and again
        // when one is opened: each one's name and its songs' IDs on the server, in order (one per
        // line). Only adds.
        """
            CREATE TABLE server_playlists (
                server_id   INTEGER NOT NULL REFERENCES servers(id) ON DELETE CASCADE,
                playlist_id TEXT NOT NULL,
                name        TEXT NOT NULL,
                song_ids    TEXT NOT NULL,
                PRIMARY KEY (server_id, playlist_id)
            );
            """,

        // 30: Each catalog song's picture on the server, by the ID it gives it (getCoverArt), for
        // the song list's rows of songs not on the computer (#290). Only adds.
        """
            ALTER TABLE server_catalog ADD COLUMN cover_art TEXT;
            """,

        // 31: Tidying downloads by itself, and hearts sent to the server (#286): the songs each
        // choice brought at its last sync (one ID per line: what's starred, an album, a folder),
        // so what lists kept on the computer still need is known offline; and the hearts set
        // while a server couldn't be told, sent once it answers. Only adds.
        """
            ALTER TABLE server_choices ADD COLUMN song_ids TEXT;
            CREATE TABLE server_hearts_out (
                server_id INTEGER NOT NULL REFERENCES servers(id) ON DELETE CASCADE,
                song_id   TEXT NOT NULL,
                starred   INTEGER NOT NULL,
                PRIMARY KEY (server_id, song_id)
            );
            """,

        // 32: What the server said of its last reading of its music (Navidrome's lastScan, and
        // its song count) when its catalog was read, so GZJam's start reads the catalog again
        // only once the server has read its music since. Only adds.
        """
            ALTER TABLE servers ADD COLUMN catalog_scan TEXT;
            """,

        // 33: The playlist GZJam made on a server for one of the DJ's (#303), so sending it again
        // updates that one rather than making another. Only adds.
        """
            CREATE TABLE server_sent_playlists (
                playlist_id INTEGER NOT NULL REFERENCES playlists(id) ON DELETE CASCADE,
                server_id   INTEGER NOT NULL REFERENCES servers(id) ON DELETE CASCADE,
                remote_id   TEXT NOT NULL,
                PRIMARY KEY (playlist_id, server_id)
            );
            """,

        // 34: Playlist folders (#354), nested as deep as the DJ likes; deleting one takes what's
        // in it. A playlist's name is unique within its folder now, not across all of them, so the
        // playlists table is made again without its UNIQUE (see Rebuilds: foreign keys off, or its
        // songs would go with the old table), the same ids and names, all at the top. Only adds,
        // as an older GZJam sees it: the same columns and one more, and it shows the playlists in
        // one list, as before.
        """
            CREATE TABLE playlist_folders (
                id        INTEGER PRIMARY KEY,
                parent_id INTEGER REFERENCES playlist_folders(id) ON DELETE CASCADE,
                name      TEXT NOT NULL COLLATE NOCASE
            );
            CREATE UNIQUE INDEX ux_playlist_folders_name ON playlist_folders(coalesce(parent_id, 0), name COLLATE NOCASE);
            CREATE TABLE playlists_rebuilt (
                id        INTEGER PRIMARY KEY,
                name      TEXT NOT NULL COLLATE NOCASE,
                folder_id INTEGER REFERENCES playlist_folders(id) ON DELETE CASCADE
            );
            INSERT INTO playlists_rebuilt (id, name) SELECT id, name FROM playlists;
            DROP TABLE playlists;
            ALTER TABLE playlists_rebuilt RENAME TO playlists;
            CREATE UNIQUE INDEX ux_playlists_name ON playlists(coalesce(folder_id, 0), name COLLATE NOCASE);
            """,

        // 35: A server's playlist names as folders (#355): the separator its other apps split
        // them on ("/"), as the DJ set it for that server; null: names as they are. Only adds.
        """
            ALTER TABLE servers ADD COLUMN playlist_separator TEXT;
            """,

        // 36: How far a song's quiet passages are from its loud ones (#271), in LU, from its
        // analysis: for suggesting EVEN. Only adds.
        """
            ALTER TABLE analysis ADD COLUMN loudness_range REAL;
            """,

        // 37: A tag edit meant for the song's file, kept in the library because the song was playing
        // when it was saved (#461): written into the file once it isn't. Only adds: an older GZJam
        // keeps the edit in the library, as it did.
        """
            ALTER TABLE tag_edits ADD COLUMN for_file INTEGER NOT NULL DEFAULT 0;
            """,

        // 38: Versions of the same song (#9). Each song's version key (SongVersions.Key: its title
        // and artist, loosely), kept up to date as songs are read and edited, and checked again
        // each time the library opens (RefreshVersionKeys), which also fills it in for the songs
        // this upgrade finds. song_versions: the DJ's own choices, by path: a song split off or
        // joined to others (group_key), and the version to play first. Only adds: an older GZJam
        // leaves both alone.
        """
            ALTER TABLE tracks ADD COLUMN version_key TEXT;
            CREATE INDEX ix_tracks_version ON tracks(version_key);
            CREATE TABLE song_versions (
                path      TEXT PRIMARY KEY,
                group_key TEXT,
                first     INTEGER NOT NULL DEFAULT 0
            );
            """,

        // 39: An iTunes or Music library as a source (#97), as last read from its XML file.
        // itunes_songs: what iTunes knows of each file, by path: stars, plays (added to History's
        // in the Played column), a typed BPM; given_rating and given_bpm are the heart and BPM GZJam
        // last gave the song from them, so a later change in iTunes follows only while the DJ
        // hasn't changed it in GZJam. Its playlists and folders are GZJam's own (playlists,
        // playlist_folders), in a folder of their own, made again from iTunes' each time it's read:
        // itunes_playlists says which is which (gz_id: a playlist, or for kind 1 a folder).
        // itunes_library: which file, its size and time when read, and the folder its playlists are
        // in. Only adds: an older GZJam leaves these alone, and shows the playlists as the DJ's own.
        """
            CREATE TABLE itunes_songs (
                path         TEXT PRIMARY KEY,
                song_id      INTEGER NOT NULL,
                stars        INTEGER,
                play_count   INTEGER NOT NULL DEFAULT 0,
                last_played  INTEGER,
                bpm          INTEGER,
                protected    INTEGER NOT NULL DEFAULT 0,
                given_rating INTEGER NOT NULL DEFAULT 0,
                given_bpm    REAL
            );
            CREATE TABLE itunes_playlists (
                id    TEXT PRIMARY KEY,
                gz_id INTEGER NOT NULL,
                kind  INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE itunes_library (
                id           INTEGER PRIMARY KEY CHECK (id = 1),
                file         TEXT NOT NULL,
                file_size    INTEGER NOT NULL,
                modified_utc INTEGER NOT NULL,
                music_folder TEXT,
                read_utc     INTEGER NOT NULL,
                folder_id    INTEGER
            );
            """,

        // 40: iTunes' names for its songs (#97): title, artist, album, genre and year, as iTunes or
        // Music keeps them. GZJam puts them in a song's own row where its file has none (a WAV has
        // no tags); `named` says which (bits: 1 title, 2 artist, 4 album, 8 genre, 16 year), so
        // they follow iTunes and go when it's turned off. Only adds.
        """
            ALTER TABLE itunes_songs ADD COLUMN title TEXT;
            ALTER TABLE itunes_songs ADD COLUMN artist TEXT;
            ALTER TABLE itunes_songs ADD COLUMN album TEXT;
            ALTER TABLE itunes_songs ADD COLUMN genre TEXT;
            ALTER TABLE itunes_songs ADD COLUMN year INTEGER;
            ALTER TABLE itunes_songs ADD COLUMN named INTEGER NOT NULL DEFAULT 0;
            """,

        // 41: Where a night was played (#457), the name of a venue in Settings, and who played each
        // song (#458): on the song, since the DJ can change partway through a night. Null: not said.
        // Only adds.
        """
            ALTER TABLE sessions ADD COLUMN venue TEXT;
            ALTER TABLE plays ADD COLUMN dj TEXT;
            """,

        // 42: iTunes' Grouping and Comments for its songs (#488), given like its names (upgrade 40);
        // `named`'s bits for them: 32 grouping, 64 comment. The library read before didn't keep them:
        // its time is forgotten, so GZJam's next start reads it again even unchanged. Only adds.
        """
            ALTER TABLE itunes_songs ADD COLUMN grouping TEXT;
            ALTER TABLE itunes_songs ADD COLUMN comment TEXT;
            UPDATE itunes_library SET modified_utc = 0;
            """,

        // 43: Smart playlists (#455): a playlist that is a search, and where it looks (a folder's
        // path, "itunes:", or null for all of My music). Null: a playlist of songs. Only adds: an older
        // GZJam shows a smart one as an empty playlist, and leaves its search as it is.
        """
            ALTER TABLE playlists ADD COLUMN search TEXT;
            ALTER TABLE playlists ADD COLUMN search_in TEXT;
            """,
    ];

    /// <summary>
    /// Upgrades (by their number) that make a table again: run with the connection's foreign keys
    /// off, as SQLite asks, and checked after. With them on, dropping the old table would take
    /// everything pointing at it too (a playlist's songs, ON DELETE CASCADE).
    /// </summary>
    private static readonly HashSet<int> Rebuilds = [34];

    // ───────────── Roots ─────────────

    public IReadOnlyList<LibraryRoot> GetRoots()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, path FROM roots ORDER BY path COLLATE NOCASE;";
        using var r = cmd.ExecuteReader();
        var roots = new List<LibraryRoot>();
        while (r.Read())
            roots.Add(new LibraryRoot(r.GetInt64(0), r.GetString(1)));
        return roots;
    }

    /// <summary>
    /// Adds a root folder, or returns the existing one with the same path. One inside another music
    /// folder (the servers' downloads folder inside the DJ's Music, #318) takes its songs from it,
    /// as they are, with everything the DJ gave them: a song belongs to the innermost music folder
    /// it's in, and the other's scans leave this one out (see <see cref="LibraryScanner"/>).
    /// </summary>
    public LibraryRoot AddRoot(string path)
    {
        string fullPath = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));
        using var c = Open();
        long id;
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO roots(path) VALUES ($path) ON CONFLICT(path) DO NOTHING;
                SELECT id FROM roots WHERE path = $path;
                """;
            cmd.Parameters.AddWithValue("$path", fullPath);
            id = (long)cmd.ExecuteScalar()!;
        }
        ClaimTracks(c, id, fullPath);
        return new LibraryRoot(id, fullPath);
    }

    /// <summary>The songs under <paramref name="rootPath"/> that another music folder, around it, has: this one's now.</summary>
    private static void ClaimTracks(SqliteConnection c, long rootId, string rootPath)
    {
        string under = rootPath + System.IO.Path.DirectorySeparatorChar;
        var claimed = new List<(long Id, string Folder)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = $"SELECT id, path FROM tracks WHERE root_id <> $root AND substr(path, 1, $length) = $under{(OperatingSystem.IsLinux() ? "" : " COLLATE NOCASE")};";
            cmd.Parameters.AddWithValue("$root", rootId);
            cmd.Parameters.AddWithValue("$under", under);
            cmd.Parameters.AddWithValue("$length", under.Length);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                claimed.Add((r.GetInt64(0), TagReader.RelativeFolder(rootPath, System.IO.Path.GetDirectoryName(r.GetString(1))!)));
        }
        if (claimed.Count == 0)
            return;
        using var tx = c.BeginTransaction();
        using var update = c.CreateCommand();
        update.CommandText = "UPDATE tracks SET root_id = $root, folder = $folder WHERE id = $id;";
        update.Parameters.AddWithValue("$root", rootId);
        var folder = update.Parameters.Add("$folder", SqliteType.Text);
        var trackId = update.Parameters.Add("$id", SqliteType.Integer);
        foreach (var (id, f) in claimed)
        {
            trackId.Value = id;
            folder.Value = f;
            update.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>Removes a root and forgets its tracks. Files on disk are not touched.</summary>
    public void RemoveRoot(long rootId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM roots WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", rootId);
        cmd.ExecuteNonQuery();
        ForgetTagNames();
    }

    // ───────────── Scanning support ─────────────

    internal readonly record struct FileStamp(long Id, long Size, long ModifiedTicks, int TagVersion);

    internal Dictionary<string, FileStamp> GetFileStamps(long rootId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT path, id, file_size, modified_utc, tag_version FROM tracks WHERE root_id = $root;";
        cmd.Parameters.AddWithValue("$root", rootId);
        using var r = cmd.ExecuteReader();
        var stamps = new Dictionary<string, FileStamp>(StringComparer.Ordinal);
        while (r.Read())
            stamps[r.GetString(0)] = new FileStamp(r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.GetInt32(4));
        return stamps;
    }

    /// <summary>Inserts or updates tracks (matched by path) in one transaction.</summary>
    internal void UpsertTracks(IEnumerable<Track> tracks)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"""
            INSERT INTO tracks (root_id, path, folder, file_name, file_size, modified_utc,
                                title, artist, album, album_artist, genre, comment, grouping, year, track_number, bpm, duration_ms, tag_version,
                                tags, tag_text, version_key)
            VALUES ($root, $path, $folder, $file, $size, $mod,
                    $title, $artist, $album, $album_artist, $genre, $comment, $grouping, $year, $track, $bpm, $duration, $tag_version,
                    $tags, $tag_text, {VersionKeyOf("$path", "$version_key")})
            ON CONFLICT(path) DO UPDATE SET
                root_id = excluded.root_id, folder = excluded.folder, file_name = excluded.file_name,
                file_size = excluded.file_size, modified_utc = excluded.modified_utc,
                title = excluded.title, artist = excluded.artist, album = excluded.album,
                album_artist = excluded.album_artist, genre = excluded.genre, comment = excluded.comment, grouping = excluded.grouping,
                year = excluded.year, track_number = excluded.track_number, bpm = excluded.bpm,
                duration_ms = excluded.duration_ms, tag_version = excluded.tag_version,
                tags = excluded.tags, tag_text = excluded.tag_text, version_key = excluded.version_key;
            """;
        var p = new Dictionary<string, SqliteParameter>();
        foreach (string name in new[] { "$root", "$path", "$folder", "$file", "$size", "$mod", "$title", "$artist",
                     "$album", "$album_artist", "$genre", "$comment", "$grouping", "$year", "$track", "$bpm", "$duration", "$tag_version",
                     "$tags", "$tag_text", "$version_key" })
            p[name] = cmd.Parameters.Add(new SqliteParameter { ParameterName = name });
        cmd.Prepare();
        using var edits = EditsReader.For(c);
        var written = new List<string>();

        foreach (Track t in tracks)
        {
            if (edits is not null)
                t.ApplyEdits(edits.Read(t.Path));   // the DJ's edits stay over what the file says (#129)
            p["$root"].Value = t.RootId;
            p["$path"].Value = t.Path;
            p["$folder"].Value = t.Folder;
            p["$file"].Value = t.FileName;
            p["$size"].Value = t.FileSize;
            p["$mod"].Value = t.ModifiedUtc.Ticks;
            p["$title"].Value = Db(t.Title);
            p["$artist"].Value = Db(t.Artist);
            p["$album"].Value = Db(t.Album);
            p["$album_artist"].Value = Db(t.AlbumArtist);
            p["$genre"].Value = Db(t.Genre);
            p["$comment"].Value = Db(t.Comment);
            p["$grouping"].Value = Db(t.Grouping);
            p["$year"].Value = (object?)t.Year ?? DBNull.Value;
            p["$track"].Value = (object?)t.TrackNumber ?? DBNull.Value;
            p["$bpm"].Value = (object?)t.TagBpm ?? DBNull.Value;
            p["$duration"].Value = (long)t.Duration.TotalMilliseconds;
            p["$tag_version"].Value = TagReader.Version;
            p["$tags"].Value = Db(SongTags.Encode(t.Tags));
            p["$tag_text"].Value = Db(SongTags.SearchText(t.Tags));
            p["$version_key"].Value = Db(SongVersions.Key(t.Title, t.Artist, t.FileName));
            cmd.ExecuteNonQuery();
            written.Add(t.Path);
        }
        GiveITunesNames(c, justRead: written);   // these have their files' own tags again: iTunes' where those have none
        tx.Commit();
        ForgetTagNames();
    }

    /// <summary>
    /// Takes songs whose files are gone out of the index, and moves what the DJ gave the renamed or
    /// moved ones to their new paths (see <see cref="MoveSongData"/>), in one transaction.
    /// </summary>
    internal void RemoveTracks(IEnumerable<long> ids, IReadOnlyList<(string From, string To)> moves)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM tracks WHERE id = $id;";
            var id = cmd.Parameters.Add(new SqliteParameter { ParameterName = "$id" });
            foreach (long value in ids)
            {
                id.Value = value;
                cmd.ExecuteNonQuery();
            }
        }
        foreach (var (from, to) in moves)
            MoveSongData(c, from, to);
        if (moves.Count > 0 && EditsReader.For(c) is { } edits)
        {
            using (edits)
            {
                foreach (var (_, to) in moves)
                    ApplyKeptEdits(c, edits, to);   // read at the new path before its edits came with it
            }
        }
        tx.Commit();
        ForgetTagNames();
    }

    /// <summary>
    /// Everything kept by a song's path, other than the index itself and the album art (which
    /// depends on the folder, and is found again). Add a table here when it's keyed by path.
    /// </summary>
    internal static readonly string[] SongDataTables =
        ["marks", "track_labels", "eq", "trims", "cues", "jumps", "manual_bpm", "bpm_ranges", "analysis", "tag_edits", "song_versions"];

    /// <summary>
    /// Of those, the ones where a song can have any number of rows: never cleared at the new path.
    /// server_songs: a song from a server that moved here stays linked to it, so a sync doesn't
    /// download it again (two servers' songs can share one of the DJ's own copies).
    /// </summary>
    private static readonly string[] SongListTables = ["playlist_entries", "plays", "server_songs"];

    /// <summary>
    /// Songs deleted from the drive, from Files (#385): what the DJ gave them (hearts, cues, EQ,
    /// labels, analysis) goes with them, so a new file later at that path starts fresh. Their plays
    /// stay in History.
    /// </summary>
    public void ForgetSongFiles(IReadOnlyList<string> paths)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        var path = cmd.Parameters.Add("$path", SqliteType.Text);
        foreach (string file in paths)
        {
            path.Value = file;
            foreach (string table in SongDataTables)
            {
                cmd.CommandText = $"DELETE FROM {table} WHERE path = $path;";
                cmd.ExecuteNonQuery();
            }
        }
        tx.Commit();
    }

    /// <summary>
    /// Songs whose files GZCrate took away again (#275): out of the index at once, as a scan would
    /// do once it finds them gone.
    /// </summary>
    public void RemoveSongFiles(IReadOnlyList<string> paths)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM tracks WHERE path = $path;";
            var path = cmd.Parameters.Add("$path", SqliteType.Text);
            foreach (string file in paths)
            {
                path.Value = file;
                cmd.ExecuteNonQuery();
            }
        }
        tx.Commit();
        ForgetTagNames();
    }

    /// <summary>A song copied (#325): the copy has what the original has; the original keeps it.</summary>
    public void CopySongFiles(IReadOnlyList<(string From, string To)> copies)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var (from, to) in copies)
            CopySongData(c, from, to);
        tx.Commit();
    }

    /// <summary>
    /// Songs moved out of the music folders (#325): gone from the library. What the DJ gave them goes
    /// with them and stays at the old place too, so a file put back by hand finds it there; their
    /// playlist entries and plays point to the new place.
    /// </summary>
    public void MoveSongFilesOut(IReadOnlyList<(string From, string To)> moves)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var (from, to) in moves)
        {
            using (var remove = c.CreateCommand())
            {
                remove.CommandText = "DELETE FROM tracks WHERE path = $path;";
                remove.Parameters.AddWithValue("$path", from);
                remove.ExecuteNonQuery();
            }
            CopySongData(c, from, to);
            using var cmd = c.CreateCommand();
            cmd.Parameters.AddWithValue("$from", from);
            cmd.Parameters.AddWithValue("$to", to);
            foreach (string table in SongListTables)
            {
                cmd.CommandText = $"UPDATE {table} SET path = $to WHERE path = $from;";
                cmd.ExecuteNonQuery();
            }
        }
        tx.Commit();
        ForgetTagNames();
    }

    private static void CopySongData(SqliteConnection c, string from, string to)
    {
        using var cmd = c.CreateCommand();
        cmd.Parameters.AddWithValue("$from", from);
        cmd.Parameters.AddWithValue("$to", to);
        foreach (string table in SongDataTables)
        {
            string columns = string.Join(", ", DataColumns(c, table));
            cmd.CommandText = $"DELETE FROM {table} WHERE path = $to; INSERT INTO {table} (path{(columns.Length > 0 ? ", " + columns : "")}) SELECT $to{(columns.Length > 0 ? ", " + columns : "")} FROM {table} WHERE path = $from;";
            cmd.ExecuteNonQuery();
        }
        KeepVersionChoice(c, to);
    }

    /// <summary>A table's columns other than the path and a number SQLite gives each row.</summary>
    private static List<string> DataColumns(SqliteConnection c, string table)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({table});";
        var all = new List<(string Name, string Type, int Key)>();
        using (var r = cmd.ExecuteReader())
            while (r.Read())
                all.Add((r.GetString(1), r.GetString(2), r.GetInt32(5)));
        bool oneKey = all.Count(x => x.Key > 0) == 1;
        return all.Where(x => x.Name != "path" && !(oneKey && x.Key > 0 && x.Type.Equals("INTEGER", StringComparison.OrdinalIgnoreCase)))
            .Select(x => x.Name).ToList();
    }

    /// <summary>
    /// A song renamed or moved: its marks, labels, EQ, trims, cues, jumps, BPMs and analysis go
    /// with it, replacing anything left at the new path by a file that was there before; and its
    /// playlist entries and plays (so the Played column) point to the new path.
    /// </summary>
    private static void MoveSongData(SqliteConnection c, string from, string to)
    {
        using var cmd = c.CreateCommand();
        cmd.Parameters.AddWithValue("$from", from);
        cmd.Parameters.AddWithValue("$to", to);
        foreach (string table in SongDataTables)
        {
            cmd.CommandText = $"DELETE FROM {table} WHERE path = $to; UPDATE {table} SET path = $to WHERE path = $from;";
            cmd.ExecuteNonQuery();
        }
        foreach (string table in SongListTables)
        {
            cmd.CommandText = $"UPDATE {table} SET path = $to WHERE path = $from;";
            cmd.ExecuteNonQuery();
        }
        KeepVersionChoice(c, to);
    }

    /// <summary>Every table a move updates.</summary>
    internal static IEnumerable<string> MovedTables => SongDataTables.Concat(SongListTables);

    // ───────────── Queries ─────────────

    public int GetTrackCount()
    {
        using var c = Open();
        return Convert.ToInt32(Scalar(c, "SELECT COUNT(*) FROM tracks;"));
    }

    /// <summary>Number of tracks directly in each folder (not recursive), per root.</summary>
    public IReadOnlyList<(long RootId, string Folder, int Count)> GetFolderCounts()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT root_id, folder, COUNT(*) FROM tracks GROUP BY root_id, folder;";
        using var r = cmd.ExecuteReader();
        var counts = new List<(long, string, int)>();
        while (r.Read())
            counts.Add((r.GetInt64(0), r.GetString(1), r.GetInt32(2)));
        return counts;
    }

    /// <summary>How far <c>~bpm:</c> searches reach either side unless the DJ chooses: the tempo slider's range.</summary>
    public const double DefaultNearBpm = 0.08;

    /// <summary>
    /// Finds tracks matching every word of <paramref name="text"/> (as word prefixes) in any tag,
    /// folder or file name, and any filters in it (<c>bpm:130-150</c>, <c>artist:basie</c>, <c>-rating:no</c>;
    /// see <see cref="SearchQuery"/>), within <paramref name="scope"/> and everything beneath it.
    /// Empty text lists everything in scope. Results are in folder order, as they appear on disk;
    /// with words, the best matches come first (title or artist, then other fields, then comments),
    /// each in folder order. A playlist keeps its own order; a smart one (#455) is its own search,
    /// where it looks, and <paramref name="text"/> with it.
    /// <paramref name="nearBpm"/> is how far <c>~bpm:</c> reaches either side (a fraction), unless
    /// the search says (<c>~bpm:140/5</c>). <paramref name="notInRoots"/>: music folders left out
    /// (the servers' downloads folder, searching My music, #318), which a playlist of songs or a smart
    /// one of a folder takes no notice of. <paramref name="onlyITunes"/>: only
    /// the songs iTunes or Music has (#97). <paramref name="venue"/>: the venue the DJ is at, for
    /// <c>played-here:</c> (#457).
    /// </summary>
    public IReadOnlyList<Track> Search(string? text, FolderScope? scope = null, CancellationToken cancellationToken = default,
        double nearBpm = DefaultNearBpm, long? playlist = null, IReadOnlyCollection<long>? notInRoots = null, bool onlyITunes = false,
        string? venue = null)
    {
        string? within = null;
        if (playlist is { } listId)
        {
            using var look = Open();
            if (ReadSmartPlaylist(look, listId) is var (search, searchIn))
            {
                (within, playlist) = (search, null);
                onlyITunes = searchIn == InITunes;
                if (searchIn is not null)
                    notInRoots = null;
                if (searchIn is not null && !onlyITunes && (scope = ScopeOf(searchIn)) is null)
                    return [];   // its folder isn't in a music folder any more
            }
            else
            {
                notInRoots = null;
            }
        }
        var query = SearchQuery.Parse(text, nearBpm: nearBpm, tagKeys: TagKeys(within + " " + text), venue: venue, within: within);

        // Within a playlist: its songs in its order, one row per entry (a song can be in it twice).
        var sql = new StringBuilder(playlist is null
            ? $"SELECT {TrackColumns} FROM tracks t {TrackJoins} WHERE 1 = 1"
            : $"SELECT {TrackColumns}, e.id AS entry_id, e.position AS entry_position FROM playlist_entries e " +
              $"JOIN tracks t ON t.path = e.path {TrackJoins} WHERE e.playlist_id = $playlist");
        foreach (string condition in query.Conditions)
            sql.Append(" AND ").Append(condition);
        if (scope is not null)
        {
            sql.Append(" AND t.root_id = $root");
            if (scope.Folder.Length > 0)
                sql.Append(" AND (t.folder = $folder OR substr(t.folder, 1, $prefixLength) = $prefix)");
        }
        if (notInRoots is { Count: > 0 })
            sql.Append($" AND t.root_id NOT IN ({string.Join(", ", notInRoots)})");
        if (onlyITunes)
            sql.Append(" AND its.path IS NOT NULL");   // iTunes' or Music's songs (#97), wherever they are
        sql.Append(playlist is null
            ? $" ORDER BY {(query.Ranking is { } ranking ? ranking + ", " : "")}t.root_id, t.folder COLLATE NOCASE, t.track_number, t.file_name COLLATE NOCASE;"
            : " ORDER BY e.position;");

        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql.ToString();
        foreach (var (name, value) in query.Parameters)
            cmd.Parameters.AddWithValue(name, value);
        if (playlist is not null)
            cmd.Parameters.AddWithValue("$playlist", playlist);
        if (scope is not null)
        {
            cmd.Parameters.AddWithValue("$root", scope.RootId);
            cmd.Parameters.AddWithValue("$folder", scope.Folder);
            cmd.Parameters.AddWithValue("$prefix", scope.Folder + "/");
            cmd.Parameters.AddWithValue("$prefixLength", scope.Folder.Length + 1);
        }

        using var r = cmd.ExecuteReader();
        var results = new List<Track>();
        var ordinals = new TrackOrdinals(r);
        int entryId = playlist is null ? -1 : r.GetOrdinal("entry_id"), entryPosition = playlist is null ? -1 : r.GetOrdinal("entry_position");
        while (r.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            Track track = ReadTrack(r, ordinals);
            if (playlist is not null)
                track = track.InPlaylist(r.GetInt64(entryId), r.GetInt32(entryPosition) + 1);
            results.Add(track);
        }
        r.Close();

        // A playlist shown whole also lists its songs from outside the library, and the missing.
        // Searched, it looks through the library's songs alone: the others have no tags indexed.
        if (playlist is { } id && query.Conditions.Count == 0 && scope is null)
        {
            results.AddRange(OutsideEntries(c, id, cancellationToken));
            results.Sort((x, y) => x.PlaylistNumber!.Value.CompareTo(y.PlaylistNumber!.Value));
        }
        return results;
    }

    /// <summary>
    /// The songs in these files, as Files shows them (#318): the library's own for those in it, the
    /// rest read from their tags with what the DJ gave them (hearts, cues, BPMs, labels, plays),
    /// kept by path as for any song. In the order given.
    /// </summary>
    public IReadOnlyList<Track> TracksForFiles(IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        var mine = FindTracks(paths);
        var tracks = new List<Track>(paths.Count);
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText =
            "SELECT e.path AS entry_path, " +
            "a.bpm AS detected_bpm, a.length_ms AS analyzed_ms, a.file_size AS analyzed_size, a.modified_utc AS analyzed_modified, " +
            "r.min AS range_min, r.max AS range_max, mb.bpm AS manual_bpm, m.rating AS rating, m.energy AS energy, " +
            PlaysAndLabelsOf("e.path") + " " +
            "FROM (SELECT $path AS path) e " +
            "LEFT JOIN analysis a ON a.path = e.path" + MarkJoins.Replace("t.path", "e.path") + ";";
        var path = cmd.Parameters.Add("$path", SqliteType.Text);
        foreach (string one in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (mine.TryGetValue(one, out Track? known))
            {
                tracks.Add(known);
                continue;
            }
            path.Value = one;
            using var r = cmd.ExecuteReader();
            if (r.Read())
                tracks.Add(OutsideTrack(r, one));
        }
        return tracks;
    }

    /// <summary>Tags of songs outside the library, read once per version of the file (#237).</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Track> _outsideTags = new();

    /// <summary>
    /// A playlist's songs that aren't in the library (#237): read from their files' tags, with the
    /// marks the DJ gave them (kept by path, as for any song), or by file name alone, missing.
    /// </summary>
    private List<Track> OutsideEntries(SqliteConnection c, long playlist, CancellationToken cancellationToken)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText =
            "SELECT e.id AS entry_id, e.position AS entry_position, e.path AS entry_path, " +
            "a.bpm AS detected_bpm, a.length_ms AS analyzed_ms, a.file_size AS analyzed_size, a.modified_utc AS analyzed_modified, " +
            "r.min AS range_min, r.max AS range_max, mb.bpm AS manual_bpm, m.rating AS rating, m.energy AS energy, " +
            PlaysColumns + ", lb.labels AS labels " +
            "FROM playlist_entries e LEFT JOIN tracks t ON t.path = e.path " +
            "LEFT JOIN analysis a ON a.path = e.path " + TrackJoins[(TrackJoins.IndexOf(" LEFT JOIN bpm_ranges", StringComparison.Ordinal) + 1)..].Replace("t.path", "e.path") +
            " WHERE e.playlist_id = $playlist AND t.id IS NULL;";
        cmd.Parameters.AddWithValue("$playlist", playlist);
        using var r = cmd.ExecuteReader();
        var entries = new List<Track>();
        while (r.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = r.GetString(r.GetOrdinal("entry_path"));
            entries.Add(OutsideTrack(r, path).InPlaylist(r.GetInt64(r.GetOrdinal("entry_id")), r.GetInt32(r.GetOrdinal("entry_position")) + 1));
        }
        return entries;
    }

    /// <summary>A song outside the library, from its tags (or its name, missing), with what the DJ gave it, from a row of the outside songs' columns.</summary>
    private Track OutsideTrack(SqliteDataReader r, string path)
    {
        {
            var file = new FileInfo(path);
            Track track = (file.Exists ? OutsideTags(file) : Missing(path)).CopyOfTags();
            if (file.Exists && !r.IsDBNull(r.GetOrdinal("analyzed_size")) && r.GetInt64(r.GetOrdinal("analyzed_size")) == file.Length
                && r.GetInt64(r.GetOrdinal("analyzed_modified")) == file.LastWriteTimeUtc.Ticks)
            {
                track.DetectedBpm = GetDouble(r, r.GetOrdinal("detected_bpm"));
                if (track.Duration <= TimeSpan.Zero)
                    track.Duration = TimeSpan.FromMilliseconds(r.GetInt64(r.GetOrdinal("analyzed_ms")));
            }
            track.BpmRange = r.IsDBNull(r.GetOrdinal("range_min")) ? null : new BpmRange(r.GetInt32(r.GetOrdinal("range_min")), r.GetInt32(r.GetOrdinal("range_max")));
            track.ManualBpm = GetDouble(r, r.GetOrdinal("manual_bpm"));
            track.Rating = (Rating)(GetInt(r, "rating") ?? 0);
            track.Energy = (Energy)(GetInt(r, "energy") ?? 0);
            track.LastPlayedUtc = r.IsDBNull(r.GetOrdinal("last_played")) ? null : new DateTime(r.GetInt64(r.GetOrdinal("last_played")), DateTimeKind.Utc);
            track.PlayCount = GetInt(r, "play_count") ?? 0;
            track.HistoryLastPlayedUtc = r.IsDBNull(r.GetOrdinal("history_played")) ? null : new DateTime(r.GetInt64(r.GetOrdinal("history_played")), DateTimeKind.Utc);
            track.Labels = ReadLabels(GetString(r, "labels"));
            return track;
        }
    }

    private Track OutsideTags(FileInfo file)
    {
        if (_outsideTags.TryGetValue(file.FullName, out Track? known) && known.FileSize == file.Length && known.ModifiedUtc == file.LastWriteTimeUtc)
            return known;
        Track read = TagReader.Read(0, file.DirectoryName!, file);
        _outsideTags[file.FullName] = read;
        return read;
    }

    private static Track Missing(string path) => new()
    {
        Path = path,
        Folder = System.IO.Path.GetDirectoryName(path) ?? "",
        FileName = System.IO.Path.GetFileName(path),
        IsMissing = true,
    };

    /// <summary>
    /// Turns user input into an FTS5 expression: each word becomes a quoted prefix term, all ANDed.
    /// Words are split exactly where the index tokenizer splits them (any non-alphanumeric), so
    /// "o'clock" searches for "o" and "clock" just as the tag was indexed. Only letters and digits
    /// survive, so no input can inject FTS syntax.
    /// </summary>
    internal static string? BuildMatchExpression(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var terms = new List<string>();
        var word = new StringBuilder();
        foreach (char ch in text + " ")
        {
            if (char.IsLetterOrDigit(ch))
            {
                word.Append(ch);
            }
            else if (word.Length > 0)
            {
                terms.Add($"\"{word}\"*");
                word.Clear();
            }
        }
        return terms.Count == 0 ? null : string.Join(' ', terms);
    }

    /// <summary>
    /// Turns quoted input into an FTS5 phrase: the words together, in order, the last one a prefix
    /// ("duke ellin" finds Duke Ellington). Split and cleaned like <see cref="BuildMatchExpression"/>.
    /// </summary>
    internal static string? BuildPhraseExpression(string? text) =>
        BuildMatchExpression(text) is { } words ? $"\"{words.Replace("\"", "").Replace("*", "")}\"*" : null;

    private static Track ReadTrack(SqliteDataReader r) => ReadTrack(r, new TrackOrdinals(r));

    private static Track ReadTrack(SqliteDataReader r, TrackOrdinals o) => new()
    {
        Id = r.GetInt64(o.Id),
        RootId = r.GetInt64(o.RootId),
        Path = r.GetString(o.Path),
        Folder = r.GetString(o.Folder),
        FileName = r.GetString(o.FileName),
        FileSize = r.GetInt64(o.FileSize),
        ModifiedUtc = new DateTime(r.GetInt64(o.ModifiedUtc), DateTimeKind.Utc),
        Title = GetString(r, o.Title),
        Artist = GetString(r, o.Artist),
        Album = GetString(r, o.Album),
        AlbumArtist = GetString(r, o.AlbumArtist),
        Genre = GetString(r, o.Genre),
        Comment = GetString(r, o.Comment),
        Grouping = GetString(r, o.Grouping),
        Year = GetInt(r, o.Year),
        TrackNumber = GetInt(r, o.TrackNumber),
        TagBpm = GetDouble(r, o.TagBpm),
        Tags = SongTags.Decode(GetString(r, o.Tags)),
        DetectedBpm = GetDouble(r, o.DetectedBpm),
        BpmRange = r.IsDBNull(o.RangeMin) ? null : new BpmRange(r.GetInt32(o.RangeMin), r.GetInt32(o.RangeMax)),
        ManualBpm = GetDouble(r, o.ManualBpm),
        Duration = TimeSpan.FromMilliseconds(r.GetInt64(o.Duration)),
        Rating = (Rating)(GetInt(r, o.Rating) ?? 0),
        Energy = (Energy)(GetInt(r, o.Energy) ?? 0),
        LastPlayedUtc = r.IsDBNull(o.LastPlayed) ? null : new DateTime(r.GetInt64(o.LastPlayed), DateTimeKind.Utc),
        PlayCount = GetInt(r, o.PlayCount) ?? 0,
        HistoryLastPlayedUtc = r.IsDBNull(o.HistoryPlayed) ? null : new DateTime(r.GetInt64(o.HistoryPlayed), DateTimeKind.Utc),
        Labels = ReadLabels(GetString(r, o.Labels)),
        VersionKey = GetString(r, o.VersionKey),
        VersionCount = (int)r.GetInt64(o.VersionCount),
        IsFirstVersion = r.GetInt64(o.VersionFirst) != 0,
    };

    /// <summary>Where each of a track's columns is in a result, looked up once per query rather than once per row.</summary>
    private sealed class TrackOrdinals(SqliteDataReader r)
    {
        public readonly int Id = r.GetOrdinal("id"), RootId = r.GetOrdinal("root_id"), Path = r.GetOrdinal("path"),
            Folder = r.GetOrdinal("folder"), FileName = r.GetOrdinal("file_name"), FileSize = r.GetOrdinal("file_size"),
            ModifiedUtc = r.GetOrdinal("modified_utc"), Title = r.GetOrdinal("title"), Artist = r.GetOrdinal("artist"),
            Album = r.GetOrdinal("album"), AlbumArtist = r.GetOrdinal("album_artist"), Genre = r.GetOrdinal("genre"),
            Comment = r.GetOrdinal("comment"), Grouping = r.GetOrdinal("grouping"), Year = r.GetOrdinal("year"), TrackNumber = r.GetOrdinal("track_number"),
            TagBpm = r.GetOrdinal("bpm"), DetectedBpm = r.GetOrdinal("detected_bpm"), RangeMin = r.GetOrdinal("range_min"),
            RangeMax = r.GetOrdinal("range_max"), ManualBpm = r.GetOrdinal("manual_bpm"), Duration = r.GetOrdinal("length_ms"),
            Rating = r.GetOrdinal("rating"), Energy = r.GetOrdinal("energy"), LastPlayed = r.GetOrdinal("last_played"),
            PlayCount = r.GetOrdinal("play_count"), HistoryPlayed = r.GetOrdinal("history_played"), Labels = r.GetOrdinal("labels"), Tags = r.GetOrdinal("tags"),
            VersionKey = r.GetOrdinal("version_key"), VersionCount = r.GetOrdinal("version_count"), VersionFirst = r.GetOrdinal("version_first");
    }

    /// <summary>A track row plus what the app knows about it: detected BPM, any chosen BPM range, and the DJ's marks.</summary>
    private const string TrackColumns =
        "t.*, a.bpm AS detected_bpm, r.min AS range_min, r.max AS range_max, mb.bpm AS manual_bpm, m.rating AS rating, m.energy AS energy, " +
        PlaysColumns + ", lb.labels AS labels, " +
        // Its versions (#9): how many, by the index on the key, and whether it's the DJ's first.
        "(SELECT COUNT(*) FROM tracks v WHERE v.version_key = t.version_key) AS version_count, IFNULL(sv.first, 0) AS version_first, " +
        // A file whose tags give no length (its audio behind a damaged tag, #220): as long as the analysis found.
        "CASE WHEN t.duration_ms > 0 THEN t.duration_ms ELSE COALESCE(a.length_ms, 0) END AS length_ms";
    private const string TrackJoins = JoinAnalysis + MarkJoins +
        " LEFT JOIN (SELECT path, MAX(played_utc) AS last_played, COUNT(*) AS play_count FROM plays GROUP BY path) lp ON lp.path = t.path " +
        "LEFT JOIN itunes_songs its ON its.path = t.path " +
        "LEFT JOIN (SELECT tl.path, group_concat(l.name, char(31)) AS labels FROM track_labels tl JOIN labels l ON l.id = tl.label_id " +
        "GROUP BY tl.path) lb ON lb.path = t.path";

    /// <summary>The DJ's marks on a song: a BPM range or BPM of their own, its heart and energy.</summary>
    private const string MarkJoins =
        " LEFT JOIN bpm_ranges r ON r.path = t.path LEFT JOIN manual_bpm mb ON mb.path = t.path LEFT JOIN marks m ON m.path = t.path" +
        " LEFT JOIN song_versions sv ON sv.path = t.path";

    /// <summary>
    /// What <see cref="TrackColumns"/> and <see cref="TrackJoins"/> give, for a song or a few looked
    /// up by path (#360). The joins group the whole of History and every label once per query: right
    /// for a list of thousands, but a song read alone paid for all of it, 40-80 ms each with a few
    /// years of History, and History reading a night's songs one by one froze the window for seconds.
    /// Here each song's plays and labels are looked up by its path.
    /// </summary>
    private static readonly string OneTrackColumns = TrackColumns.Replace(
        PlaysColumns + ", lb.labels AS labels", PlaysAndLabelsOf("t.path"), StringComparison.Ordinal);

    /// <summary>
    /// A song's last play and play count: GZJam's History (lp) with what iTunes or Music counted
    /// (its, #97), added together. iTunes' plays never go into History: they'd be nights that
    /// never happened.
    /// </summary>
    private const string PlaysColumns =
        "NULLIF(MAX(IFNULL(lp.last_played, 0), IFNULL(its.last_played, 0)), 0) AS last_played, " +
        "IFNULL(lp.play_count, 0) + IFNULL(its.play_count, 0) AS play_count, lp.last_played AS history_played";

    private const string OneTrackJoins = JoinAnalysis + MarkJoins;

    /// <summary>A song's last play, play count and labels, by its path (an index lookup each).</summary>
    private static string PlaysAndLabelsOf(string path) =>
        $"NULLIF(MAX(IFNULL((SELECT MAX(played_utc) FROM plays WHERE path = {path}), 0), " +
        $"IFNULL((SELECT last_played FROM itunes_songs WHERE path = {path}), 0)), 0) AS last_played, " +
        $"(SELECT COUNT(*) FROM plays WHERE path = {path}) + IFNULL((SELECT play_count FROM itunes_songs WHERE path = {path}), 0) AS play_count, " +
        $"(SELECT MAX(played_utc) FROM plays WHERE path = {path}) AS history_played, " +
        $"(SELECT group_concat(l.name, char(31)) FROM track_labels tl JOIN labels l ON l.id = tl.label_id WHERE tl.path = {path}) AS labels";

    /// <summary>Joins a track's analysis, if there is one for the file as it is now.</summary>
    private const string JoinAnalysis =
        "LEFT JOIN analysis a ON a.path = t.path AND a.file_size = t.file_size AND a.modified_utc = t.modified_utc";

    private static string? GetString(SqliteDataReader r, string column) => GetString(r, r.GetOrdinal(column));

    private static string? GetString(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static int? GetInt(SqliteDataReader r, string column) => GetInt(r, r.GetOrdinal(column));

    private static int? GetInt(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt32(i);

    private static double? GetDouble(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDouble(i);

    private static object Db(string? value) => string.IsNullOrWhiteSpace(value) ? DBNull.Value : value;

    private static void Execute(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }
}
