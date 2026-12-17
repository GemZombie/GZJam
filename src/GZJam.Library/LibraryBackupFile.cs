using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace GZJam.Library;

/// <summary>What a backup holds, as it says of itself: when, from which GZJam, and how much.</summary>
public sealed record BackupInfo(DateTime Created, string GZJamVersion, int Songs, int Playlists, int Nights, int MarkedSongs,
    IReadOnlyList<string> MusicFolders)
{
    /// <summary>Restored where the music lives somewhere else (#112): each music folder moved, as said once it's open.</summary>
    public IReadOnlyList<string>? Moved { get; init; }
}

/// <summary>
/// Making a backup of the library (#84), shared so GZCrate keeps the same daily copy GZJam does
/// before it changes anything (#76). One ".gzjam" file, a zip: <c>library.db</c>,
/// <c>settings.json</c> and <c>backup.json</c> (what it holds). Restoring is GZJam's.
/// </summary>
public static class LibraryBackupFile
{
    public const string Extension = ".gzjam";

    /// <summary>Automatic copies, beside the library: one a day, the last few kept.</summary>
    public const string AutomaticFolder = "backups";
    public const int AutomaticKept = 5;

    public const string LibraryEntry = "library.db";
    public const string SettingsEntry = "settings.json";
    public const string InfoEntry = "backup.json";

    public static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>
    /// Backs up the library (while it's in use) and <paramref name="settingsJson"/> to
    /// <paramref name="destination"/>, replacing it whole or not at all. Returns what it holds;
    /// <paramref name="version"/> is the app making it.
    /// </summary>
    public static BackupInfo Create(LibraryDatabase database, string settingsJson, string destination, string version)
    {
        string work = Directory.CreateTempSubdirectory("gzjam-backup-").FullName;
        try
        {
            string copy = Path.Combine(work, LibraryEntry);
            database.BackUpTo(copy);
            BackupInfo info = Describe(copy, DateTime.Now, version);

            string temp = destination + ".tmp";
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(copy, LibraryEntry, CompressionLevel.Optimal);
                Write(zip, SettingsEntry, settingsJson);
                Write(zip, InfoEntry, JsonSerializer.Serialize(info, JsonOptions));
            }
            File.Move(temp, destination, overwrite: true);
            return info;
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A temporary copy left behind; the backup itself is whole.
            }
        }
    }

    /// <summary>
    /// The automatic copy: if none has been made today, backs up into the "backups" folder beside
    /// the library, and lets go of the oldest beyond <see cref="AutomaticKept"/>. Returns the new
    /// copy's path, or null if today's was already made.
    /// </summary>
    public static string? KeepAutomatic(LibraryDatabase database, string settingsJson, DateTime now, string version)
    {
        string folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(database.DatabasePath))!, AutomaticFolder);
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, $"GZJam automatic backup {now:yyyy-MM-dd}{Extension}");
        if (File.Exists(path))
            return null;
        Create(database, settingsJson, path, version);
        foreach (string old in Directory.GetFiles(folder, "GZJam automatic backup *" + Extension).Order(StringComparer.Ordinal)
                     .SkipLast(AutomaticKept))
            File.Delete(old);
        return path;
    }

    private static void Write(ZipArchive zip, string name, string text)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open());
        writer.Write(text);
    }

    /// <summary>Counts what a library copy holds.</summary>
    private static BackupInfo Describe(string databasePath, DateTime created, string version)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        c.Open();
        int Count(string sql)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
        var folders = new List<string>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT path FROM roots ORDER BY path;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                folders.Add(r.GetString(0));
        }
        return new BackupInfo(created, version,
            Count("SELECT COUNT(*) FROM tracks;"),
            Count("SELECT COUNT(*) FROM playlists;"),
            Count("SELECT COUNT(*) FROM sessions;"),
            Count("SELECT COUNT(*) FROM (SELECT path FROM marks UNION SELECT path FROM track_labels UNION SELECT path FROM cues);"),
            folders);
    }
}
