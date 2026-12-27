namespace GZJam.Library;

public sealed partial class LibraryDatabase
{
    /// <summary>A cue this close before the cut is at the copy's start, rather than gone: it was put where the music starts, and so was the cut.</summary>
    private static readonly TimeSpan NearCut = TimeSpan.FromMilliseconds(50);

    /// <summary>Where a moment of a song is in a copy without its first <paramref name="cut"/>, <paramref name="length"/> long; null: in a part cut off.</summary>
    public static TimeSpan? InTrimmed(TimeSpan at, TimeSpan cut, TimeSpan length)
    {
        TimeSpan moved = at - cut;
        return moved < -NearCut || moved > length ? null : moved < TimeSpan.Zero ? TimeSpan.Zero : moved;
    }

    /// <summary>
    /// GZCrate saved a trimmed copy of a song (#526): the copy has the song's heart, energy, labels,
    /// EQ and BPM, and its cues and jumps, moved by what was cut from the start; one in a part cut
    /// off is left out. Not where the song starts and ends (the copy is that part), its analysis, or
    /// tags edited in GZJam (they're in the copy's own). The song keeps everything as it is.
    /// </summary>
    public void CopyToTrimmed(string song, string copy, TimeSpan cut, TimeSpan length)
    {
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            CopySongData(c, song, copy);
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                DELETE FROM cues WHERE path = $copy;
                DELETE FROM jumps WHERE path = $copy;
                DELETE FROM trims WHERE path = $copy;
                DELETE FROM analysis WHERE path = $copy;
                DELETE FROM tag_edits WHERE path = $copy;
                UPDATE song_versions SET first = 0 WHERE path = $copy;
                """;   // the version played first stays the one the DJ chose
            cmd.Parameters.AddWithValue("$copy", copy);
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
        SetCues(copy, GetCues(song).Where(q => InTrimmed(q.At, cut, length) is { } at && at < length)
            .Select(q => q with { At = InTrimmed(q.At, cut, length)!.Value }).ToList());
        SetJumps(copy, GetJumps(song).Where(j => InTrimmed(j.From, cut, length) is not null && InTrimmed(j.To, cut, length) is not null)
            .Select(j => new SongJump(InTrimmed(j.From, cut, length)!.Value, InTrimmed(j.To, cut, length)!.Value)).ToList());
    }
}
