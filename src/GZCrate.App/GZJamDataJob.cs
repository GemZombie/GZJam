using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// One line of the plan: a song, what its file says now and what it'll say, or why it stays.
/// <see cref="Bpm"/> and <see cref="Stars"/> are what's written (null: that part stays).
/// </summary>
internal sealed record DataStep(string Path, StepOutcome Outcome, string Now, string WillBe, double? Bpm = null, int? Stars = null)
{
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>Its folder, as the preview's groups show it.</summary>
    public string Folder => Previews.FolderOf(Path);
}

/// <summary>
/// GZJam's BPM and hearts into the files (#76), for other players and DJ tools to see: the BPM
/// GZJam plays by, and a heart as stars (♥ 5 stars, a broken heart 1), each file shown before
/// anything is written. Songs change through a <see cref="TagJob"/>.
/// </summary>
internal static class GZJamDataJob
{
    /// <summary>The stars a heart is written as.</summary>
    public static int? StarsFor(Rating rating) => rating switch
    {
        Rating.Loved => 5,
        Rating.Rejected => 1,
        _ => null,
    };

    // ───────────── The plan ─────────────

    /// <summary>What writing the BPM, the hearts or both would do to these songs. Reads the files.</summary>
    public static IReadOnlyList<DataStep> Plan(IReadOnlyList<Track> songs, bool bpm, bool hearts) =>
        songs.Select(song => Plan(song, bpm, hearts)).ToList();

    private static DataStep Plan(Track song, bool bpm, bool hearts)
    {
        var (file, why) = SafeTagWrite.Open(song.Path);
        if (file is null)
            return new DataStep(song.Path, StepOutcome.Stays, "", "Stays: " + why);
        using (file)
        {
            try
            {
                var now = new List<string>();
                var willBe = new List<string>();
                var stays = new List<string>();
                bool right = false;
                double? newBpm = null;
                int? newStars = null;

                if (bpm)
                {
                    double? fileBpm = TagWriter.Bpm(file);
                    now.Add(BpmText(fileBpm));
                    if (song.Bpm is not { } gzjam)
                    {
                        willBe.Add(BpmText(fileBpm));
                        stays.Add("no BPM in GZJam yet");
                    }
                    else
                    {
                        // As the file will hold it: an MP3's tag keeps 156.5, a FLAC's 157.
                        TagWriter.Apply(file, new Dictionary<string, string?> { [SongFields.Bpm] = SongFields.BpmText(gzjam) });
                        double? written = TagWriter.Bpm(file);
                        willBe.Add(BpmText(written));
                        if (written == fileBpm)
                            right = true;
                        else
                            newBpm = gzjam;
                    }
                }

                if (hearts)
                {
                    int? fileStars = FileRatings.Stars(file);
                    now.Add(StarsText(fileStars));
                    if (StarsFor(song.Rating) is not { } stars)
                    {
                        willBe.Add(StarsText(fileStars));
                        stays.Add("no heart in GZJam");
                    }
                    else if (!FileRatings.CanHold(song.Path))
                    {
                        willBe.Add(StarsText(fileStars));
                        stays.Add($"{Kind(song.Path)} files don't keep ratings");
                    }
                    else if (FileRatings.RatingFromStars(fileStars ?? 0) == song.Rating)
                    {
                        willBe.Add(StarsText(fileStars));
                        right = true;
                    }
                    else
                    {
                        willBe.Add(StarsText(stars));
                        newStars = stars;
                    }
                }

                string nowText = string.Join(" · ", now);
                if (newBpm is not null || newStars is not null)
                    return new DataStep(song.Path, StepOutcome.Changes, nowText, string.Join(" · ", willBe), newBpm, newStars);
                return right
                    ? new DataStep(song.Path, StepOutcome.AlreadyRight, nowText, "Already right")
                    : new DataStep(song.Path, StepOutcome.Stays, nowText, "Stays: " + string.Join(", ", stays));
            }
            catch (Exception e) when (e is TagLib.CorruptFileException or NotSupportedException or NotImplementedException
                                          or ArgumentException or InvalidOperationException)
            {
                return new DataStep(song.Path, StepOutcome.Stays, "", "Stays: its tags can't be read");
            }
        }
    }

    private static string BpmText(double? bpm) => bpm is { } b ? "BPM " + SongFields.BpmText(b) : "No BPM";

    private static string StarsText(int? stars) => stars switch
    {
        null => "No rating",
        1 => "1 star",
        var n => $"{n} stars",
    };

    private static string Kind(string path) => System.IO.Path.GetExtension(path).TrimStart('.').ToUpperInvariant();

    // ───────────── Doing it ─────────────

    /// <summary>Writes every step that changes. Run off the window's thread.</summary>
    public static TagJob Run(LibraryDatabase database, IReadOnlyList<DataStep> plan, IProgress<int>? progress = null, CancellationToken stop = default) =>
        TagJob.Run(database, plan.Where(s => s.Outcome == StepOutcome.Changes).Select(step => (step.Path, (Func<TagLib.File, bool>)(file =>
        {
            if (step.Bpm is { } bpm)
                TagWriter.Apply(file, new Dictionary<string, string?> { [SongFields.Bpm] = SongFields.BpmText(bpm) });
            if (step.Stars is { } stars)
                FileRatings.Write(file, stars);
            return true;
        }))), progress, stop);
}
