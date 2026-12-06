using GZJam.Library;

namespace GZJam.App.ViewModels;

/// <summary>
/// Versions of the same song (#9). Choosing one at play time: on a deck before the room hears it,
/// and in the queue, its versions chip lists them, and the one picked takes its place. And the
/// DJ's say over them, in a song's menu: not a version, versions of one song, play this one first.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>Every version of a song (it among them), the one to play first first: the song list's own copy of each where it has one.</summary>
    public IReadOnlyList<Track> VersionsOf(Track track) =>
        track.VersionKey is { } key && track.VersionCount > 1
            ? [.. _database.VersionsOf(key).Select(v => Library.ResultFor(v.Path) ?? v)]
            : [track];

    /// <summary>
    /// A version, for its versions list: "Live in Paris · 1958 · 3:12 · 142 BPM · played 5× · ♥".
    /// Its title (and artist) first if they aren't <paramref name="beside"/>'s.
    /// </summary>
    public static string DescribeVersion(Track version, Track beside)
    {
        var parts = new List<string>(7);
        bool otherArtist = version.DisplayArtist != beside.DisplayArtist;
        if (version.DisplayTitle != beside.DisplayTitle || otherArtist)
            parts.Add(otherArtist ? $"{version.DisplayTitle} – {version.DisplayArtist}" : version.DisplayTitle);
        parts.Add(WhereFrom(version));
        if (version.Year is { } year)
            parts.Add(year.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (version.Duration > TimeSpan.Zero)
            parts.Add(Format.Duration(version.Duration));
        if (version.Bpm is { } bpm)
            parts.Add($"{Format.Bpm(bpm)} BPM");
        if (version.PlayCount > 0)
            parts.Add(version.PlayCount == 1 ? "played once" : $"played {version.PlayCount}×");
        if (version.Rating == Rating.Loved)
            parts.Add("♥");
        return string.Join(" · ", parts);
    }

    /// <summary>Its album, or with none its folder's name.</summary>
    private static string WhereFrom(Track version) =>
        !string.IsNullOrWhiteSpace(version.Album) ? version.Album
        : Path.GetFileName(Path.GetDirectoryName(version.Path)) is { Length: > 0 } folder ? folder
        : version.FileName;

    /// <summary>
    /// Another version of the deck's song in its place, before the room hears it: the deck starts
    /// it from its start, as any song loaded. Not while the room hears the deck. Undoable.
    /// </summary>
    public async Task<bool> SwapVersionAsync(DeckViewModel deck, Track version)
    {
        if (deck.Track is not { } was || was.Path == version.Path)
            return false;
        if (deck.IsOnAir)
        {
            ShowNotice($"Deck {deck.Label} is playing to the room: its version can be swapped once it's out of the room.");
            return false;
        }
        if (!await LoadToDeckAsync(deck, version, swap: true))
            return false;
        Log.Info($"Deck {deck.Label}: another version of \"{was.DisplayTitle}\" swapped in: {version.Path} for {was.Path}");
        ShowNotice($"Deck {deck.Label}: \"{version.DisplayTitle}\" from {WhereFrom(version)}", 6,
            undo: () => _ = SwapVersionAsync(deck, was));
        return true;
    }

    /// <summary>Another version of a queued song in its place in the queue. Undoable.</summary>
    public void SwapVersion(QueueItem item, Track version)
    {
        Track was = item.Track;
        if (was.Path == version.Path || Queue.Replace(item, version) is not { } now)
            return;
        Log.Info($"Queue: another version of \"{was.DisplayTitle}\" swapped in: {version.Path} for {was.Path}");
        ShowNotice($"Queued: \"{version.DisplayTitle}\" from {WhereFrom(version)}", 6, undo: () =>
        {
            Queue.Replace(now, was);
            Log.Info($"Queue: version swap undone, {was.Path} again");
        });
    }

    /// <summary>Songs whose versions the DJ can choose: the library's, here.</summary>
    public static bool CanHaveVersions(IReadOnlyList<Track> tracks) =>
        tracks.Count > 0 && tracks.All(t => !t.IsOutsideLibrary && !t.IsOnServerOnly);

    /// <summary>Two or more songs, not all versions of one already: "Versions of one song" can join them.</summary>
    public static bool CanJoinVersions(IReadOnlyList<Track> tracks) =>
        CanHaveVersions(tracks) && tracks.Select(t => t.VersionKey ?? "\u001f" + t.Path).Distinct(StringComparer.Ordinal).Count() > 1;

    /// <summary>
    /// "Play this version first" (<paramref name="first"/>), or not any more: the version on its
    /// song's row, ahead of the one played most. Undoable.
    /// </summary>
    public Task PlayVersionFirstAsync(Track track, bool first = true) =>
        ChangeVersionsAsync([track], () =>
        {
            if (first)
                _database.SetFirstVersion(track.Path);
            else
                _database.SetVersionChoice(track.Path, (_database.VersionChoiceOf(track.Path) ?? new VersionChoice(null, false)) with { First = false });
        }, first
            ? $"\"{track.DisplayTitle}\" from {WhereFrom(track)} is the version on its song's row now"
            : $"\"{track.DisplayTitle}\" from {WhereFrom(track)} isn't played first any more");

    /// <summary>"Not a version of this": each song on its own, whatever its title and artist say. Undoable.</summary>
    public Task NotAVersionAsync(IReadOnlyList<Track> tracks)
    {
        var split = tracks.Where(t => t.VersionCount > 1).DistinctBy(t => t.Path).ToList();
        if (split.Count == 0)
            return Task.CompletedTask;
        return ChangeVersionsAsync(split, () =>
        {
            foreach (Track track in split)
                _database.SplitVersion(track.Path);
        }, split.Count == 1 ? $"\"{split[0].DisplayTitle}\" from {WhereFrom(split[0])} is a song of its own now"
            : $"{split.Count} songs are songs of their own now");
    }

    /// <summary>
    /// "Versions of one song": songs the match missed (a misspelled title, a different credit),
    /// each with its versions, join the one with the most. Undoable.
    /// </summary>
    public Task JoinVersionsAsync(IReadOnlyList<Track> tracks)
    {
        if (!CanJoinVersions(tracks))
            return Task.CompletedTask;
        Track to = tracks.OrderByDescending(t => t.VersionCount).First();
        return ChangeVersionsAsync(tracks, () =>
        {
            foreach (Track track in tracks)
            {
                if (track.VersionKey is { } key && key == to.VersionKey)
                    continue;
                // The whole song: every version of it, not just the one on its row.
                var paths = track.VersionKey is { } k && track.VersionCount > 1
                    ? _database.VersionsOf(k).Select(v => v.Path).ToList()
                    : [track.Path];
                foreach (string path in paths)
                    _database.JoinVersion(path, to.Path);
            }
        }, $"{tracks.Count} songs are versions of \"{to.DisplayTitle}\" now");
    }

    /// <summary>
    /// Makes a change to songs' versions off the window's thread, with an Undo that puts back what
    /// each song and its versions had chosen; then the song list, decks and queue show it.
    /// </summary>
    private async Task ChangeVersionsAsync(IReadOnlyList<Track> tracks, Action change, string done)
    {
        var before = await Task.Run(() =>
        {
            // Every song it may touch: these, and their versions (playing one first clears the others).
            var paths = new HashSet<string>(StringComparer.Ordinal);
            foreach (Track track in tracks)
            {
                paths.Add(track.Path);
                if (track.VersionKey is { } key && track.VersionCount > 1)
                    paths.UnionWith(_database.VersionsOf(key).Select(v => v.Path));
            }
            var choices = paths.ToDictionary(p => p, _database.VersionChoiceOf, StringComparer.Ordinal);
            change();
            return choices;
        });
        Log.Info($"Versions: {done}");
        await ShowVersionsChangedAsync();
        ShowNotice(done, 6, undo: async () =>
        {
            await Task.Run(() =>
            {
                // Not first ones before the first: setting one first clears the others.
                foreach (var (path, choice) in before.OrderBy(c => c.Value?.First == true))
                    _database.SetVersionChoice(path, choice);
            });
            Log.Info($"Versions: undone ({done})");
            await ShowVersionsChangedAsync();
        });
    }

    /// <summary>Songs' versions changed: the song list reads them again, and the songs on decks and in the queue are counted again.</summary>
    private async Task ShowVersionsChangedAsync()
    {
        var shown = Decks.Select(d => d.Track).Concat(Queue.Items.Select(i => i.Track)).OfType<Track>().ToList();
        var fresh = await Task.Run(() => _database.FindTracks(shown.Select(t => t.Path)));
        foreach (Track track in shown)
        {
            if (fresh.TryGetValue(track.Path, out Track? read))
            {
                track.VersionKey = read.VersionKey;
                track.VersionCount = read.VersionCount;
            }
        }
        foreach (DeckViewModel deck in Decks)
            deck.VersionsChanged();
        Library.RefreshResults();
    }
}
