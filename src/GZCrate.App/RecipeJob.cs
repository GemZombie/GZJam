using GZJam.Library;

namespace GZCrate.App;

/// <summary>One change a recipe makes, as its preview lists it.</summary>
internal sealed record RecipeLine(string Step, string Path, string Now, string WillBe)
{
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>Its folder, as the preview's groups show it.</summary>
    public string Folder => Previews.FolderOf(Path);
}

/// <summary>
/// What a recipe will do to the songs chosen (#76), worked out before anything changes: each
/// step tried in turn on copies of the songs, so a step sees what the ones before it did (a
/// rename takes the case just fixed).
/// </summary>
internal sealed class RecipePlan
{
    public required Recipe Recipe { get; init; }

    /// <summary>What each step will do, a line each: "Fix case: 12 tags in 9 songs will change".</summary>
    public required IReadOnlyList<string> Said { get; init; }

    /// <summary>Every change, song by song.</summary>
    public required IReadOnlyList<RecipeLine> Lines { get; init; }

    /// <summary>The tag changes to save, by file.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> Tags { get; init; }

    /// <summary>The jobs on files, each step with its plan.</summary>
    public required IReadOnlyList<(RecipeStep Step, object Plan)> Jobs { get; init; }

    /// <summary>The renames, or none.</summary>
    public required IReadOnlyList<RenameStep> Renames { get; init; }

    /// <summary>How many files are written or renamed, one by one: for the progress.</summary>
    public int Work => Tags.Count + Jobs.Sum(j => Changing(j.Plan)) + Renames.Count(r => r.Moves);

    public bool HasChanges => Work > 0;

    /// <summary>Works out <paramref name="recipe"/> on <paramref name="songs"/>. Reads the files: off the window's thread for many.</summary>
    public static RecipePlan Of(Recipe recipe, IReadOnlyList<SongRow> songs, IReadOnlyList<LibraryRoot> roots)
    {
        var rows = songs.Select(s => s.Copy()).ToList();
        var said = new List<string>();
        var lines = new List<RecipeLine>();
        var jobs = new List<(RecipeStep, object)>();
        IReadOnlyList<RenameStep> renames = [];
        foreach (var step in recipe.InOrder)
        {
            switch (step.Kind)
            {
                case StepKind.FixCase or StepKind.Replace or StepKind.RemoveJunk or StepKind.TagsFromNames:
                {
                    string? problem = step.Kind == StepKind.Replace ? TagTools.FindProblem(step.Find, step.Regex) : null;
                    var changes = problem is not null ? [] : step.Kind switch
                    {
                        StepKind.FixCase => TagTools.FixCase(rows, step.Fields.ToList(), step.Style, step.OnlyShouting, step.KeepWords),
                        StepKind.Replace => TagTools.Replace(rows, step.Fields.ToList(), step.Find, step.With, step.MatchCase, step.WholeWords, step.Regex),
                        StepKind.RemoveJunk => JunkTools.Remove(rows, step.Fields.ToList(), step.Junk),
                        _ => TagsFromNames.Changes(rows, step.Pattern, step.KeepTags).Changes,
                    };
                    lines.AddRange(changes.Select(c => new RecipeLine($"{step.Name} · {c.Tag}", c.Song.Path, c.Now ?? "", c.WillBeShown)));
                    TagTools.Take(changes);
                    said.Add($"{step.Name}: " + (problem ?? (changes.Count == 0 ? "nothing to change" : FieldChoice.Summary(changes, rows.Count, null))));
                    break;
                }
                case StepKind.Rename:
                {
                    renames = FileRename.Plan(step.Pattern, rows, roots);
                    lines.AddRange(renames.Where(r => r.Moves).Select(r => new RecipeLine(step.Name, r.Song.Path, r.Before, r.Shown)));
                    int moves = renames.Count(r => r.Moves), right = renames.Count(r => r.AlreadyRight);
                    var stays = renames.Where(r => r.To is null).Select(r => r.Why!).ToList();
                    said.Add($"{step.Name}: " + Summary(moves, right, stays, moves == 1 ? "1 will be renamed" : $"{moves:N0} will be renamed"));
                    break;
                }
                default:
                {
                    var paths = rows.Select(r => r.Path).ToList();
                    object plan = step.Kind switch
                    {
                        StepKind.TagKinds => paths.Select(p => Mp3TagKinds.Plan(p, step.Version, step.TakeOffOld)).ToList(),
                        StepKind.TrackNumbers => TrackNumberJob.Plan(paths, step.TwoDigits, step.FillIn),
                        StepKind.Covers => CoverJob.Plan(paths, step.CoverTask, step.ReplaceCovers, step.Longest),
                        _ => GZJamDataJob.Plan(rows.Select(r => r.Track).ToList(), step.Bpm, step.Hearts),
                    };
                    var outcomes = Outcomes(plan);
                    lines.AddRange(outcomes.Where(o => o.Changes).Select(o => new RecipeLine(step.Name, o.Path, o.Now, o.WillBe)));
                    int changes = outcomes.Count(o => o.Changes);
                    var stays = outcomes.Where(o => o.Stays).Select(o => o.WillBe.Replace("Stays: ", "", StringComparison.Ordinal)).ToList();
                    said.Add($"{step.Name}: " + Summary(changes, outcomes.Count(o => o.Right), stays,
                        changes == 1 ? "1 file will change" : $"{changes:N0} files will change"));
                    jobs.Add((step, plan));
                    break;
                }
            }
        }
        return new RecipePlan
        {
            Recipe = recipe,
            Said = said,
            Lines = lines,
            Tags = rows.Where(r => r.IsChanged).ToDictionary(r => r.Path, r => (IReadOnlyDictionary<string, string?>)r.Pending.ToDictionary(), StringComparer.Ordinal),
            Jobs = jobs,
            Renames = renames,
        };
    }

    private static string Summary(int changes, int right, IReadOnlyList<string> stays, string changing)
    {
        var parts = new List<string> { changes == 0 ? "nothing to change" : changing };
        if (right > 0)
            parts.Add($"{right:N0} already right");
        if (stays.Count > 0)
            parts.Add($"{stays.Count:N0} stay ({Previews.Reasons(stays)})");
        return string.Join(" · ", parts);
    }

    /// <summary>A job's plan, step by step: the file, what changes, and whether it does.</summary>
    private static List<(string Path, bool Changes, bool Right, bool Stays, string Now, string WillBe)> Outcomes(object plan) => plan switch
    {
        IReadOnlyList<TagKindStep> kinds => kinds.Select(s => (s.Path, s.Outcome == TagKindOutcome.Changes, s.Outcome == TagKindOutcome.AlreadyRight,
            s.Outcome == TagKindOutcome.Stays, s.Now, s.WillBe)).ToList(),
        IReadOnlyList<TrackStep> tracks => tracks.Select(s => (s.Path, s.Outcome == StepOutcome.Changes, s.Outcome == StepOutcome.AlreadyRight,
            s.Outcome == StepOutcome.Stays, s.Now, s.WillBe)).ToList(),
        IReadOnlyList<CoverStep> covers => covers.Select(s => (s.Path, s.Outcome == CoverOutcome.Changes, s.Outcome == CoverOutcome.AlreadyRight,
            s.Outcome == CoverOutcome.Stays, s.Now, s.WillBe)).ToList(),
        IReadOnlyList<DataStep> data => data.Select(s => (s.Path, s.Outcome == StepOutcome.Changes, s.Outcome == StepOutcome.AlreadyRight,
            s.Outcome == StepOutcome.Stays, s.Now, s.WillBe)).ToList(),
        _ => [],
    };

    private static int Changing(object plan) => Outcomes(plan).Count(o => o.Changes);
}

/// <summary>
/// A recipe done (#76): the tag changes saved, then each job on files, then the renames, each
/// as its own tool does it; stopped between files by Stop or GZJam opening. Undo puts back every
/// part, the last first.
/// </summary>
internal sealed class RecipeJob : IDisposable
{
    private readonly List<object> _parts = [];
    private readonly HashSet<string> _paths = new(StringComparer.Ordinal);

    private RecipeJob(string name) => Name = name;

    public string Name { get; }

    /// <summary>The files whose tags changed, where they were before any rename.</summary>
    public IReadOnlySet<string> Paths => _paths;

    /// <summary>How many files' tags changed.</summary>
    public int Changed => _paths.Count;

    /// <summary>The renames, if the recipe renamed any.</summary>
    public FileRename? Rename { get; private set; }

    /// <summary>The files that couldn't be, and why.</summary>
    public List<(string Path, string Why)> NotChanged { get; } = [];

    /// <summary>Stopped before the last file (Stop, or GZJam opening).</summary>
    public bool Stopped { get; private set; }

    /// <summary>Does the plan. Run off the window's thread.</summary>
    public static RecipeJob Run(LibraryDatabase database, RecipePlan plan, IReadOnlyList<LibraryRoot> roots,
        IProgress<int>? progress = null, CancellationToken stop = default)
    {
        var job = new RecipeJob(plan.Recipe.Name);
        int at = 0;
        IProgress<int>? From(int start) => progress is null ? null : new Shifted(progress, start);

        if (plan.Tags.Count > 0)
        {
            var save = TagSave.Write(database, plan.Tags, null, From(at), stop);
            job._parts.Add(save);
            job._paths.UnionWith(save.Paths);
            job.NotChanged.AddRange(save.NotWritten);
            job.Stopped = save.Stopped;
            at += plan.Tags.Count;
        }
        foreach (var (step, steps) in plan.Jobs)
        {
            if (job.Stopped || stop.IsCancellationRequested)
            {
                job.Stopped = true;
                break;
            }
            var done = Do(database, step, steps, From(at), stop);
            job._parts.Add(done.Part);
            job._paths.UnionWith(done.Paths);
            job.NotChanged.AddRange(done.Failed);
            job.Stopped = done.Stopped;
            at += done.Count;
        }
        if (!job.Stopped && plan.Renames.Any(r => r.Moves))
        {
            if (stop.IsCancellationRequested)
                job.Stopped = true;
            else
            {
                var rename = FileRename.Run(database, plan.Renames, roots, From(at), stop);
                job._parts.Add(rename);
                job.Rename = rename;
                job.NotChanged.AddRange(rename.NotRenamed);
                job.Stopped = rename.Stopped;
            }
        }
        return job;
    }

    /// <summary>One job on files, as its own tool does it.</summary>
    private static (object Part, IReadOnlySet<string> Paths, IReadOnlyList<(string, string)> Failed, bool Stopped, int Count) Do(
        LibraryDatabase database, RecipeStep step, object steps, IProgress<int>? progress, CancellationToken stop)
    {
        switch (steps)
        {
            case IReadOnlyList<TrackStep> tracks:
            {
                var job = TrackNumberJob.Run(database, tracks, progress, stop);
                return (job, job.Paths, job.NotChanged, job.Stopped, tracks.Count(s => s.Outcome == StepOutcome.Changes));
            }
            case IReadOnlyList<DataStep> data:
            {
                var job = GZJamDataJob.Run(database, data, progress, stop);
                return (job, job.Paths, job.NotChanged, job.Stopped, data.Count(s => s.Outcome == StepOutcome.Changes));
            }
            case IReadOnlyList<CoverStep> covers:
            {
                var job = CoverJob.Run(database, step.CoverTask, step.Longest, covers, progress, stop);
                return (job, job.Paths, job.NotChanged, job.Stopped, covers.Count(s => s.Outcome == CoverOutcome.Changes));
            }
            case IReadOnlyList<TagKindStep> kinds:
            {
                var job = TagKindChange.Run(database, new TagKindChoice(step.Version, step.TakeOffOld, kinds), progress, stop);
                return (job, job.Paths, job.NotChanged, job.Stopped, kinds.Count(s => s.Outcome == TagKindOutcome.Changes));
            }
            default:
                throw new InvalidOperationException($"No job for {step.Kind}");
        }
    }

    /// <summary>How many files Undo goes through: for the progress.</summary>
    public int Work => _parts.Sum(p => p switch
    {
        TagSave save => save.Written,
        TagJob tags => tags.Changed,
        CoverJob covers => covers.Changed,
        TagKindChange kinds => kinds.Changed,
        FileRename rename => rename.Done.Count,
        _ => 0,
    });

    /// <summary>Puts back every part, the last first. The files that couldn't be. Run off the window's thread.</summary>
    public IReadOnlyList<(string Path, string Why)> Undo(IProgress<int>? progress = null)
    {
        var failed = new List<(string, string)>();
        int at = 0;
        foreach (var part in Enumerable.Reverse(_parts))
        {
            IProgress<int>? from = progress is null ? null : new Shifted(progress, at);
            switch (part)
            {
                case FileRename rename:
                    at += rename.Done.Count;
                    failed.AddRange(rename.Undo(from));
                    break;
                case TagJob tags:
                    failed.AddRange(tags.Undo(from));
                    at += tags.Changed;
                    break;
                case CoverJob covers:
                    failed.AddRange(covers.Undo(from));
                    at += covers.Changed;
                    break;
                case TagKindChange kinds:
                    failed.AddRange(kinds.Undo(from));
                    at += kinds.Changed;
                    break;
                case TagSave save:
                    failed.AddRange(save.Undo(from));
                    at += save.Written;
                    break;
            }
        }
        return failed;
    }

    public void Dispose()
    {
        foreach (var part in _parts.OfType<IDisposable>())
            part.Dispose();
    }

    /// <summary>A part's progress, counted on from the parts before it.</summary>
    private sealed class Shifted(IProgress<int> progress, int start) : IProgress<int>
    {
        public void Report(int value) => progress.Report(start + value);
    }
}
