using GZJam.Library;

namespace GZJam.App.ViewModels;

/// <summary>
/// What saving tag edits did (#129): how many songs, how many files were written, and which were
/// kept in the library only, and why. <see cref="Waiting"/>: the ones playing now, whose files are
/// written once they aren't (#461). <see cref="Undo"/> puts every one back as it was.
/// </summary>
public sealed record TagEditOutcome(int Songs, int Written, IReadOnlyList<(Track Track, string Why)> KeptInLibrary,
    IReadOnlyList<(Track Track, bool OnDeck)> Waiting, Func<Task> Undo)
{
    /// <summary>For the notice: "Saved 37 songs, in GZJam's library." / "Saved into 36 files; 1 kept in GZJam's library only: …".</summary>
    public string Message => Waiting.Count switch
    {
        0 => SavedMessage,
        1 => $"{SavedMessage} \"{Waiting[0].Track.DisplayTitle}\" is " + (Waiting[0].OnDeck
            ? "on a deck: its file is written once it's off."
            : "playing in the preview: its file is written once that stops."),
        var n => $"{SavedMessage} {Format.Count(n)} are on a deck or in the preview: their files are written once they aren't.",
    };

    private string SavedMessage
    {
        get
        {
            string songs = Songs == 1 ? "1 song" : $"{Format.Count(Songs)} songs";
            if (Written == 0 && KeptInLibrary.Count == 0)
                return $"Saved {songs}, in GZJam's library.";
            if (KeptInLibrary.Count == 0)
                return Written == 1 ? "Saved into the song's file." : $"Saved into {Format.Count(Written)} files.";
            var (track, why) = KeptInLibrary[0];
            string first = $"\"{track.DisplayTitle}\": {why}";
            string kept = KeptInLibrary.Count == 1
                ? $"kept in GZJam's library only ({first})"
                : $"{Format.Count(KeptInLibrary.Count)} kept in GZJam's library only ({first}, and others)";
            return Written == 0
                ? $"Saved {songs}, {kept}."
                : $"Saved into {(Written == 1 ? "1 file" : $"{Format.Count(Written)} files")}; {kept}.";
        }
    }
}

public sealed partial class MainWindowViewModel
{
    /// <summary>The song's file is open in GZJam: on a deck or being previewed. Its tags aren't written then.</summary>
    internal bool IsPlayingFile(string path) =>
        Decks.Any(d => d.Track?.Path == path) || Preview?.Track?.Path == path;

    /// <summary>
    /// Saves edits to songs' tags (#129), by <see cref="SongFields"/> field (null takes a tag off):
    /// kept in the library, over what the files say; or, with <see cref="AppSettings.WriteTagsToFiles"/>,
    /// written into the files. A file that can't be written keeps them in the library instead; so does
    /// a song on a deck or in the preview, until its file can be written (<see cref="WriteWaitingTagsAsync"/>).
    /// Every copy of the songs on screen shows the edit. Songs outside the library are left out. Null
    /// if there was nothing to save.
    /// </summary>
    public Task<TagEditOutcome?> EditTagsAsync(IReadOnlyList<Track> tracks, IReadOnlyDictionary<string, string?> changes) =>
        EditTagsAsync([.. tracks.Select(t => (t, changes))]);

    /// <summary>The same, with each song's own changes (Fill tags from file name, #273).</summary>
    public async Task<TagEditOutcome?> EditTagsAsync(IReadOnlyList<(Track Track, IReadOnlyDictionary<string, string?> Changes)> edits)
    {
        var each = edits.Where(e => !e.Track.IsOutsideLibrary && e.Changes.Count > 0).DistinctBy(e => e.Track.Path).ToList();
        var songs = each.Select(e => e.Track).ToList();
        if (songs.Count == 0)
            return null;
        bool write = _settings.WriteTagsToFiles;
        var waiting = write
            ? songs.Where(t => IsPlayingFile(t.Path)).Select(t => (Track: t, OnDeck: Decks.Any(d => d.Track?.Path == t.Path))).ToList()
            : [];
        var playing = waiting.Select(w => w.Track.Path).ToHashSet(StringComparer.Ordinal);

        var editsBefore = new Dictionary<string, (IReadOnlyDictionary<string, string?> Edits, IEnumerable<string> ForFile)>(StringComparer.Ordinal);
        var fileBefore = new Dictionary<string, IReadOnlyDictionary<string, string?>>(StringComparer.Ordinal);
        var waitingBefore = new Dictionary<string, IReadOnlyDictionary<string, string?>>(StringComparer.Ordinal);
        var kept = new List<(Track Track, string Why)>();
        await Task.Run(() =>
        {
            lock (_tagFiles)
            {
                var libraryOnly = new List<(string Path, IReadOnlyDictionary<string, string?> Changes)>();
                foreach (var (song, changes) in each)
                {
                    editsBefore[song.Path] = (_database.GetTagEdits(song.Path), _database.GetEditsForFile(song.Path).Keys);
                    if (playing.Contains(song.Path))
                    {
                        if (TagWriter.ReadFields(song.Path, changes.Keys) is { } now)
                            waitingBefore[song.Path] = now;
                    }
                    else if (write)
                    {
                        var old = TagWriter.ReadFields(song.Path, changes.Keys);
                        string? why = old is null ? "the file isn't there" : WriteTags(song.Path, changes);
                        if (why is null)
                        {
                            fileBefore[song.Path] = old!;
                            _database.ClearTagEdits([song.Path], changes.Keys);   // the file says it now; read it again
                            continue;
                        }
                        kept.Add((song, why));
                    }
                    libraryOnly.Add((song.Path, changes));
                }
                // The same changes on every song, as a rule: at once.
                foreach (var group in libraryOnly.GroupBy(l => (l.Changes, ForFile: playing.Contains(l.Path))))
                    _database.EditTags([.. group.Select(l => l.Path)], group.Key.Changes, group.Key.ForFile);
            }
        });
        await ShowTagsChangedAsync(songs);
        if (fileBefore.Count > 0)
            ReadAheadFromQueue();   // a file written is read ahead again
        if (waiting.Count > 0)
            TagsWait();

        string what = songs.Count == 1 ? $"\"{songs[0].DisplayTitle}\"" : $"{songs.Count} songs";
        string fields = string.Join(", ", each.SelectMany(e => e.Changes.Keys).Distinct().Select(SongFields.Describe));
        Log.Info($"Tags edited ({fields}) for {what}: " + (write
            ? $"{fileBefore.Count} written to the files, {kept.Count} kept in the library" + string.Concat(kept.Select(k => $"; {k.Track.Path}: {k.Why}"))
              + string.Concat(waiting.Select(w => $"; {w.Track.Path}: to be written, {(w.OnDeck ? "it's on a deck" : "it's playing in the preview")}"))
            : "kept in the library"));

        bool undone = false;
        async Task Undo()
        {
            if (undone)
                return;
            undone = true;
            var stillPlaying = fileBefore.Keys.Concat(waitingBefore.Keys).Where(IsPlayingFile).ToHashSet(StringComparer.Ordinal);
            var notPutBack = new List<string>();
            await Task.Run(() =>
            {
                lock (_tagFiles)
                {
                    // Written since it was saved (#461): put back like the others.
                    foreach (var (path, old) in waitingBefore)
                    {
                        if (TagWriter.ReadFields(path, old.Keys) is { } now && old.Any(f => now[f.Key] != f.Value))
                            fileBefore[path] = old;
                    }
                    foreach (var (path, old) in fileBefore)
                    {
                        if (stillPlaying.Contains(path) || WriteTags(path, old) is not null)
                            notPutBack.Add(path);
                    }
                    foreach (var (path, (edits, forFile)) in editsBefore)
                    {
                        // A file that can't be put back as it was keeps its old values as edits, so it
                        // shows them; one that's playing is put back once it isn't.
                        var old = notPutBack.Contains(path)
                            ? fileBefore[path].Where(f => !edits.Keys.Any(k => SongFields.Same(k, f.Key))).ToList()
                            : [];
                        _database.SetTagEdits(path, edits.Concat(old).ToDictionary(StringComparer.Ordinal),
                            stillPlaying.Contains(path) ? forFile.Concat(old.Select(f => f.Key)) : forFile);
                    }
                }
            });
            await ShowTagsChangedAsync(songs);
            TagsWait();
            Log.Info($"Tag edits undone for {what}" + (notPutBack.Count > 0 ? $"; {notPutBack.Count} files kept as they were, their old tags in the library" : ""));
        }
        return new TagEditOutcome(songs.Count, fileBefore.Count, kept, waiting, Undo);
    }

    /// <summary>
    /// Writes the edits kept in the library for these songs into their files (#461): what was saved
    /// with writing off, or couldn't be written then. Null if there were none (or writing is off).
    /// </summary>
    public async Task<TagEditOutcome?> WriteEditsToFilesAsync(IReadOnlyList<Track> tracks)
    {
        if (!_settings.WriteTagsToFiles)
            return null;
        return await EditTagsAsync(await Task.Run(() => tracks.Select(t => (t, _database.GetTagEdits(t.Path))).ToList()));
    }

    /// <summary>Held while song files' tags are written, or their edits changed to match.</summary>
    private readonly object _tagFiles = new();

    /// <summary>Writes a file's tags, its audio never being read for a deck meanwhile. Null, or why it couldn't be.</summary>
    private string? WriteTags(string path, IReadOnlyDictionary<string, string?> changes)
    {
        if (FileVersion.Of(path) is not { } version)
            return "the file isn't there";
        string? why = Mix is { } mix ? mix.Songs.Write(path, () => TagWriter.Write(path, changes)) : TagWriter.Write(path, changes);
        if (why is null)
            _database.TagsWritten(path, version);
        return why;
    }

    // ───────────── Edits saved while their song was playing (#461) ─────────────

    /// <summary>How long after a song leaves a deck or the preview: it may be on its way to another.</summary>
    private static readonly TimeSpan TagsWaitFor = TimeSpan.FromSeconds(2);

    private int _tagWaits;   // counts them: only the last one writes
    private bool _tagsMayWait = true;   // until the library's been asked
    private bool _writingWaiting, _tagsClosing;
    private readonly HashSet<string> _tagsNotWritten = new(StringComparer.Ordinal);   // said in the log once

    /// <summary>These songs' waiting edits are in their files now: a song's info takes its dots off.</summary>
    internal event Action<IReadOnlyCollection<string>>? WaitingTagsWritten;

    private void TagsWait()
    {
        _tagsMayWait = true;
        WriteWaitingTagsSoon();
    }

    /// <summary>A deck or the preview changed songs (or writing was turned on): the one it let go may have edits to write.</summary>
    private async void WriteWaitingTagsSoon()
    {
        if (!_tagsMayWait && !_writingWaiting || _tagsClosing || !_settings.WriteTagsToFiles)
            return;
        int wait = ++_tagWaits;
        await Task.Delay(TagsWaitFor);
        if (wait == _tagWaits && !_tagsClosing)
            await WriteWaitingTagsAsync();
    }

    /// <summary>
    /// Writes the edits saved while their songs were playing into the files of the ones that aren't
    /// any more, in the background. One that can't be written now is tried again later.
    /// </summary>
    private async Task WriteWaitingTagsAsync()
    {
        if (_writingWaiting)
        {
            WriteWaitingTagsSoon();
            return;
        }
        _writingWaiting = true;
        _tagsMayWait = false;
        var written = new List<string>();
        try
        {
            foreach (string path in await Task.Run(_database.GetSongsWithEditsForFile))
            {
                if (_tagsClosing || !_settings.WriteTagsToFiles || IsPlayingFile(path))
                {
                    _tagsMayWait = true;
                    continue;
                }
                string? why = await Task.Run(() =>
                {
                    lock (_tagFiles)
                    {
                        if (_tagsClosing)
                            return "GZJam is closing";
                        var changes = _database.GetEditsForFile(path);
                        string? failed = changes.Count == 0 ? null : WriteTags(path, changes);
                        if (failed is null)
                            _database.ClearTagEdits([path], changes.Keys);
                        return failed;
                    }
                });
                if (why is null)
                {
                    written.Add(path);
                    _tagsNotWritten.Remove(path);
                    Log.Info($"Tags saved while it was playing, written now: {path}");
                    continue;
                }
                _tagsMayWait = true;
                if (_tagsNotWritten.Add(path))
                    Log.Info($"Tags saved while it was playing can't be written yet: {path}: {why}");
            }
        }
        catch (Exception ex)
        {
            _tagsMayWait = true;
            Log.Error("Couldn't write tags saved while their song was playing", ex);   // never in the way of the night
        }
        finally
        {
            _writingWaiting = false;
        }
        if (written.Count == 0 || _tagsClosing)
            return;
        ReadAheadFromQueue();
        WaitingTagsWritten?.Invoke(written);
    }

    /// <summary>At closing: a file being written is finished, and no other is started.</summary>
    private void FinishWritingTags()
    {
        _tagsClosing = true;
        if (Monitor.TryEnter(_tagFiles, TimeSpan.FromSeconds(5)))
            Monitor.Exit(_tagFiles);
    }

    /// <summary>
    /// Forgets the library's edits to songs' tags (#129): they show what their files say again.
    /// Returns how to undo it.
    /// </summary>
    public async Task<Func<Task>> UseFileTagsAsync(IReadOnlyList<Track> tracks)
    {
        var songs = tracks.Where(t => !t.IsOutsideLibrary).DistinctBy(t => t.Path).ToList();
        var before = new Dictionary<string, IReadOnlyDictionary<string, string?>>(StringComparer.Ordinal);
        var forFile = new Dictionary<string, IEnumerable<string>>(StringComparer.Ordinal);   // still to be written (#461)
        await Task.Run(() =>
        {
            lock (_tagFiles)
            {
                foreach (Track song in songs)
                {
                    before[song.Path] = _database.GetTagEdits(song.Path);
                    forFile[song.Path] = _database.GetEditsForFile(song.Path).Keys;
                }
                _database.ClearTagEdits(before.Where(b => b.Value.Count > 0).Select(b => b.Key));
            }
        });
        await ShowTagsChangedAsync(songs);
        Log.Info($"The files' own tags again for {Describe(songs, [.. before.Keys])}");
        bool undone = false;
        return async () =>
        {
            if (undone)
                return;
            undone = true;
            await Task.Run(() =>
            {
                foreach (var (path, edits) in before.Where(b => b.Value.Count > 0))
                    _database.SetTagEdits(path, edits, forFile[path]);
            });
            await ShowTagsChangedAsync(songs);
            TagsWait();
        };
    }

    /// <summary>The songs' tags changed in the library: every copy on screen (the list, the queue, the decks, History) shows them.</summary>
    private async Task ShowTagsChangedAsync(IReadOnlyList<Track> songs)
    {
        var fresh = await Task.Run(() => songs.Select(s => _database.FindTrack(s.Path)).ToList());
        var versionKeys = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < songs.Count; i++)
        {
            if (fresh[i] is not { } read)
                continue;
            string path = songs[i].Path;
            string? was = (Library.ResultFor(path) ?? songs[i]).VersionKey;
            if (read.VersionKey != was)
            {
                // A version of another song now, or no longer (#9).
                if (was is not null)
                    versionKeys.Add(was);
                if (read.VersionKey is { } now)
                    versionKeys.Add(now);
            }
            var copies = TracksFor(path)
                .Concat(History.Plays.Select(p => p.Track).Where(t => t.Path == path))
                .Append(songs[i])
                .Distinct();
            foreach (Track copy in copies)
                copy.CopyTagsFrom(read);
        }
        Library.TagsEdited(versionKeys);
    }
}
