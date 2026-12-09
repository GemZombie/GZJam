using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using GZJam.Library;

namespace GZJam.App.ViewModels;

/// <summary>
/// An iTunes or Music library as a source (#97), in Settings › Library: on, GZJam reads the XML file
/// iTunes shares (or one exported from Music), or on the Mac the Music app's library itself through
/// Apple's framework (<see cref="MusicApp"/>), at startup and again each time it changes, and keeps its playlists, a heart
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
    /// <summary>The setting's value for the Mac's Music app library, read through the framework rather than a file.</summary>
    public const string MusicAppSource = "music-app:";

    private FileSystemWatcher? _watcher;
    private MusicApp? _musicApp;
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

    /// <summary>Reading the Mac's Music app library, not a file.</summary>
    public bool FromMusicApp => File == MusicAppSource;

    /// <summary>
    /// Its name as a source of the library (#97), beside My music: "iTunes", on a Mac too, as DJ
    /// programs call the Music app's library ("Music app" beside "My music" read as two of the same).
    /// </summary>
    public string SourceName => "iTunes";

    /// <summary>A music folder that's its own (#97): in its Media folder. It shows under its source, not in My music.</summary>
    public bool IsOwnFolder(string path) =>
        IsOn && Stamp?.MusicFolder is { Length: > 0 } media && FileSources.IsIn(path, media);

    /// <summary>What's read, for saying so: the file, or the Music app.</summary>
    private static string NameOf(string source) => source == MusicAppSource ? "the Music app" : source;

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
                return $"Reading {NameOf(File!)}…";
            if (Problem is not null)
                return Problem;
            if (LastSync is { } sync)
                return $"{Songs(sync.Songs)}, {Playlists(sync.Playlists)}, from {NameOf(File!)}.";
            if (Stamp is { } stamp)
                return $"From {NameOf(stamp.File)}, read {Format.Ago(stamp.ReadUtc).ToLowerInvariant()}.";
            return $"From {NameOf(File!)}.";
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
            string first = Stamp?.MusicFolder is { } media && folders[0].StartsWith(media, StringComparison.OrdinalIgnoreCase)
                ? FromMusicApp ? "the Music app's Media folder" : "iTunes' Media folder"
                : folders[0];
            string where = folders.Count == 1 ? first : $"{first} and {folders.Count - 1} more";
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
        Log.Info($"iTunes or Music library on: {NameOf(File!)}");
        _owner.Library.SetITunes(SourceName);
        await Task.Run(Watch);
        // Unchanged, but read by 1.12.0-beta.1: its Media folder not taken in yet, or its names not kept.
        await ReadAsync(force: await Task.Run(() => !HasOwnFolder() || _database.ITunesNamesMissing()));
    }

    /// <summary>Turns it on with the library file at <paramref name="file"/> (or <see cref="MusicAppSource"/>), and reads it.</summary>
    public async Task<ITunesSync?> TurnOnAsync(string file)
    {
        await _reading.WaitAsync();
        try
        {
            _musicApp?.Dispose();
            _musicApp = null;
        }
        finally
        {
            _reading.Release();
        }
        _settings.ITunesLibraryFile = file == MusicAppSource ? file : Path.GetFullPath(file);
        OnPropertyChanged(nameof(FromMusicApp));
        OnPropertyChanged(nameof(File));
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(StatusText));
        _owner.Library.SetITunes(SourceName);
        await Task.Run(Watch);
        ITunesSync? sync = await ReadAsync(force: true);
        if (sync is not null)
            _owner.ShowNotice($"{SourceName}: {Songs(sync.Songs)} and {Playlists(sync.Playlists)} read. They're under {SourceName}, in the library.", 6);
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
            _musicApp?.Dispose();
            _musicApp = null;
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
        OnPropertyChanged(nameof(FromMusicApp));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(HasOutside));
        _owner.Library.SetITunes(null);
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
    /// Its songs in its own Media folder that GZJam hasn't got are taken in with no asking (#97):
    /// the folder is added, under its source, and it's read again to match them.
    /// </summary>
    public async Task<ITunesSync?> ReadAsync(bool force)
    {
        ITunesSync? sync = await ReadOnceAsync(force);
        if (sync is null || OwnFoldersMissing(sync) is not { Count: > 0 } own)
            return sync;
        Log.Info($"Adding {NameOf(File!)}'s own folders: {string.Join("; ", own)}");
        foreach (string folder in own)
            await _owner.Library.AddRootAsync(folder);
        return await ReadOnceAsync(force: true) ?? sync;
    }

    /// <summary>
    /// Its Media folder is in a music folder, or holds one, or has no songs (iTunes kept them
    /// elsewhere): nothing to take in. A startup with none of those reads it even unchanged.
    /// </summary>
    private bool HasOwnFolder()
    {
        if (Stamp?.MusicFolder is not { Length: > 0 } media || !Directory.Exists(media)
            || _database.GetRoots().Any(r => FileSources.IsIn(r.Path, media) || FileSources.IsIn(media, r.Path)))
            return true;
        try
        {
            return !Directory.EnumerateFiles(media, "*", SearchOption.AllDirectories).Any(LibraryScanner.IsAudioFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>Folders of its songs, outside GZJam's music folders, that are its own (in its Media folder) and aren't music folders yet.</summary>
    private List<string> OwnFoldersMissing(ITunesSync sync)
    {
        var roots = _database.GetRoots();
        return sync.OutsideFolders
            .Where(f => IsOwnFolder(f) && Directory.Exists(f) && !roots.Any(r => FileSources.IsIn(f, r.Path)))
            .ToList();
    }

    private async Task<ITunesSync?> ReadOnceAsync(bool force)
    {
        if (File is not { } path)
            return null;
        await _reading.WaitAsync();
        try
        {
            if (_disposed || File != path)
                return null;
            if (path == MusicAppSource)
                return await ReadMusicAppAsync(force);
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                Problem = OperatingSystem.IsMacOS()
                    ? $"{path} isn't there. To read the Music app's library itself, turn this off and on again."
                    : $"{path} isn't there. In iTunes, turn on Edit › Preferences › Advanced › Share iTunes Library XML with other applications.";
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
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Info($"The iTunes library {path} couldn't be read: {ex.Message}");
            Problem = ex switch
            {
                InvalidOperationException => ex.Message,
                FormatException => $"{path} isn't an iTunes or Music library file.",
                _ => $"{NameOf(path)} couldn't be read: {ex.Message}",
            };
            return null;
        }
        finally
        {
            IsReading = false;
            _reading.Release();
        }
    }

    /// <summary>
    /// The Music app's library, through the framework, unless (not <paramref name="force"/>) its files
    /// are as they were when last read. Called inside <see cref="ReadAsync"/>, holding the read.
    /// </summary>
    private async Task<ITunesSync?> ReadMusicAppAsync(bool force)
    {
        // Off the window's thread: the first look into Music's folder, and loading the framework, can
        // wait on the Mac's permission prompts for as long as the DJ takes to answer them.
        if (!await Task.Run(() => MusicApp.IsAvailable))
        {
            Log.Info($"The Music app's library can't be read here: {MusicApp.LoadError ?? "not a Mac"}");
            Problem = "The Music app's library can only be read on a Mac. Choose a library file with FILE… instead.";
            return null;
        }
        (long size, DateTime modified) = await Task.Run(MusicApp.Stamp);
        if (!force && modified != DateTime.MinValue && _database.GetITunesStamp() is { } stamp && stamp.File == MusicAppSource
            && stamp.FileSize == size && stamp.ModifiedUtc == modified)
        {
            Problem = null;
            return null;
        }

        IsReading = true;
        Log.Info("Reading the Music app's library");
        var started = DateTime.UtcNow;
        _musicApp ??= new MusicApp();
        MusicApp reader = _musicApp;
        ITunesSync sync = await Task.Run(() => _database.SyncITunes(reader.Read(), MusicAppSource, size, modified, DateTime.UtcNow));
        Log.Info($"Read the Music app's library in {(DateTime.UtcNow - started).TotalSeconds:0.0} s: {sync.Songs} songs ({sync.InLibrary} in the library), " +
                 $"{sync.Playlists} playlists, {sync.Hearts} hearts and {sync.Bpms} BPMs given");
        Problem = null;
        LastSync = sync;
        Stamp = _database.GetITunesStamp();
        _owner.Library.ITunesRead();
        return sync;
    }

    /// <summary>
    /// Watches the file: iTunes writes a new one beside it and puts it in its place, or writes it over.
    /// For the Music app, its library's folder, which it writes each change into.
    /// </summary>
    private void Watch()
    {
        Unwatch();
        string? folder, filter;
        if (FromMusicApp)
            (folder, filter) = (MusicApp.LibraryBundle, "*");
        else if (File is { } file)
            (folder, filter) = (Path.GetDirectoryName(file), Path.GetFileName(file));
        else
            return;
        if (folder is null || !Directory.Exists(folder))
            return;
        string path = Path.Combine(folder, filter);
        try
        {
            _watcher = new FileSystemWatcher(folder, filter)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                EnableRaisingEvents = true,
            };
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or PlatformNotSupportedException or UnauthorizedAccessException)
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
        _musicApp?.Dispose();
    }
}
