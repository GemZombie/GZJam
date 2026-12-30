using System.ComponentModel;
using GZJam.Library;
using GZJam.UI;
using Microsoft.Data.Sqlite;

namespace GZCrate.App;

/// <summary>
/// Where the albums listed are (#515): My music (GZJam's library), or a folder the DJ opened, a
/// download or a USB stick, say. A folder's songs are read into a small library of its own, made
/// for as long as GZCrate is open, so every tool works on them as on the collection, and GZJam's
/// library knows nothing of them. Each place keeps its own changes not saved, and its own Undo.
/// </summary>
internal sealed class SongPlace : INotifyPropertyChanged, IDisposable
{
    private readonly CancellationTokenSource _closed = new();
    private object? _lastJob;
    private string _summary = "";
    private string? _library;   // the folder its own library is in

    /// <summary>GZJam's library.</summary>
    public SongPlace(LibraryDatabase? library) => (Name, Database) = ("My music", library);

    /// <summary>A folder, read when it's first opened.</summary>
    public SongPlace(string folder)
    {
        Folder = folder;
        Name = NameOf(folder);
        _summary = folder;
    }

    public string Name { get; }

    /// <summary>The folder opened; null for My music.</summary>
    public string? Folder { get; }

    public bool IsMusic => Folder is null;

    /// <summary>What the tip says: the whole path.</summary>
    public string Tip => Folder ?? "Your music folders, as GZJam has them";

    /// <summary>"3 albums · 40 songs", "Reading…", or that it isn't there.</summary>
    public string Summary
    {
        get => _summary;
        set
        {
            if (_summary == value)
                return;
            _summary = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Summary)));
        }
    }

    /// <summary>GZJam's library, or the folder's own; null until it's read.</summary>
    public LibraryDatabase? Database { get; private set; }

    public IReadOnlyList<Album> Albums
    {
        get;
        set => (field, _byFolder) = (value, null);
    } = [];

    private Dictionary<string, Album>? _byFolder;

    /// <summary>The album in a folder on disk.</summary>
    public Album? AlbumIn(string folder) => (_byFolder ??= Albums.ToDictionary(a => a.FullFolder, StringComparer.Ordinal)).GetValueOrDefault(folder);

    /// <summary>The rows made, by folder: changes not saved stay on them.</summary>
    public Dictionary<string, List<SongRow>> Rows { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, AlbumCover> NewCovers { get; } = new(StringComparer.Ordinal);

    public HashSet<SongRow> Changed { get; } = [];

    /// <summary>Changes that can't be saved, and why.</summary>
    public Dictionary<SongRow, string> Problems { get; } = [];

    public bool HasChanges => Changed.Count > 0 || NewCovers.Count > 0;

    /// <summary>What Undo puts back; a job replaced lets go of its backups.</summary>
    public object? LastJob
    {
        get => _lastJob;
        set
        {
            if (!ReferenceEquals(value, _lastJob))
                (_lastJob as IDisposable)?.Dispose();
            _lastJob = value;
        }
    }

    public AlbumArtCache? Art { get; set; }

    /// <summary>What was open when another place was gone to: an album's folder, or null for all of it.</summary>
    public string? OpenFolder { get; set; }

    /// <summary>"Downloads", "SANDISK (E:)", or a folder's own name.</summary>
    private static string NameOf(string folder)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        return name.Length > 0 ? name
            : FileSources.Sticks().Concat(FileSources.Drives()).FirstOrDefault(p => SameFolder(p.Path, folder))?.Name ?? folder;
    }

    public static bool SameFolder(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b),
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a folder is on a USB stick or a network drive: what's there is copied, unless the DJ says otherwise.</summary>
    public static bool ComesAndGoes(string folder) =>
        !RecycleBin.CanRecycle(folder) || FileSources.Sticks().Any(s => SameFolder(s.Path, folder) || FileSources.IsIn(folder, s.Path));

    /// <summary>
    /// Reads a folder's songs, or what changed in it since. The albums found; null when the folder
    /// isn't there (a stick pulled out) or it was closed meanwhile.
    /// </summary>
    public async Task<IReadOnlyList<Album>?> ReadAsync()
    {
        if (Folder is not { } folder)
            return Albums;
        Summary = "Reading…";
        var progress = new Progress<ScanProgress>(p =>
        {
            if (!_closed.IsCancellationRequested && _reading)
                Summary = p.FilesToRead == 0 ? "Reading…" : $"Reading: {p.FilesRead:N0} of {p.FilesToRead:N0} songs…";
        });
        _reading = true;
        try
        {
            var stop = _closed.Token;
            var albums = await Task.Run(() =>
            {
                if (!Directory.Exists(folder))
                    return null;
                var database = Database ??= OwnLibrary();
                var root = database.GetRoots().FirstOrDefault() ?? database.AddRoot(folder);
                new LibraryScanner(database).Scan(root, progress, cancellationToken: stop);
                return Album.FromSongs(database.Search(null));
            }, stop);
            _reading = false;
            if (albums is null)
                Summary = "It isn't there: plug the drive in, and click it again";
            return albums;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SqliteException)
        {
            _reading = false;
            Summary = $"Couldn't be read: {e.Message.TrimEnd('.')}";
            return null;
        }
        finally
        {
            _reading = false;
        }
    }

    private bool _reading;

    /// <summary>Where the folders' own libraries are, and are cleaned up from if GZCrate didn't close properly.</summary>
    private static string OwnLibraries => Path.Combine(Path.GetTempPath(), "GZCrate", "folders");

    private LibraryDatabase OwnLibrary()
    {
        _library = Directory.CreateDirectory(Path.Combine(OwnLibraries, Guid.NewGuid().ToString("N"))).FullName;
        return new LibraryDatabase(Path.Combine(_library, "library.db"));
    }

    /// <summary>Its small pictures, beside its library.</summary>
    public string? ArtFolder => _library is null ? null : Path.Combine(_library, "art");

    /// <summary>Takes away libraries left by a crash: a day old, so another GZCrate's stay.</summary>
    public static void CleanUp()
    {
        try
        {
            if (!Directory.Exists(OwnLibraries))
                return;
            foreach (string left in Directory.EnumerateDirectories(OwnLibraries).Where(d => Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-1)).ToList())
                Directory.Delete(left, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // In use, or not ours: next time.
        }
    }

    public void Dispose()
    {
        _closed.Cancel();
        LastJob = null;   // its backups on disk go
        Art?.Dispose();
        if (_library is null)
            return;
        try
        {
            SqliteConnection.ClearAllPools();   // idle connections only: the file can't be deleted while one has it
            Directory.Delete(_library, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Still being read: taken away another day.
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>The folders open beside My music, kept from one run to the next.</summary>
internal sealed record FolderSettings
{
    public IReadOnlyList<string> Folders { get; init; } = [];

    public static string DefaultFile => Path.Combine(GZJamPaths.SettingsDirectory, "gzcrate-folders.json");
}

/// <summary>How songs were last added to the music (#515).</summary>
internal sealed record AddSettings
{
    /// <summary>The folder in My music; empty until chosen (the first music folder is offered).</summary>
    public string Into { get; init; } = "";

    /// <summary>Named from their tags, rather than as they are.</summary>
    public bool ByTags { get; init; }

    public string Pattern { get; init; } = RipSettings.DefaultPattern;

    public static string DefaultFile => Path.Combine(GZJamPaths.SettingsDirectory, "gzcrate-add.json");
}
