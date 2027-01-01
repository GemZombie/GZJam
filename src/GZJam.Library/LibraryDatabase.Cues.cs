using Microsoft.Data.Sqlite;

namespace GZJam.Library;

/// <summary>A cue the DJ marked in a song: a numbered point (1 to 4) to go to at a tap, like the outro.</summary>
public readonly record struct SongCue(int Number, TimeSpan At)
{
    /// <summary>Two cues closer than this are the same place.</summary>
    public static readonly TimeSpan Spacing = TimeSpan.FromSeconds(1);

    /// <summary>The number the next cue gets: the lowest one free; 0 when there's none.</summary>
    public static int NextNumber(IReadOnlyList<SongCue> cues) =>
        Enumerable.Range(1, LibraryDatabase.MaxCues).FirstOrDefault(n => cues.All(c => c.Number != n));

    /// <summary>The number of a cue that's at a place already, if one is.</summary>
    public static int? Near(IEnumerable<SongCue> cues, TimeSpan at) =>
        cues.Where(c => (c.At - at).Duration() < Spacing).Select(c => (int?)c.Number).FirstOrDefault();
}

public sealed partial class LibraryDatabase
{
    /// <summary>The most cues a song can have, numbered 1 to this.</summary>
    public const int MaxCues = 4;

    /// <summary>A file's cues, by number.</summary>
    public IReadOnlyList<SongCue> GetCues(string path)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT number, at_ms FROM cues WHERE path = $path ORDER BY number;";
        cmd.Parameters.AddWithValue("$path", path);
        using var r = cmd.ExecuteReader();
        var cues = new List<SongCue>();
        while (r.Read())
            cues.Add(new SongCue(r.GetInt32(0), TimeSpan.FromMilliseconds(r.GetInt64(1))));
        return cues;
    }

    /// <summary>Replaces a file's cues (none: forgets them).</summary>
    public void SetCues(string path, IReadOnlyList<SongCue> cues)
    {
        using var c = Open();
        using var transaction = c.BeginTransaction();
        using (var clear = c.CreateCommand())
        {
            clear.CommandText = "DELETE FROM cues WHERE path = $path;";
            clear.Parameters.AddWithValue("$path", path);
            clear.ExecuteNonQuery();
        }
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO cues (path, number, at_ms) VALUES ($path, $number, $at);";
        cmd.Parameters.AddWithValue("$path", path);
        var number = cmd.Parameters.Add("$number", SqliteType.Integer);
        var at = cmd.Parameters.Add("$at", SqliteType.Integer);
        foreach (SongCue cue in cues.Where(c => c.Number is >= 1 and <= MaxCues).DistinctBy(c => c.Number))
        {
            number.Value = cue.Number;
            at.Value = (long)cue.At.TotalMilliseconds;
            cmd.ExecuteNonQuery();
        }
        transaction.Commit();
    }
}
