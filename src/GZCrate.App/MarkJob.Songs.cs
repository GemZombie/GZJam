using GZJam.Audio;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>What a song's BPM is, and which songs are versions of one (#597), as GZJam keeps them.</summary>
internal sealed partial class MarkJob
{
    /// <summary>The songs' BPM or versions are others now: they're read again, not only their marks.</summary>
    public bool ChangesSongs { get; private init; }

    // ───────────── BPM ─────────────

    /// <summary>Sets songs' BPM by hand, each its own; the tag in the file stays as it is.</summary>
    public static MarkJob SetBpm(LibraryDatabase library, IReadOnlyList<(string Path, double? Bpm)> songs, string said)
    {
        var were = songs.Select(s => (s.Path, Was: library.GetManualBpm(s.Path), Now: s.Bpm)).Where(s => s.Was != s.Now).ToList();
        void Set(IEnumerable<(string Path, double? Bpm)> to)
        {
            foreach (var group in to.ToList().GroupBy(s => s.Bpm))
                library.SetManualBpm(group.Select(s => s.Path), group.Key);
        }
        Set(were.Select(s => (s.Path, s.Now)));
        return new MarkJob(were.Select(s => s.Path).ToList(), () => Set(were.Where(s => library.GetManualBpm(s.Path) == s.Now).Select(s => (s.Path, s.Was)).ToList()))
        {
            ChangesSongs = true, Said = said,
        };
    }

    private sealed record BpmWas(string Path, double? Typed, BpmRange? Range, FileVersion Version, StoredAnalysis? Analysis);

    /// <summary>
    /// Listens to songs again for their BPM, in a range the DJ chose (null: anywhere, as GZJam does by
    /// itself), and forgets one typed or tapped. What GZJam had found is kept, for Undo.
    /// </summary>
    /// <param name="listen">Listens to one song; it may be called for several at once.</param>
    /// <param name="said">What's said, of how many songs were listened to and how many couldn't be.</param>
    public static MarkJob FindBpm(LibraryDatabase library, IReadOnlyList<string> paths, BpmRange? range, Func<string, BpmRange?, CancellationToken, StoredAnalysis> listen,
        IProgress<int>? progress, CancellationToken stop, Func<int, int, string> said)
    {
        var gate = new Lock();
        var were = new List<BpmWas>();
        int done = 0, failed = 0;
        Parallel.ForEach(paths, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, (path, loop) =>
        {
            if (stop.IsCancellationRequested)
            {
                loop.Stop();
                return;
            }
            try
            {
                if (FileVersion.Of(path) is not { } version)
                    throw new FileNotFoundException(null, path);
                var was = new BpmWas(path, library.GetManualBpm(path), library.GetBpmRange(path), version, library.GetAnalysis(path, version));
                // Back to GZJam's own, and that's there already: nothing to listen for.
                bool known = range is null && was.Range is null && was.Analysis is { Bpm: not null } analysis && analysis.Version >= TrackAnalyzer.Version;
                var heard = known ? null : listen(path, range, stop);
                lock (gate)
                {
                    if (stop.IsCancellationRequested)
                        return;   // GZJam may be open now: the library is its own
                    if (was.Typed is not null)
                        library.SetManualBpm([path], null);
                    library.SetBpmRange(path, range);
                    if (heard is not null)
                        library.SaveAnalysis(path, version, heard);
                    were.Add(was);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e) when (e is AudioException or IOException or UnauthorizedAccessException)
            {
                Interlocked.Increment(ref failed);
            }
            progress?.Report(Interlocked.Increment(ref done));
        });
        return new MarkJob(were.Select(w => w.Path).ToList(), () =>
        {
            foreach (var was in were.Where(w => library.GetManualBpm(w.Path) is null && library.GetBpmRange(w.Path) == range))
            {
                library.SetBpmRange(was.Path, was.Range);
                if (was.Typed is { } typed)
                    library.SetManualBpm([was.Path], typed);
                if (was.Analysis is { } analysis && library.GetAnalysis(was.Path, was.Version) is not null)
                    library.SaveAnalysis(was.Path, was.Version, analysis);
            }
        }) { ChangesSongs = true, Said = said(were.Count, failed) };
    }

    // ───────────── Cues ─────────────

    /// <summary>Sets a song's cues (#598), by the ones it has; none given: they can't be that, and what's said says why.</summary>
    public static MarkJob SetCues(LibraryDatabase library, string path, Func<IReadOnlyList<SongCue>, (IReadOnlyList<SongCue>? Cues, string Said)> to, Func<string, string> done)
    {
        var were = library.GetCues(path);
        var (cues, said) = to(were);
        if (cues is null)
            return new MarkJob([], () => { }) { Said = said };
        library.SetCues(path, cues);
        var left = library.GetCues(path);
        return new MarkJob(were.SequenceEqual(left) ? [] : [path], () =>
        {
            if (library.GetCues(path).SequenceEqual(left))
                library.SetCues(path, were);
        }) { Said = done(said) };
    }

    // ───────────── Versions of one song ─────────────

    /// <summary>"Play this version first": the one on its song's row in GZJam, ahead of the one played most; or not any more.</summary>
    public static MarkJob PlayFirst(LibraryDatabase library, string path, bool first, string said) => ChangeVersions(library, [path], () =>
    {
        if (first)
            library.SetFirstVersion(path);
        else
            library.SetVersionChoice(path, (library.VersionChoiceOf(path) ?? new VersionChoice(null, false)) with { First = false });
    }, said);

    /// <summary>"Not a version of this song": each on its own, whatever its title and artist say.</summary>
    public static MarkJob SplitVersions(LibraryDatabase library, IReadOnlyList<string> paths, string said) => ChangeVersions(library, paths, () =>
    {
        foreach (string path in paths)
            library.SplitVersion(path);
    }, said);

    /// <summary>"Versions of one song": songs the match missed, each with its versions, join the one with the most.</summary>
    public static MarkJob JoinVersions(LibraryDatabase library, IReadOnlyList<string> paths, Func<Track, string> said)
    {
        var songs = library.FindTracks(paths).Values.OrderByDescending(t => t.VersionCount).ToList();
        if (songs.Count == 0)
            return new MarkJob([], () => { });
        var to = songs[0];
        return ChangeVersions(library, paths, () =>
        {
            foreach (var song in songs.Skip(1).Where(s => s.VersionKey is null || s.VersionKey != to.VersionKey))
                foreach (string path in VersionsOf(library, song))   // the whole song, not only the one chosen
                    library.JoinVersion(path, to.Path);
        }, said(to));
    }

    private static IEnumerable<string> VersionsOf(LibraryDatabase library, Track song) =>
        song.VersionKey is { } key && song.VersionCount > 1 ? library.VersionsOf(key).Select(v => v.Path).ToList() : [song.Path];

    private static MarkJob ChangeVersions(LibraryDatabase library, IReadOnlyList<string> paths, Action change, string said)
    {
        // Every song it may touch: these, and their versions (one played first takes it from another).
        var songs = library.FindTracks(paths).Values.SelectMany(s => VersionsOf(library, s)).Distinct(StringComparer.Ordinal).ToList();
        var were = songs.ToDictionary(p => p, library.VersionChoiceOf, StringComparer.Ordinal);
        change();
        var left = songs.ToDictionary(p => p, library.VersionChoiceOf, StringComparer.Ordinal);
        bool changed = songs.Any(p => were[p] != left[p]);
        return new MarkJob(changed ? songs : [], () =>
        {
            // One that was first last, as setting it takes it from the others.
            foreach (string path in songs.Where(p => were[p] != left[p] && library.VersionChoiceOf(p) == left[p]).OrderBy(p => were[p]?.First == true).ToList())
                library.SetVersionChoice(path, were[path]);
        }) { ChangesSongs = true, Said = said };
    }
}
