using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using GZJam.Library;

namespace GZJam.App.ViewModels;

/// <summary>
/// An iTunes or Music library as a source (#97), in Settings › Library: on, GZJam reads the XML file
/// iTunes or Music shares, at startup and again each time it changes, and keeps its playlists, a heart
/// from its stars, its plays and typed BPMs in step. Only read: nothing is written to iTunes.
/// The reading is on a worker thread, never the window's or the sound's.
/// </summary>
public sealed partial class ITunesViewModel : ObservableObject, IDisposable
{
    /// <summary>How long the file must be left alone before it's read again: iTunes writes it in bursts.</summary>
    internal TimeSpan QuietFor { get; set; } = TimeSpan.FromSeconds(5);

    private readonly MainWindowViewModel _owner;
    private readonly LibraryDatabase _database;
    private readonly AppSettings _settings;
    private readonly SemaphoreSlim _reading = new(1, 1);
    private FileSystemWatcher? _watcher;
    private Timer? _quiet;
    private bool _disposed;

    public ITunesViewModel(MainWindowViewModel owner, LibraryDatabase database, AppSettings settings)
    {
        _owner = owner;
        _database = database;
        _settings = settings;
        Stamp = database.GetITunesStamp();
    }

    /// <summary>The library file read, while it's on.</summary>
    public string? File => _settings.ITunesLibraryFile is { Length: > 0 } file ? file : null;

    public bool IsOn => File is not null;

    /// <summary>Reading the file now.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IsReading { get; private set; }

    /// <summary>What the last reading found, this run.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(OutsideText), nameof(HasOutside))]
    public partial ITunesSync? LastSync { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial ITunesLibraryStamp? Stamp { get; private set; }

    /// <summary>Why the last reading failed, if it did.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial string? Problem { get; private set; }

    /// <summary>The line under the setting: off, reading, what was read, or what went wrong.</summary>
    public string StatusText
    {
        get
        {
            if (!IsOn)
                return "Off.";
            if (IsReading)
                return $"Reading {File}…";
            if (Problem is not null)
                return Problem;
            if (LastSync is { } sync)
                return $"{Songs(sync.Songs)}, {Playlists(sync.Playlists)}, from {File}.";
            if (Stamp is { } stamp)
                return $"From {stamp.File}, read {Format.Ago(stamp.ReadUtc).ToLowerInvariant()}.";
            return $"From {File}.";
        }
    }

    public bool HasOutside => IsOn && LastSync is { OutsideFolders.Count: > 0 };

    /// <summary>Its songs that aren't in GZJam's music folders, and where they are.</summary>
    public string OutsideText
    {
        get
        {
            if (LastSync is not { OutsideFolders: { Count: > 0 } folders } sync)
                return "";
            int outside = sync.Songs - sync.InLibrary - sync.Protected;
            string where = folders.Count == 1 ? folders[0] : $"{folders[0]} and {folders.Count - 1} more";
            return $"{Songs(outside)} {(outside == 1 ? "isn't" : "aren't")} in your music folders: {where}. Add them to play them.";
        }
    }

    private static string Songs(int n) => n == 1 ? "1 song" : $"{n:N0} songs";

    private static string Playlists(int n) => n == 1 ? "1 playlist" : $"{n:N0} playlists";

    /// <summary>At startup: read it if it's on and has changed since last time, and watch it from then on.</summary>
    public async Task StartAsync()
    {
        if (!IsOn)
            return;
        Watch();
        await ReadAsync(force: false);
    }

    /// <summary>Turns it on with the library file at <paramref name="file"/>, and reads it.</summary>
    public async Task<ITunesSync?> TurnOnAsync(string file)
    {
        _settings.ITunesLibraryFile = Path.GetFullPath(file);
        OnPropertyChanged(nameof(File));
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(StatusText));
        Watch();
        ITunesSync? sync = await ReadAsync(force: true);
        if (sync is not null)
            _owner.ShowNotice($"iTunes: {Songs(sync.Songs)} and {Playlists(sync.Playlists)} read. Its playlists are under Playlists.", 6);
        return sync;
    }

    /// <summary>Turns it off: its playlists and plays go; the hearts and BPMs it gave stay, as the DJ's own.</summary>
    public async Task TurnOffAsync()
    {
        Unwatch();
        _settings.ITunesLibraryFile = null;
        await _reading.WaitAsync();
        try
        {
            await Task.Run(_database.ForgetITunes);
        }
        finally
        {
            _reading.Release();
        }
        LastSync = null;
        Stamp = null;
        Problem = null;
        OnPropertyChanged(nameof(File));
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(HasOutside));
        _owner.Library.ITunesRead();
    }

    /// <summary>Adds the folders holding its songs that GZJam hasn't got to the music folders, then reads it again to take them in.</summary>
    public async Task AddOutsideFoldersAsync()
    {
        if (LastSync is not { OutsideFolders: { Count: > 0 } folders })
            return;
        foreach (string folder in folders.Where(Directory.Exists))
            await _owner.Library.AddRootAsync(folder);
        await ReadAsync(force: true);
    }

    /// <summary>
    /// Reads the file and takes it in, unless (not <paramref name="force"/>) it's as it was when
    /// last read. Null if it wasn't read: off, unchanged, or it couldn't be (<see cref="Problem"/> says why).
    /// </summary>
    public async Task<ITunesSync?> ReadAsync(bool force)
    {
        if (File is not { } path)
            return null;
        await _reading.WaitAsync();
        try
        {
            if (_disposed || File != path)
                return null;
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                Problem = $"{path} isn't there. In iTunes, turn on Preferences › Advanced › Share iTunes Library XML with other applications; " +
                          "in Music on a Mac, Settings › Files › Share Library XML with other applications.";
                return null;
            }
            if (!force && _database.GetITunesStamp() is { } stamp && string.Equals(stamp.File, file.FullName, StringComparison.OrdinalIgnoreCase)
                && stamp.FileSize == file.Length && stamp.ModifiedUtc == file.LastWriteTimeUtc)
            {
                Problem = null;
                return null;
            }

            IsReading = true;
            Log.Info($"Reading the iTunes library {path}");
            var started = DateTime.UtcNow;
            ITunesSync sync = await Task.Run(() => _database.SyncITunes(ITunesLibrary.Read(file.FullName), file, DateTime.UtcNow));
            Log.Info($"Read the iTunes library in {(DateTime.UtcNow - started).TotalSeconds:0.0} s: {sync.Songs} songs ({sync.InLibrary} in the library), " +
                     $"{sync.Playlists} playlists, {sync.Hearts} hearts and {sync.Bpms} BPMs given");
            Problem = null;
            LastSync = sync;
            Stamp = _database.GetITunesStamp();
            _owner.Library.ITunesRead();
            return sync;
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            Log.Info($"The iTunes library {path} couldn't be read: {ex.Message}");
            Problem = ex is FormatException
                ? $"{path} isn't an iTunes or Music library file."
                : $"{path} couldn't be read: {ex.Message}";
            return null;
        }
        finally
        {
            IsReading = false;
            _reading.Release();
        }
    }

    /// <summary>Watches the file: iTunes writes a new one beside it and puts it in its place, or writes it over.</summary>
    private void Watch()
    {
        Unwatch();
        if (File is not { } path || Path.GetDirectoryName(path) is not { } folder || !Directory.Exists(folder))
            return;
        try
        {
            _watcher = new FileSystemWatcher(folder, Path.GetFileName(path))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                EnableRaisingEvents = true,
            };
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or PlatformNotSupportedException)
        {
            Log.Info($"Can't watch the iTunes library {path}: {ex.Message}");
            return;
        }
        _watcher.Changed += (_, _) => Changed();
        _watcher.Created += (_, _) => Changed();
        _watcher.Renamed += (_, _) => Changed();
        _quiet = new Timer(_ => Dispatcher.UIThread.Post(() => _ = ReadAsync(force: false)));
    }

    /// <summary>The file changed: read it once it's been left alone a moment.</summary>
    private void Changed() => _quiet?.Change(QuietFor, Timeout.InfiniteTimeSpan);

    private void Unwatch()
    {
        _watcher?.Dispose();
        _watcher = null;
        _quiet?.Dispose();
        _quiet = null;
    }

    public void Dispose()
    {
        _disposed = true;
        Unwatch();
    }
}
