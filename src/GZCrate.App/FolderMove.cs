using GZJam.Library;
using Microsoft.Data.Sqlite;

namespace GZCrate.App;

/// <summary>What moving or renaming a folder will do, looked at before anything moves (#564).</summary>
internal sealed record FolderPlan(string From, string To)
{
    /// <summary>Why it can't; null: it can.</summary>
    public string? WhyNot { get; init; }

    /// <summary>Every file in it, songs or not, and where each goes.</summary>
    public IReadOnlyList<(string From, string To)> Files { get; init; } = [];

    /// <summary>Every folder in it, itself first, an outer one before those inside it.</summary>
    public IReadOnlyList<string> Folders { get; init; } = [];

    /// <summary>The songs in it that GZJam's library has.</summary>
    public int InLibrary { get; init; }

    /// <summary>A folder of that name is there already: the two become one.</summary>
    public bool Joins { get; init; }

    /// <summary>Songs whose name is taken there, so they get a number.</summary>
    public int Numbered { get; init; }

    /// <summary>It can go in one go, on its own drive, rather than file by file.</summary>
    public bool Whole { get; init; }

    public int Songs => Files.Count(f => LibraryScanner.IsAudioFile(f.From));

    /// <summary>The steps to tell of: one when it goes whole.</summary>
    public int Work => Whole ? 1 : Files.Count;
}

/// <summary>
/// A folder moved into another, or renamed, with everything in it (#564): its songs, covers, other
/// files and folders. On one drive, to a name nothing has, it goes in one go. Joined to a folder
/// that's there, or to another drive, it goes file by file, each whole in one place or the other and
/// nothing written over. GZJam's library follows every song. Undo puts it all back.
/// </summary>
internal sealed class FolderMove
{
    /// <summary>Windows' and macOS's own files: they don't keep a folder that has nothing else.</summary>
    private static readonly string[] Housekeeping = ["desktop.ini", "Thumbs.db", ".DS_Store"];

    private readonly SongStore _store;
    private readonly FolderPlan _plan;
    private readonly List<(string From, string To)> _files = [];
    private readonly List<string> _made = [], _removed = [];

    private FolderMove(SongStore store, FolderPlan plan) => (_store, _plan) = (store, plan);

    private static StringComparer PathComparer => OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    public string From => _plan.From;
    public string To => _plan.To;
    public int Work => _plan.Work;

    /// <summary>The songs that moved: from, to.</summary>
    public IReadOnlyList<(string From, string To)> Done => _files.Where(f => LibraryScanner.IsAudioFile(f.To)).ToList();

    /// <summary>It moved: all of it, or some of its files.</summary>
    public bool Moved { get; private set; }

    /// <summary>What couldn't move, and why.</summary>
    public IReadOnlyList<(string Path, string Why)> NotMoved { get; private set; } = [];

    /// <summary>Stopped before the last file.</summary>
    public bool Stopped { get; private set; }

    // ───────────── Before ─────────────

    /// <summary>
    /// Why a folder can't go into another, as far as can be told without looking at the drive; null:
    /// it can. <paramref name="into"/> null: it's only renamed.
    /// </summary>
    public static string? WhyNot(string folder, string? into, IReadOnlyList<LibraryRoot> roots)
    {
        if (roots.Any(r => Folders.Same(r.Path, folder)))
            return "It's one of your music folders, so it stays where GZJam looks for it.";
        if (roots.Any(r => FileSources.IsIn(r.Path, folder)))
            return "One of your music folders is in it, so it stays where GZJam looks for it.";
        if (IsTheComputers(folder))
            return "The computer needs this folder where it is.";
        if (into is null)
            return null;
        if (Folders.Same(folder, into) || FileSources.IsIn(into, folder))
            return "A folder can't go into itself.";
        return Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder)) is { } above && Folders.Same(above, into) ? "It's in there already." : null;
    }

    /// <summary>A drive, the system's or a program's folder, one every computer has (Downloads, the home folder), or one with any of those in it.</summary>
    internal static bool IsTheComputers(string folder)
    {
        if (Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder)) is null)
            return true;
        static IEnumerable<string> At(params Environment.SpecialFolder[] folders) =>
            folders.Select(f => Environment.GetFolderPath(f)).Where(p => p.Length > 0);
        var system = At(Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData);
        var own = At(Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyMusic,
                Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData)
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"))
            .Append(GZJamPaths.DataDirectory).Append(GZJamPaths.SettingsDirectory);
        return system.Any(s => FileSources.IsIn(folder, s)) || system.Concat(own).Any(p => FileSources.IsIn(p, folder));
    }

    /// <summary>
    /// Looks at what's in <paramref name="folder"/> and where each file would go as <paramref name="to"/>.
    /// Reads the drive, so off the window's thread. <paramref name="downloads"/>: a server's songs, which stay where GZJam put them.
    /// </summary>
    public static FolderPlan Plan(SongStore store, string folder, string to, IReadOnlySet<string> downloads)
    {
        (folder, to) = (Path.TrimEndingDirectorySeparator(folder), Path.TrimEndingDirectorySeparator(to));
        var plan = new FolderPlan(folder, to);
        if (!Directory.Exists(folder))
            return plan with { WhyNot = "The folder isn't there." };
        if (File.Exists(to))
            return plan with { WhyNot = "A file has that name there." };
        var folders = new List<string>();
        var files = new List<string>();
        try
        {
            if (!Look(new DirectoryInfo(folder), folders, files))
                return plan with { WhyNot = "There's a link to another folder in it, so it stays." };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return plan with { WhyNot = "Some of it can't be read, so it stays." };
        }
        if (files.Any(downloads.Contains))
            return plan with { WhyNot = "It has songs from your server, and GZJam looks after those itself." };

        bool there = Directory.Exists(to) && !Folders.Same(folder, to);
        var names = new FileNamePattern.FoldersThere(Path.GetDirectoryName(to)!);
        if (there)
            to = Path.GetDirectoryName(names.Name(Path.Combine(to, "song")))!;   // as the folder there is written
        var (steps, numbered) = there ? Beside(folder, to, files, names) : (files.Select(f => (f, Under(f, folder, to))).ToList(), 0);
        return plan with
        {
            To = to,
            Files = steps,
            Folders = folders,
            InLibrary = store.Library.FindTracks(files.Where(LibraryScanner.IsAudioFile).ToList()).Count,
            Joins = there,
            Numbered = numbered,
            Whole = !there && AddToMusic.DriveOf(folder) == AddToMusic.DriveOf(to),
        };
    }

    private static string Under(string path, string folder, string to) => Path.Combine(to, Path.GetRelativePath(folder, path));

    /// <summary>Everything in a folder. False: there's a link in it, which would lead elsewhere.</summary>
    internal static bool Look(DirectoryInfo folder, List<string> folders, List<string> files)
    {
        folders.Add(folder.FullName);
        foreach (var here in folder.EnumerateFileSystemInfos())
        {
            if (here is not DirectoryInfo inside)
                files.Add(here.FullName);
            else if (inside.LinkTarget is not null || !Look(inside, folders, files))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Where the files go in a folder that's there already. A name that's taken gets " (2)", and what
    /// belongs to a song (Song.lrc) is numbered with it. The system's own files are left out where it has its own.
    /// </summary>
    private static (List<(string From, string To)> Files, int Numbered) Beside(string folder, string to, List<string> files, FileNamePattern.FoldersThere names)
    {
        var steps = new List<(string, string)>();
        int numbered = 0;
        foreach (var here in files.GroupBy(f => Path.GetDirectoryName(f)!, StringComparer.Ordinal))
        {
            string there = Path.GetRelativePath(folder, here.Key) is var inside && inside == "." ? to : Path.GetDirectoryName(names.Name(Path.Combine(to, inside, "song")))!;
            var taken = Directory.Exists(there) ? Directory.EnumerateFileSystemEntries(there).Select(p => Path.GetFileName(p)).ToHashSet(PathComparer) : [];
            var songs = here.Where(LibraryScanner.IsAudioFile).ToDictionary(f => Path.GetFileName(f), f => Path.GetFileNameWithoutExtension(f), PathComparer);
            // "Song" of Song.mp3, Song.lrc and Song.mp3.lrc
            foreach (var one in here.GroupBy(f => songs.GetValueOrDefault(Path.GetFileName(f)) ?? songs.GetValueOrDefault(Path.GetFileNameWithoutExtension(f)) ?? Path.GetFileNameWithoutExtension(f), PathComparer))
            {
                var going = one.Where(f => !(taken.Contains(Path.GetFileName(f)) && Housekeeping.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))).ToList();
                string number = "";
                string Name(string file) => Path.GetFileName(file) is var name && number.Length == 0 ? name : name[..one.Key.Length] + number + name[one.Key.Length..];
                for (int n = 2; going.Any(f => taken.Contains(Name(f))); n++)
                    number = $" ({n})";
                foreach (string file in going)
                {
                    steps.Add((file, Path.Combine(there, Name(file))));
                    taken.Add(Name(file));
                    numbered += number.Length > 0 && LibraryScanner.IsAudioFile(file) ? 1 : 0;
                }
            }
        }
        return (steps, numbered);
    }

    // ───────────── The move ─────────────

    /// <summary>Moves it as planned. Run off the window's thread.</summary>
    public static FolderMove Run(SongStore store, FolderPlan plan, IProgress<int>? progress = null, CancellationToken stop = default)
    {
        var move = new FolderMove(store, plan);
        var failed = new List<(string, string)>();
        if (plan.Whole)
        {
            if (move.InOneGo(plan.From, plan.To, plan.Files, failed))
            {
                move._files.AddRange(plan.Files);
                move.Moved = true;
            }
            move.NotMoved = failed;
            return move;
        }
        foreach (string folder in plan.Folders)
        {
            try
            {
                AddToMusic.MakeFolder(plan.From == folder ? plan.To : Under(folder, plan.From, plan.To), move._made);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                move.NotMoved = [(folder, "its place there can't be made")];
                move.RemoveMade();
                return move;
            }
        }
        move.Stopped = move.FileByFile(plan.Files, move._files, failed, progress, stop);
        foreach (string folder in plan.Folders.Reverse())
        {
            if (RemoveEmpty(folder))
                move._removed.Add(folder);
        }
        if (move._files.Count == 0 && plan.Files.Count > 0)
            move.RemoveMade();
        move.Moved = move._files.Count > 0 || move._removed.Count > 0;
        move.NotMoved = failed;
        return move;
    }

    /// <summary>The whole folder under its new name, and the library after it.</summary>
    private bool InOneGo(string from, string to, IReadOnlyList<(string From, string To)> files, List<(string, string)> failed)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            BusyFile.Retry(() =>
            {
                Directory.Move(from, to);
                return true;
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            failed.Add((from, !Directory.Exists(from) ? "it isn't there"
                : Directory.Exists(to) && !Folders.Same(from, to) ? "a folder has that name now"
                : "it can't be moved, or a program has a file in it open"));
            return false;
        }
        try
        {
            _store.Renamed(files.Where(f => LibraryScanner.IsAudioFile(f.From)).ToList());
            return true;
        }
        catch (SqliteException)
        {
            Directory.Move(to, from);   // the two never part
            failed.Add((from, "GZJam's library can't be written to"));
            return false;
        }
    }

    /// <summary>Each file, and the library after each song. Whether it stopped before the last.</summary>
    private bool FileByFile(IReadOnlyList<(string From, string To)> files, List<(string From, string To)> moved, List<(string, string)> failed,
        IProgress<int>? progress, CancellationToken stop = default)
    {
        int done = 0;
        foreach (var (from, to) in files)
        {
            if (stop.IsCancellationRequested)
                return true;
            try
            {
                AddToMusic.Transfer(from, to, move: true, stop);
                moved.Add((from, to));
                if (LibraryScanner.IsAudioFile(from))
                    _store.Renamed(from, to);
            }
            catch (OperationCanceledException)
            {
                return true;   // halfway to another drive: it's still where it was
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                bool full = CdRip.IsFull(e);
                failed.Add((from, full ? "the drive is full" : !File.Exists(from) ? "the file isn't there" : File.Exists(to) ? "a file has that name now"
                    : e is UnauthorizedAccessException ? "it can't be moved there" : "it's in use"));
                if (full)
                    return false;   // the next one has no room either
            }
            progress?.Report(++done);
        }
        return false;
    }

    private void RemoveMade()
    {
        foreach (string folder in Enumerable.Reverse(_made))
            AddToMusic.RemoveIfEmpty(folder);
        _made.Clear();
    }

    /// <summary>A folder everything has left, but for the system's own files.</summary>
    internal static bool RemoveEmpty(string folder)
    {
        try
        {
            var here = new DirectoryInfo(folder);
            var left = here.EnumerateFileSystemInfos().ToList();
            if (left.Any(f => f is not FileInfo || !Housekeeping.Contains(f.Name, StringComparer.OrdinalIgnoreCase)))
                return false;
            foreach (var file in left)
                file.Delete();
            if (OperatingSystem.IsWindows() && here.Attributes.HasFlag(FileAttributes.ReadOnly))
                here.Attributes &= ~FileAttributes.ReadOnly;   // how Windows marks a folder with an icon of its own
            here.Delete();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;   // an empty folder does no harm
        }
    }

    // ───────────── Undo ─────────────

    /// <summary>Puts it all back, and the library with it. What couldn't be. Run off the window's thread.</summary>
    public IReadOnlyList<(string Path, string Why)> Undo(IProgress<int>? progress = null)
    {
        var failed = new List<(string, string)>();
        var back = _files.Select(f => (From: f.To, To: f.From)).Reverse().ToList();
        if (_plan.Whole && (!Directory.Exists(From) || Folders.Same(From, To)))
        {
            InOneGo(To, From, back, failed);
            return failed;
        }
        foreach (string folder in Enumerable.Reverse(_removed))
        {
            try
            {
                Directory.CreateDirectory(folder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The files in it say why, if there are any.
            }
        }
        foreach (string folder in back.Select(b => Path.GetDirectoryName(b.To)!).Distinct(PathComparer).ToList())
        {
            try
            {
                Directory.CreateDirectory(folder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        FileByFile(back, [], failed, progress);
        RemoveMade();
        if (_plan.Whole)
        {
            foreach (string folder in _plan.Folders.Reverse())
                AddToMusic.RemoveIfEmpty(folder == From ? To : Under(folder, From, To));
        }
        return failed;
    }
}
