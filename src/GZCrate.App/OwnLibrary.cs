using GZJam.Library;
using Microsoft.Data.Sqlite;

namespace GZCrate.App;

/// <summary>
/// An empty library of GZCrate's own, for as long as it's open (#547). GZJam's isn't told of songs it
/// doesn't have, so the small pictures of their covers are kept here; and when GZJam has no library
/// yet, the tools work with this one.
/// </summary>
internal sealed class OwnLibrary : IDisposable
{
    private readonly string _folder;

    public OwnLibrary()
    {
        _folder = Directory.CreateDirectory(Path.Combine(All, Guid.NewGuid().ToString("N"))).FullName;
        Database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
    }

    private static string All => Path.Combine(Path.GetTempPath(), "GZCrate", "folders");

    public LibraryDatabase Database { get; }

    public string ArtFolder => Path.Combine(_folder, "art");

    /// <summary>Takes away those left by a crash: a day old, so another GZCrate's stay.</summary>
    public static void CleanUp()
    {
        try
        {
            if (!Directory.Exists(All))
                return;
            foreach (string left in Directory.EnumerateDirectories(All).Where(d => Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-1)).ToList())
                Directory.Delete(left, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // In use, or not ours: next time.
        }
    }

    public void Dispose()
    {
        try
        {
            SqliteConnection.ClearAllPools();   // idle connections only: the file can't be deleted while one has it
            Directory.Delete(_folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Still being read: taken away another day.
        }
    }
}
