using System.Globalization;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// One line of the plan: a song, its track number as the file has it now and as it'll be, or why
/// it stays. <see cref="Number"/> is what's written.
/// </summary>
internal sealed record TrackStep(string Path, StepOutcome Outcome, string Now, string WillBe, int? Number = null)
{
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>Its folder, as the preview's groups show it.</summary>
    public string Folder => Previews.FolderOf(Path);
}

/// <summary>
/// Track numbers in the files (#76): written with two digits (1 becomes 01, so players that sort
/// by text put 10 after 9), and songs with none numbered: from the file name where it starts with
/// a number, else by their place in file-name order. Every file shown before anything is written;
/// songs change through a <see cref="TagJob"/>. Numbered as they're listed, or from their file
/// names (#588), they're changes to save, as the tag panel's are.
/// </summary>
internal static class TrackNumberJob
{
    // ───────────── Numbers to save ─────────────

    /// <summary>1, 2, 3 in the order given (the table's), each folder from 1.</summary>
    public static IReadOnlyList<TrackStep> InOrder(IReadOnlyList<SongRow> songs)
    {
        var last = new Dictionary<string, int>(StringComparer.Ordinal);
        return songs.Select(s => Step(s, last[s.Folder] = last.GetValueOrDefault(s.Folder) + 1)).ToList();
    }

    /// <summary>The number each file name starts with ("01 - Caldonia.mp3").</summary>
    public static IReadOnlyList<TrackStep> FromNames(IReadOnlyList<SongRow> songs) => songs.Select(s => Step(s, FileNameTags.Guess(s.FileName).Track)).ToList();

    private static TrackStep Step(SongRow song, int? number)
    {
        string now = song.TrackNumber ?? "None";
        if (number is not { } n)
            return new TrackStep(song.Path, StepOutcome.Stays, now, "Stays: no number in its file name");
        string willBe = n.ToString(CultureInfo.InvariantCulture);
        return willBe == now ? new TrackStep(song.Path, StepOutcome.AlreadyRight, now, "Already right") : new TrackStep(song.Path, StepOutcome.Changes, now, willBe, n);
    }

    /// <summary>Takes the new numbers, as changes not saved yet. How many songs changed.</summary>
    public static int Take(IReadOnlyList<SongRow> songs, IReadOnlyList<TrackStep> plan)
    {
        var numbers = plan.Where(s => s.Outcome == StepOutcome.Changes).ToDictionary(s => s.Path, s => s.WillBe, StringComparer.Ordinal);
        foreach (var song in songs)
        {
            if (numbers.TryGetValue(song.Path, out string? number))
                song.Set(SongFields.Track, number);
        }
        return numbers.Count;
    }

    // ───────────── The plan for the files ─────────────

    /// <summary>What the job would do to these songs, in the order given. Reads the files.</summary>
    public static IReadOnlyList<TrackStep> Plan(IReadOnlyList<string> songs, bool twoDigits, bool fillIn)
    {
        var steps = new Dictionary<string, TrackStep>(StringComparer.Ordinal);
        foreach (var folder in songs.Distinct(StringComparer.Ordinal).GroupBy(s => Path.GetDirectoryName(s)!, StringComparer.Ordinal))
        {
            var read = folder.ToDictionary(s => s, Read, StringComparer.Ordinal);
            var byName = folder.OrderBy(s => Path.GetFileName(s)!, NaturalComparer.Instance).ToList();
            var taken = new Dictionary<int, string>();
            foreach (string song in byName)
            {
                if (read[song].Number is { } n)
                    taken.TryAdd(n, song);
            }
            foreach (string song in byName)
            {
                var (now, number, why) = read[song];
                if (why is not null)
                    steps[song] = new TrackStep(song, StepOutcome.Stays, "", "Stays: " + why);
                else if (number is { } n)
                    steps[song] = twoDigits ? Step(song, now, n) : new TrackStep(song, StepOutcome.AlreadyRight, now!, "Has a number");
                else if (!fillIn)
                    steps[song] = new TrackStep(song, StepOutcome.Stays, "None", "Stays: no number");
                else
                {
                    int want = FileNameTags.Guess(Path.GetFileName(song)).Track ?? byName.IndexOf(song) + 1;
                    if (taken.TryGetValue(want, out string? other))
                    {
                        steps[song] = new TrackStep(song, StepOutcome.Stays, "None", $"Stays: {Path.GetFileName(other)} is number {want}");
                        continue;
                    }
                    taken[want] = song;
                    steps[song] = Step(song, "None", want);
                }
            }
        }
        return songs.Distinct(StringComparer.Ordinal).Select(s => steps[s]).ToList();
    }

    /// <summary>Writing <paramref name="number"/>, worked out on the file in memory: what it'll say.</summary>
    private static TrackStep Step(string song, string? now, int number)
    {
        var (file, why) = SafeTagWrite.Open(song);
        if (file is null)
            return new TrackStep(song, StepOutcome.Stays, now ?? "", "Stays: " + why);
        using (file)
        {
            Write(file, number);
            string willBe = Text(file) ?? number.ToString(CultureInfo.InvariantCulture);
            return willBe == now
                ? new TrackStep(song, StepOutcome.AlreadyRight, now, "Already right")
                : new TrackStep(song, StepOutcome.Changes, now ?? "None", willBe, number);
        }
    }

    /// <summary>A song's track number as its file has it ("1", "01/12"), the number, or why it can't be read.</summary>
    private static (string? Now, int? Number, string? Why) Read(string song)
    {
        var (file, why) = SafeTagWrite.Open(song);
        if (file is null)
            return (null, null, why);
        using (file)
        {
            try
            {
                int track = (int)file.Tag.Track;
                return track > 0 ? (Text(file) ?? track.ToString(CultureInfo.InvariantCulture), track, null) : (null, null, null);
            }
            catch (Exception e) when (e is TagLib.CorruptFileException or NotSupportedException or ArgumentException or InvalidOperationException)
            {
                return (null, null, "its tags can't be read");
            }
        }
    }

    /// <summary>The track number as text where the file keeps it as text (ID3, Vorbis, APE); null where it's a number (M4A, WMA).</summary>
    private static string? Text(TagLib.File file)
    {
        if (file.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3
            && id3.GetFrames<TagLib.Id3v2.TextInformationFrame>("TRCK").SelectMany(f => f.Text).FirstOrDefault() is { Length: > 0 } trck)
            return trck;
        if (file.GetTag(TagLib.TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph && xiph.GetFirstField("TRACKNUMBER") is { Length: > 0 } vorbis)
            return vorbis;
        if (file.GetTag(TagLib.TagTypes.Ape) is TagLib.Ape.Tag ape && ape.GetItem("Track")?.ToString() is { Length: > 0 } item)
            return item;
        return null;
    }

    /// <summary>The number into the file's tags: TagLib# writes it with two digits, and the album's count stays ("01/12").</summary>
    private static void Write(TagLib.File file, int number) =>
        TagWriter.Apply(file, new Dictionary<string, string?> { [SongFields.Track] = number.ToString(CultureInfo.InvariantCulture) });

    // ───────────── Doing it ─────────────

    /// <summary>Writes every step that changes. Run off the window's thread.</summary>
    public static TagJob Run(SongStore store, IReadOnlyList<TrackStep> plan, IProgress<int>? progress = null, CancellationToken stop = default) =>
        TagJob.Run(store, plan.Where(s => s.Outcome == StepOutcome.Changes).Select(step => (step.Path, (Func<TagLib.File, bool>)(file =>
        {
            Write(file, step.Number!.Value);
            return true;
        }))), progress, stop);
}
