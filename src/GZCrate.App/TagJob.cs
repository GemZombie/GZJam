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
/// again, and each kept so Undo can put it back.
/// </summary>
internal sealed class TagJob
{
    private readonly LibraryDatabase _database;
    private readonly List<TagBackup> _songs = [];

    private TagJob(LibraryDatabase database) => _database = database;

    /// <summary>How many files changed.</summary>
    public int Changed => _songs.Count;

    /// <summary>The songs changed.</summary>
    public IReadOnlyCollection<string> Paths => _songs.Select(s => s.Path).ToList();

    /// <summary>The files that couldn't be, and why.</summary>
    public IReadOnlyList<(string Path, string Why)> NotChanged { get; private set; } = [];

    /// <summary>Makes each change in its file. Run off the window's thread.</summary>
    public static TagJob Run(LibraryDatabase database, IEnumerable<(string Path, Func<TagLib.File, bool> Change)> changes)
    {
        var job = new TagJob(database);
        var failed = new List<(string, string)>();
        foreach (var (path, change) in changes)
        {
            var (backup, why) = SafeTagWrite.Make(path, change);
            if (why is not null)
                failed.Add((path, why));
            if (backup is null)
                continue;
            database.TagsWritten(path, backup.Before);
            job._songs.Add(backup);
        }
        database.ReadTagsAgain(job.Paths);
        job.NotChanged = failed;
        return job;
    }

    /// <summary>Puts every song's tags back as they were. The files that couldn't be. Run off the window's thread.</summary>
    public IReadOnlyList<(string Path, string Why)> Undo()
    {
        var failed = new List<(string, string)>();
        foreach (var backup in _songs)
        {
            if (SafeTagWrite.Restore(backup) is { } why)
            {
                failed.Add((backup.Path, why));
                continue;
            }
            _database.TagsWritten(backup.Path, backup.Written);
        }
        _database.ReadTagsAgain(Paths);
        return failed;
    }
}
