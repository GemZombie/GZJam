using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// The part of a song to keep (#526), in frames (<see cref="SoundPicture"/>), and how long it fades.
/// An end that's cut always fades for a frame, so it doesn't start or stop with a click.
/// </summary>
/// <param name="Frames">How long the whole song is.</param>
internal sealed record SongTrim(int Start, int End, int FadeIn, int FadeOut, int Frames)
{
    /// <summary>The longest song that's trimmed: it's held in memory whole.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(20);

    /// <summary>The song as it is: nothing to save.</summary>
    public bool IsWhole => Start == 0 && End == Frames && FadeIn == 0 && FadeOut == 0;

    /// <summary>What's kept, or <paramref name="most"/> frames of it from <paramref name="skip"/> on, just as it's saved.</summary>
    public Recording Of(Recording song, int skip = 0, int most = int.MaxValue)
    {
        int start = SoundPicture.SampleAt(Start, song), length = SoundPicture.SampleAt(End, song) - start;
        int fadeIn = Samples(FadeIn > 0 ? FadeIn : Start > 0 ? 1 : 0), fadeOut = Samples(FadeOut > 0 ? FadeOut : End < Frames ? 1 : 0);
        int from = Samples(skip), count = Math.Min(length - from, most > Frames ? length : Samples(most));
        var kept = song.Channels.Select(c => c.AsSpan(start + from, count).ToArray()).ToArray();
        foreach (var channel in kept)
        {
            for (int i = 0; i < count; i++)
            {
                if (from + i >= fadeIn && from + i < length - fadeOut)
                    i = Math.Max(i, length - fadeOut - from - 1);   // on to the fade at its end
                else
                    channel[i] *= (float)SongFade.At(from + i + 0.5, length, fadeIn, fadeOut);
            }
        }
        return new Recording(kept, song.Rate);

        int Samples(int frames) => (int)((long)frames * song.Rate / RecordedSound.FramesPerSecond);
    }
}

/// <summary>A song to save a trimmed copy of (#526).</summary>
/// <param name="MovesMarks">Its heart, energy and labels go to the copy, rather than both having them.</param>
/// <param name="OverSong">An MP3 cropped over itself (<see cref="CropJob"/>), with no copy.</param>
internal sealed record TrimOrder(string Path, SongTrim Trim, bool MovesMarks = false, bool OverSong = false) : CopyOrder(Path)
{
    private SongMarks? _moved;
    private TimeSpan _cut, _length;

    public override string Kind => "trimmed";

    public override Recording Make(CancellationToken stop)
    {
        var song = SongReader.Read(Path, stop, SongTrim.Longest);
        if (SoundPicture.FramesOf(song) != Trim.Frames)
            throw new SongReadException("the file changed since it was opened");
        var kept = Trim.Of(song);
        _cut = TimeSpan.FromSeconds((double)SoundPicture.SampleAt(Trim.Start, song) / song.Rate);
        _length = kept.Length;
        return kept;
    }

    /// <summary>Its cues and the rest go along, moved by what was cut from the start.</summary>
    public override void Added(LibraryDatabase library, string copy)
    {
        _moved = MovesMarks ? library.GetSongMarks(Path) : null;
        library.CopyToTrimmed(Path, copy, _cut, _length, MovesMarks);
    }

    public override void Undone(LibraryDatabase library)
    {
        if (_moved is not null)
            library.GiveBackMarks(Path, _moved);
    }
}
