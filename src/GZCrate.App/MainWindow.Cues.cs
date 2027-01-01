using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using GZJam.Library;
using GZJam.UI.Controls;

namespace GZCrate.App;

/// <summary>
/// Cues on the player's waveform (#598): the points in a song to go to at a tap, as in GZJam. Marked
/// while listening here, they're on the deck on the night. Kept in GZJam's library at once, with Undo.
/// </summary>
public partial class MainWindow
{
    private IReadOnlyList<SongCue> _cues = [];   // the song heard's
    private double? _cueMenuAt;

    /// <summary>The cues of the song in the player.</summary>
    internal IReadOnlyList<SongCue> Cues => _cues;

    private void SetUpCues()
    {
        ListenSeek.MarkerMoved += (_, move) =>
        {
            if (move.Kind == MarkerKind.Cue)
                MoveCue(move.Index, Player.Length * move.To);
        };
        // Where on the waveform the menu was asked for, so "here" means that spot.
        ListenSeek.AddHandler(ContextRequestedEvent, (_, e) => _cueMenuAt = e.TryGetPosition(ListenSeek, out var point) ? ListenSeek.FractionAt(point) : null,
            RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        FlyoutMenus.FillAsItOpens(CueMenu, e =>
        {
            if (_player is { IsLoaded: true } player && HeardRow is not null)
                FillCues(CueMenu.Items, player);
            else if (e is not null)
                e.Cancel = true;
        });
        AddCueKey.Click += (_, _) => CueHere();
    }

    private void FillCues(ItemCollection into, ISongPlayer player)
    {
        into.Clear();
        string? why = HeardRow is { } row ? WhyNotMark(row.InLibrary ? [row] : []) : null;
        if (why is not null)
        {
            into.Add(new MenuItem { Header = why, IsEnabled = false });
            return;
        }
        foreach (var cue in _cues)
            Add($"_Go to cue {cue.Number} ({Clock(cue.At)})", () => GoToCue(cue.Number));
        if (_cues.Count > 0)
            into.Add(new Separator());
        if (_cues.Count < LibraryDatabase.MaxCues)
        {
            int number = SongCue.NextNumber(_cues);
            var playhead = player.Position;
            if (_cueMenuAt is { } at && player.Length * at is var here)
                Add($"_Cue {number} here ({Clock(here)})", () => AddCue(here));
            Add($"Cue {number} at the _playhead ({Clock(playhead)})", () => AddCue(playhead));
        }
        foreach (var cue in _cues)
            Add($"_Remove cue {cue.Number} ({Clock(cue.At)})", () => RemoveCue(cue.Number));

        void Add(string header, Action choose)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => choose();
            into.Add(item);
        }
    }

    // ───────────── Going to one ─────────────

    /// <summary>On from a cue, playing if it was.</summary>
    internal void GoToCue(int number)
    {
        if (_cues.FirstOrDefault(c => c.Number == number) is { Number: > 0 } cue && WhyNotListen() is null)
            SeekTo(cue.At);
    }

    // ───────────── Marking them ─────────────

    /// <summary>C: a cue where the song is now.</summary>
    internal void CueHere()
    {
        if (HeardToMark() is not null && _player is { IsLoaded: true } player)
            AddCue(player.Position);
    }

    internal void AddCue(TimeSpan at) => GiveCues(were =>
    {
        int number = SongCue.NextNumber(were);
        return number == 0 ? (null, "This song has four cues already: remove one first.")
            : SongCue.Near(were, at) is { } near ? (null, $"Cue {near} is there already.")
            : ([.. were.Append(new SongCue(number, at)).OrderBy(c => c.Number)], $"Cue {number} at {Clock(at)}.");
    });

    /// <summary>A cue dragged along the waveform; it keeps its number.</summary>
    internal void MoveCue(int number, TimeSpan to)
    {
        // Shown there at once; if it can't go there, it's back where it was when that's known.
        _cues = _cues.Select(c => c.Number == number ? c with { At = to } : c).ToList();
        ShowListening();
        GiveCues(were => SongCue.Near(were.Where(c => c.Number != number), to) is { } near ? (null, $"Cue {near} is there already.")
            : (were.Select(c => c.Number == number ? c with { At = to } : c).ToList(), $"Cue {number} moved to {Clock(to)}."));
    }

    internal void RemoveCue(int number) => GiveCues(were => (were.Where(c => c.Number != number).ToList(), $"Removed cue {number}."));

    private void GiveCues(Func<IReadOnlyList<SongCue>, (IReadOnlyList<SongCue>? Cues, string Said)> to)
    {
        if (HeardToMark() is not { } row)
        {
            ReadCues();
            ShowListening();
            return;
        }
        string path = row.Path, those = Those([row]);
        Mark(library => MarkJob.SetCues(library, path, to, said => $"{those}: {char.ToLowerInvariant(said[0])}{said[1..]}"));
        Marking = Then(Marking);

        async Task Then(Task marked)
        {
            await marked;
            ReadCues();   // as they are now, whatever came of it
            ShowListening();
        }
    }

    // ───────────── Showing them ─────────────

    private void ReadCues()
    {
        _cues = _heard is { } path ? Read(l => l.GetCues(path), []) : [];
        ShowCueKeys();
    }

    /// <summary>A key for each cue, with its number, as over the waveform in GZJam.</summary>
    private void ShowCueKeys()
    {
        while (CueKeys.Children.Count > 1)
            CueKeys.Children.RemoveAt(0);
        foreach (var cue in _cues.Reverse())
        {
            var key = new Button { Classes = { "cue" }, Content = cue.Number.ToString(System.Globalization.CultureInfo.InvariantCulture) };
            AutomationProperties.SetName(key, $"Cue {cue.Number}");
            ToolTip.SetTip(key, $"Go to cue {cue.Number} ({Clock(cue.At)}). Drag its flag on the waveform to move it, or right-click there to remove it");
            key.Click += (_, _) => GoToCue(cue.Number);
            CueKeys.Children.Insert(0, key);
        }
    }

    /// <summary>The flags on the waveform, and whether a cue can be made or gone to now.</summary>
    private void ShowCues(bool canPlay, bool canMark, TimeSpan length)
    {
        List<CueMarker> flags = length > TimeSpan.Zero && canPlay ? [.. _cues.Select(c => new CueMarker(c.At / length, c.Number))] : [];
        if (ListenSeek.Cues is not { } shown || !shown.SequenceEqual(flags))
            ListenSeek.Cues = flags;
        foreach (var key in CueKeys.Children)
            key.IsEnabled = key == AddCueKey ? canPlay && canMark && _cues.Count < LibraryDatabase.MaxCues : canPlay;
    }
}
