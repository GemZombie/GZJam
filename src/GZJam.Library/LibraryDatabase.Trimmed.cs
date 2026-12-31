namespace GZJam.Library;

/// <summary>What the DJ marked a song with, to find it by: its heart, energy and labels.</summary>
public sealed record SongMarks(Rating Rating, Energy Energy, IReadOnlyList<string> Labels)
{
    public bool IsEmpty => Rating == Rating.Unrated && Energy == Energy.Unset && Labels.Count == 0;
}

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
    /// tags edited in GZJam (they're in the copy's own). The song keeps everything as it is, or all
    /// but its marks with <paramref name="moveMarks"/>: then only the copy is found by them.
    /// </summary>
    public void CopyToTrimmed(string song, string copy, TimeSpan cut, TimeSpan length, bool moveMarks = false)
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
            if (moveMarks)
                cmd.CommandText += "DELETE FROM marks WHERE path = $song; DELETE FROM track_labels WHERE path = $song;";
            cmd.Parameters.AddWithValue("$copy", copy);
            cmd.Parameters.AddWithValue("$song", song);
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
        MoveMoments(song, copy, cut, length);
    }

    /// <summary>A song's cues and jumps for what's left of it, moved by what was cut from the start; one in a part cut off is left out.</summary>
    private void MoveMoments(string song, string to, TimeSpan cut, TimeSpan length)
    {
        SetCues(to, GetCues(song).Where(q => InTrimmed(q.At, cut, length) is { } at && at < length)
            .Select(q => q with { At = InTrimmed(q.At, cut, length)!.Value }).ToList());
        SetJumps(to, GetJumps(song).Where(j => InTrimmed(j.From, cut, length) is not null && InTrimmed(j.To, cut, length) is not null)
            .Select(j => new SongJump(InTrimmed(j.From, cut, length)!.Value, InTrimmed(j.To, cut, length)!.Value)).ToList());
    }

    /// <summary>What's kept of a song that goes by its time: where things are in it, and what was worked out from its sound.</summary>
    private static readonly string[] TimedTables = ["cues", "jumps", "trims", "analysis"];

    /// <summary>
    /// GZCrate cropped a song's own file (#590): its cues and jumps move by what was cut from the start,
    /// and where it started and ended, and its analysis, are let go. All else GZJam keeps for it stays.
    /// What's returned puts them back (<see cref="UncropSong"/>).
    /// </summary>
    public TakenSongs CropSong(string path, TimeSpan cut, TimeSpan length)
    {
        var taken = new TakenSongs();
        using (var c = Open())
        {
            using var cmd = c.CreateCommand();
            cmd.Parameters.AddWithValue("$from", path);
            cmd.Parameters.AddWithValue("$to", path);
            foreach (string table in TimedTables)
                taken.Rows.AddRange(RowsOf(cmd, table));
        }
        try
        {
            MoveMoments(path, path, cut, length);
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.Parameters.AddWithValue("$path", path);
            cmd.CommandText = "DELETE FROM trims WHERE path = $path; DELETE FROM analysis WHERE path = $path;";
            cmd.ExecuteNonQuery();
        }
        catch
        {
            UncropSong(path, taken);   // all of it, or nothing
            throw;
        }
        return taken;
    }

    /// <summary>The song's file is as it was before <see cref="CropSong"/>: so are its cues and the rest.</summary>
    public void UncropSong(string path, TakenSongs taken)
    {
        using (var c = Open())
        {
            using var cmd = c.CreateCommand();
            cmd.Parameters.AddWithValue("$path", path);
            cmd.CommandText = string.Concat(TimedTables.Select(t => $"DELETE FROM {t} WHERE path = $path;"));
            cmd.ExecuteNonQuery();
        }
        PutBack(taken);
    }

    /// <summary>A song's heart, energy and labels.</summary>
    public SongMarks GetSongMarks(string path)
    {
        var (rating, energy) = GetMarks(path);
        return new SongMarks(rating, energy, GetLabels(path));
    }

    /// <summary>Puts back the marks a trimmed copy took from its song, but for any the DJ gave the song since.</summary>
    public void GiveBackMarks(string song, SongMarks marks)
    {
        var (rating, energy) = GetMarks(song);
        if (rating == Rating.Unrated && marks.Rating != Rating.Unrated)
            SetRating([song], marks.Rating);
        if (energy == Energy.Unset && marks.Energy != Energy.Unset)
            SetEnergy([song], marks.Energy);
        foreach (string label in marks.Labels)
            AddLabel([song], label);
    }
}
