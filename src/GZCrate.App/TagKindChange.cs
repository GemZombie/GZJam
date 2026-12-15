using GZJam.Library;

namespace GZCrate.App;

/// <summary>What the Make MP3 tags the same kind window closes with: the choices, and the plan for them.</summary>
internal sealed record TagKindChoice(int Version, bool TakeOffOld, IReadOnlyList<TagKindStep> Steps);

/// <summary>
/// Makes the chosen songs' MP3 tags one kind (#76), and puts them back for Undo, with GZJam's
/// library reading each file again: its tags show the same, and its analysis is kept, since the
/// music didn't change.
/// </summary>
internal sealed class TagKindChange
{
    private readonly LibraryDatabase _database;
    private readonly List<TagKindBackup> _done = [];

    private TagKindChange(LibraryDatabase database) => _database = database;

    /// <summary>How many files changed.</summary>
    public int Changed => _done.Count;

    /// <summary>The files changed.</summary>
    public IReadOnlyCollection<string> Paths => _done.Select(d => d.Path).ToList();

    /// <summary>The files that couldn't be, and why.</summary>
    public IReadOnlyList<(string Path, string Why)> NotChanged { get; private set; } = [];

    /// <summary>Changes every file the plan changes. Run off the window's thread.</summary>
    public static TagKindChange Run(LibraryDatabase database, TagKindChoice choice)
    {
        var change = new TagKindChange(database);
        var failed = new List<(string, string)>();
        foreach (var step in choice.Steps.Where(s => s.Outcome == TagKindOutcome.Changes))
        {
            var (backup, why) = Mp3TagKinds.Make(step.Path, choice.Version, choice.TakeOffOld);
            if (why is not null)
                failed.Add((step.Path, why));
            if (backup is null)
                continue;
            database.TagsWritten(step.Path, backup.Before);
            change._done.Add(backup);
        }
        database.ReadTagsAgain(change.Paths);
        change.NotChanged = failed;
        return change;
    }

    /// <summary>Puts every file's old tags back. The files that couldn't be. Run off the window's thread.</summary>
    public IReadOnlyList<(string Path, string Why)> Undo()
    {
        var failed = new List<(string, string)>();
        foreach (var backup in _done)
        {
            if (Mp3TagKinds.Restore(backup) is { } why)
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
