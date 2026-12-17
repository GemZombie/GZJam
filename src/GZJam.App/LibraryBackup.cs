using System.IO.Compression;
using System.Text.Json;
using GZJam.Library;
using Microsoft.Data.Sqlite;

namespace GZJam.App;

/// <summary>
/// Backing up and restoring the library (#84): everything the DJ has given their songs (hearts,
/// labels, cues, trims, EQ, BPMs, playlists, History) and the waveforms and analysis, so a
/// restore needs nothing worked out again, in one ".gzjam" file with the settings. It's a zip:
/// <c>library.db</c>, <c>settings.json</c> and <c>backup.json</c> (what it holds). The music
/// files aren't in it: GZJam never changes them. Restoring is done at the next start, before
/// the library is opened, and the library it replaces is kept aside, as starting over does.
/// </summary>
internal static class LibraryBackup
{
    public const string Extension = LibraryBackupFile.Extension;

    /// <summary>Automatic copies, beside the library: one a day GZJam (or GZCrate, before it changes anything) is opened, the last few kept.</summary>
    public const string AutomaticFolder = LibraryBackupFile.AutomaticFolder;
    public const int AutomaticKept = LibraryBackupFile.AutomaticKept;

    /// <summary>Where a restore waits for the next start, beside the library.</summary>
    private const string PendingFolder = "restore";

    private const string LibraryEntry = LibraryBackupFile.LibraryEntry;
    private const string SettingsEntry = LibraryBackupFile.SettingsEntry;
    private const string InfoEntry = LibraryBackupFile.InfoEntry;

    private static readonly JsonSerializerOptions JsonOptions = LibraryBackupFile.JsonOptions;

    /// <summary>"GZJam backup 2026-10-25.gzjam"</summary>
    public static string SuggestedName(DateTime now) => $"GZJam backup {now:yyyy-MM-dd}{Extension}";

    /// <summary>
    /// Backs up the library (while it's in use) and <paramref name="settingsJson"/> to
    /// <paramref name="destination"/>, replacing it whole or not at all. Returns what it holds.
    /// </summary>
    public static BackupInfo Create(LibraryDatabase database, string settingsJson, string destination) =>
        LibraryBackupFile.Create(database, settingsJson, destination, About.Version);

    /// <summary>What a backup holds, read from it.</summary>
    /// <exception cref="InvalidDataException">It isn't a GZJam backup, or it's damaged.</exception>
    public static BackupInfo Read(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (zip.GetEntry(LibraryEntry) is null || zip.GetEntry(InfoEntry) is not { } entry)
                throw new InvalidDataException("It isn't a GZJam backup.");
            using var reader = new StreamReader(entry.Open());
            return JsonSerializer.Deserialize<BackupInfo>(reader.ReadToEnd(), JsonOptions)
                ?? throw new InvalidDataException("It isn't a GZJam backup.");
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new InvalidDataException("It isn't a GZJam backup, or it's damaged.", ex);
        }
    }

    /// <summary>
    /// Readies a backup to be restored at the next start: unpacks it beside the library, and
    /// checks this GZJam can open it.
    /// </summary>
    /// <exception cref="InvalidDataException">It isn't a GZJam backup, or it's damaged.</exception>
    /// <exception cref="LibraryTooNewException">It's from a newer GZJam, which this one can't read.</exception>
    public static void Stage(string backupPath, string dataDirectory)
    {
        string pending = Path.Combine(dataDirectory, PendingFolder);
        TryDelete(pending);
        Directory.CreateDirectory(pending);
        try
        {
            using (var zip = ZipFile.OpenRead(backupPath))
            {
                if (zip.GetEntry(LibraryEntry) is not { } library || zip.GetEntry(InfoEntry) is not { } info)
                    throw new InvalidDataException("It isn't a GZJam backup.");
                library.ExtractToFile(Path.Combine(pending, LibraryEntry));
                info.ExtractToFile(Path.Combine(pending, InfoEntry));
                zip.GetEntry(SettingsEntry)?.ExtractToFile(Path.Combine(pending, SettingsEntry));
            }
            string staged = Path.Combine(pending, LibraryEntry);
            if (LibraryDatabase.CheckCanOpen(staged) is { } tooNew)
                throw tooNew;
            if (!LooksLikeALibrary(staged))
                throw new InvalidDataException("Its library is damaged.");
        }
        catch
        {
            SqliteConnection.ClearAllPools();
            TryDelete(pending);
            throw;
        }
    }

    private static bool LooksLikeALibrary(string path)
    {
        try
        {
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA quick_check; SELECT COUNT(*) FROM tracks;";
            using var r = cmd.ExecuteReader();
            return r.Read() && r.GetString(0) == "ok";
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    // ───────────── Restoring where the music lives somewhere else (#112) ─────────────

    /// <summary>The backup's music folders that aren't on this computer.</summary>
    public static IReadOnlyList<string> MissingMusicFolders(BackupInfo info) => info.MusicFolders.Where(f => !Directory.Exists(f)).ToList();

    /// <summary>The readied backup's songs in one of its music folders, by path.</summary>
    public static IReadOnlyList<string> StagedSongs(string dataDirectory, string musicFolder)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dataDirectory, PendingFolder, LibraryEntry),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT t.path FROM tracks t JOIN roots r ON r.id = t.root_id WHERE r.path = $root;";
        cmd.Parameters.AddWithValue("$root", musicFolder);
        using var r = cmd.ExecuteReader();
        var songs = new List<string>();
        while (r.Read())
            songs.Add(r.GetString(0));
        return songs;
    }

    /// <summary>How many of a music folder's <paramref name="songs"/> are in their places under <paramref name="to"/>.</summary>
    public static int CountFound(IReadOnlyList<string> songs, string from, string to) =>
        songs.Count(song => LibraryDatabase.MovedPath(song, from, to) is { } moved && File.Exists(moved));

    /// <summary>
    /// Where a music folder that isn't on this computer likely is now: a folder of the same name
    /// (among <paramref name="lookIn"/>, the Music folder, the home folder, each drive and outside
    /// disk) with the backup's songs in it, the most of them. Null if none has any.
    /// </summary>
    public static string? Suggest(string from, IReadOnlyList<string> songs, IEnumerable<string> lookIn)
    {
        string name = from.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        if (name.Length == 0 || songs.Count == 0)
            return null;
        var sample = songs.Where((_, i) => i % Math.Max(1, songs.Count / 40) == 0).Take(40).ToList();
        var places = new List<string>(lookIn);
        string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        places.AddRange([music, home]);
        if (name.Equals("Music", StringComparison.OrdinalIgnoreCase) || name.Equals("My Music", StringComparison.OrdinalIgnoreCase))
            places.Add(Path.Combine(music, ".."));   // the Music folder itself, as a folder of that name
        foreach (string disks in new[] { "/Volumes", $"/media/{Environment.UserName}", $"/run/media/{Environment.UserName}", "/mnt" })
            places.AddRange(Children(disks));
        try
        {
            places.AddRange(DriveInfo.GetDrives().Where(d => d.IsReady).Select(d => d.RootDirectory.FullName));
        }
        catch (IOException)
        {
        }

        var candidates = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (string place in places.Where(p => p.Length > 0))
        {
            string full = Path.GetFullPath(place);
            if (Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar)).Equals(name, StringComparison.OrdinalIgnoreCase))
                candidates.Add(full);
            candidates.Add(Path.Combine(full, name));
        }
        return candidates.Where(Directory.Exists)
            .Select(c => (Folder: c, Found: CountFound(sample, from, c)))
            .Where(c => c.Found > 0)
            .OrderByDescending(c => c.Found)
            .Select(c => c.Folder)
            .FirstOrDefault();
    }

    private static IEnumerable<string> Children(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.GetDirectories(folder) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// Moves the readied backup's music folders where they are on this computer (the library's
    /// paths, and the folder its Settings had open), and notes it for saying once it's open.
    /// </summary>
    public static void MoveStaged(string dataDirectory, IReadOnlyList<(string From, string To)> moves, IReadOnlyList<string> notes)
    {
        string pending = Path.Combine(dataDirectory, PendingFolder);
        if (moves.Count > 0)
            LibraryDatabase.MoveMusicFolders(Path.Combine(pending, LibraryEntry), moves);

        string settings = Path.Combine(pending, SettingsEntry);
        if (moves.Count > 0)
            ChangeSettings(settings, json =>
            {
                bool changed = false;
                if (json["SelectedRootPath"]?.GetValue<string>() is { } open && moves.FirstOrDefault(m => m.From == open) is { To: { } to })
                {
                    json["SelectedRootPath"] = to;
                    changed = true;
                }
                // Where songs from music servers go (#290), and those kept from them (#285): in a music folder that moved, or one itself.
                foreach (string setting in (string[])[nameof(AppSettings.ServerDownloadsFolder), nameof(AppSettings.ServerKeepFolder)])
                    if (json[setting]?.GetValue<string>() is { Length: > 0 } folder
                        && moves.Select(m => LibraryDatabase.MovedPath(folder, m.From, m.To)).FirstOrDefault(p => p is not null) is { } moved)
                    {
                        json[setting] = moved;
                        changed = true;
                    }
                return changed;
            });

        string infoPath = Path.Combine(pending, InfoEntry);
        BackupInfo info = JsonSerializer.Deserialize<BackupInfo>(File.ReadAllText(infoPath), JsonOptions)!;
        File.WriteAllText(infoPath, JsonSerializer.Serialize(info with { Moved = notes }, JsonOptions));
        SqliteConnection.ClearAllPools();
    }

    /// <summary>Changes a settings file's JSON in place, if <paramref name="change"/> says it changed it.</summary>
    private static void ChangeSettings(string settings, Func<System.Text.Json.Nodes.JsonObject, bool> change)
    {
        if (File.Exists(settings) && System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(settings)) is System.Text.Json.Nodes.JsonObject json
            && change(json))
            File.WriteAllText(settings, json.ToJsonString(JsonOptions));
    }

    /// <summary>
    /// Settings restored from another computer (#290): a downloads folder for music servers that
    /// isn't on this one (another user's, another drive, a Windows path on a Mac) is forgotten, so
    /// songs go to this computer's own place for them rather than somewhere that doesn't belong here.
    /// </summary>
    internal static void ForgetMissingDownloadsFolder(string settingsFile) => ChangeSettings(settingsFile, json =>
    {
        if (json[nameof(AppSettings.ServerDownloadsFolder)]?.GetValue<string>() is not { Length: > 0 } folder
            || Path.IsPathFullyQualified(folder) && Directory.Exists(folder))
            return false;
        json.Remove(nameof(AppSettings.ServerDownloadsFolder));
        return true;
    });

    /// <summary>Lets go of a readied restore the DJ thought better of.</summary>
    public static void Unstage(string dataDirectory)
    {
        SqliteConnection.ClearAllPools();
        TryDelete(Path.Combine(dataDirectory, PendingFolder));
    }

    /// <summary>
    /// If a restore was readied: moves the library aside, puts the backup's in its place, and its
    /// settings in place of these (kept aside too). Returns what was restored and where the old
    /// library went; otherwise null. Called as GZJam starts, before the settings are read.
    /// </summary>
    public static (BackupInfo Restored, string Kept)? ApplyPending(string databasePath, string settingsFile)
    {
        string dataDirectory = Path.GetDirectoryName(Path.GetFullPath(databasePath))!;
        string pending = Path.Combine(dataDirectory, PendingFolder);
        string staged = Path.Combine(pending, LibraryEntry);
        if (!File.Exists(staged))
            return null;

        BackupInfo info = JsonSerializer.Deserialize<BackupInfo>(File.ReadAllText(Path.Combine(pending, InfoEntry)), JsonOptions)!;
        string kept = LibraryReset.MoveAside(databasePath, "before restoring a backup");
        File.Move(staged, databasePath);
        string settings = Path.Combine(pending, SettingsEntry);
        if (File.Exists(settings))
        {
            if (File.Exists(settingsFile))
                File.Copy(settingsFile, Path.Combine(kept, SettingsEntry), overwrite: true);
            Directory.CreateDirectory(Path.GetDirectoryName(settingsFile)!);
            File.Move(settings, settingsFile, overwrite: true);
            ForgetMissingDownloadsFolder(settingsFile);
        }
        TryDelete(pending);
        return (info, kept);
    }

    /// <summary>
    /// The automatic copy: if none has been made today, backs up into the "backups" folder beside
    /// the library, and lets go of the oldest beyond <see cref="AutomaticKept"/>. Returns the new
    /// copy's path, or null if today's was already made.
    /// </summary>
    public static string? KeepAutomatic(LibraryDatabase database, string settingsJson, DateTime now) =>
        LibraryBackupFile.KeepAutomatic(database, settingsJson, now, About.Version);

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Couldn't delete {directory}", ex);
        }
    }
}
