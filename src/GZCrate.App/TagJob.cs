using GZJam.Library;

namespace GZCrate.App;

/// <summary>What a job that writes into the files does to one song.</summary>
internal enum StepOutcome
{
    Changes,
    AlreadyRight,
    Stays,
}

/// <summary>
/// Songs' tags changed in the files by a job (BPM and hearts, track numbers; #76): each through
/// <see cref="SafeTagWrite"/> (only the tags, never the music), with GZJam's library reading them
/// again, and each kept so Undo can put it back. A job over a whole collection says how far it
/// got and can be stopped between files; Undo then puts back the ones done.
/// </summary>
internal sealed class TagJob : IDisposable
{
    private readonly LibraryDatabase _database;
    private readonly TagBackups _songs = new();
    private readonly HashSet<string> _paths = new(StringComparer.Ordinal);

    private TagJob(LibraryDatabase database) => _database = database;

    /// <summary>How many files changed.</summary>
    public int Changed => _songs.Count;

    /// <summary>The songs changed.</summary>
    public IReadOnlySet<string> Paths => _paths;

    /// <summary>The files that couldn't be, and why.</summary>
    public IReadOnlyList<(string Path, string Why)> NotChanged { get; private set; } = [];

    /// <summary>Stopped before the last file (Stop, or GZJam opening).</summary>
    public bool Stopped { get; private set; }

    /// <summary>
    /// Makes each change in its file, telling <paramref name="progress"/> how many are done, until
    /// <paramref name="stop"/>. Run off the window's thread.
    /// </summary>
    public static TagJob Run(LibraryDatabase database, IEnumerable<(string Path, Func<TagLib.File, bool> Change)> changes,
        IProgress<int>? progress = null, CancellationToken stop = default)
    {
        var job = new TagJob(database);
        var failed = new List<(string, string)>();
        int done = 0;
        foreach (var (path, change) in changes)
        {
            if (stop.IsCancellationRequested)
            {
                job.Stopped = true;
                break;
            }
            var (backup, why) = SafeTagWrite.Make(path, change);
            progress?.Report(++done);
            if (why is not null)
                failed.Add((path, why));
            if (backup is null)
                continue;
            database.TagsWritten(path, backup.Before);
            job._songs.Add(backup);
            job._paths.Add(path);
        }
        database.ReadTagsAgain(job.Paths);
        job.NotChanged = failed;
        return job;
    }

    /// <summary>Puts every song's tags back as they were. The files that couldn't be. Run off the window's thread.</summary>
    public IReadOnlyList<(string Path, string Why)> Undo(IProgress<int>? progress = null)
    {
        var failed = Restore(_database, _songs, progress);
        _database.ReadTagsAgain(Paths);
        return failed;
    }

    /// <summary>Puts each file's tags back, telling the library. The files that couldn't be.</summary>
    internal static List<(string Path, string Why)> Restore(LibraryDatabase database, TagBackups backups, IProgress<int>? progress)
    {
        var failed = new List<(string, string)>();
        int done = 0;
        foreach (var backup in backups.All)
        {
            string? why = SafeTagWrite.Restore(backup);
            progress?.Report(++done);
            if (why is not null)
            {
                failed.Add((backup.Path, why));
                continue;
            }
            database.TagsWritten(backup.Path, backup.Written);
        }
        return failed;
    }

    public void Dispose() => _songs.Dispose();
}
