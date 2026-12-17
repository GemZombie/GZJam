using GZJam.Library;

namespace GZCrate.App;

/// <summary>What the Make MP3 tags the same kind window closes with: the choices, and the plan for them.</summary>
internal sealed record TagKindChoice(int Version, bool TakeOffOld, IReadOnlyList<TagKindStep> Steps);

/// <summary>
/// Makes the chosen songs' MP3 tags one kind (#76), and puts them back for Undo, with GZJam's
/// library reading each file again: its tags show the same, and its analysis is kept, since the
/// music didn't change.
/// </summary>
internal sealed class TagKindChange : IDisposable
{
    private readonly LibraryDatabase _database;
    private readonly TagBackups _done = new();
    private readonly HashSet<string> _paths = new(StringComparer.Ordinal);

    private TagKindChange(LibraryDatabase database) => _database = database;

    /// <summary>How many files changed.</summary>
    public int Changed => _done.Count;

    /// <summary>The files changed.</summary>
    public IReadOnlySet<string> Paths => _paths;

    /// <summary>The files that couldn't be, and why.</summary>
    public IReadOnlyList<(string Path, string Why)> NotChanged { get; private set; } = [];

    /// <summary>Stopped before the last file (Stop, or GZJam opening).</summary>
    public bool Stopped { get; private set; }

    /// <summary>Changes every file the plan changes, until <paramref name="stop"/>. Run off the window's thread.</summary>
    public static TagKindChange Run(LibraryDatabase database, TagKindChoice choice, IProgress<int>? progress = null, CancellationToken stop = default)
    {
        var change = new TagKindChange(database);
        var failed = new List<(string, string)>();
        int done = 0;
        foreach (var step in choice.Steps.Where(s => s.Outcome == TagKindOutcome.Changes))
        {
            if (stop.IsCancellationRequested)
            {
                change.Stopped = true;
                break;
            }
            var (backup, why) = Mp3TagKinds.Make(step.Path, choice.Version, choice.TakeOffOld);
            progress?.Report(++done);
            if (why is not null)
                failed.Add((step.Path, why));
            if (backup is null)
                continue;
            database.TagsWritten(step.Path, backup.Before);
            change._done.Add(backup);
            change._paths.Add(step.Path);
        }
        database.ReadTagsAgain(change.Paths);
        change.NotChanged = failed;
        return change;
    }

    /// <summary>Puts every file's old tags back. The files that couldn't be. Run off the window's thread.</summary>
    public IReadOnlyList<(string Path, string Why)> Undo(IProgress<int>? progress = null)
    {
        var failed = TagJob.Restore(_database, _done, progress);
        _database.ReadTagsAgain(Paths);
        return failed;
    }

    public void Dispose() => _done.Dispose();
}
