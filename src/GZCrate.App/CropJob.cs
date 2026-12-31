using GZJam.Library;
using Microsoft.Data.Sqlite;

namespace GZCrate.App;

/// <summary>
/// An MP3 cropped over itself (#590), without encoding it again (<see cref="Mp3Cut"/>). The new file is
/// made beside it, decoded and compared first. Then the MP3 as it was goes to the Recycle Bin, and the
/// new one takes its name; its cues move by what was cut. Undo takes the old one out of the bin.
/// </summary>
internal sealed class CropJob
{
    private readonly SongStore _store;
    private readonly Bin _bin;
    private Recycled? _was;
    private TakenSongs? _kept;
    private FileVersion? _made;

    private CropJob(SongStore store, string path, Bin bin) => (_store, Path, _bin) = (store, path, bin);

    public string Path { get; }

    /// <summary>Why nothing was changed; null: it was cropped.</summary>
    public string? Why { get; private set; }

    /// <summary>How long it is now.</summary>
    public TimeSpan Length { get; private set; }

    public bool Done => _was is not null;

    /// <summary>Why this song can't be cropped over itself, before the DJ starts; null: it can. Reads the file: off the window's thread.</summary>
    public static string? WhyNot(string path, Bin bin)
    {
        try
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
                return "The MP3 is read-only";
            if (!bin.TakesFrom(path) || bin.Room(path) is { } room && room <= new FileInfo(path).Length)
                return $"There's no {RecycleBin.Name} for its drive to keep the MP3 as it was";
            return Mp3Cut.WhyNot(BusyFile.ReadAllBytes(path)) is { } why ? $"This MP3 can't be cut without encoding it again ({why})" : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "The MP3 can't be read";
        }
    }

    /// <summary>Crops it. Run off the window's thread: a second or two.</summary>
    /// <param name="mayChange">Whether GZJam is still closed: asked again just before the file is replaced.</param>
    public static CropJob Run(SongStore store, TrimOrder order, Bin bin, CancellationToken stop = default, Func<bool>? mayChange = null)
    {
        var job = new CropJob(store, order.Path, bin);
        try
        {
            job.Crop(order.Trim, stop, mayChange);
        }
        catch (OperationCanceledException)
        {
            job.Why = "it was stopped";
        }
        catch (SongReadException e)
        {
            job.Why = e.Message;
        }
        catch (OutOfMemoryException)
        {
            job.Why = "there isn't enough memory free";
        }
        catch (SqliteException)
        {
            job.Why = "GZJam's library can't be written to";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            job.Why = CdRip.IsFull(e) ? "the drive is full" : e is UnauthorizedAccessException ? "it can't be written to" : $"it's in use, or can't be replaced ({e.Message.TrimEnd('.')})";
        }
        return job;
    }

    private void Crop(SongTrim trim, CancellationToken stop, Func<bool>? mayChange)
    {
        var before = FileVersion.Of(Path) ?? throw new SongReadException("the file isn't there");
        byte[] mp3 = BusyFile.ReadAllBytes(Path);
        var song = SongReader.Read(Path, stop, SongTrim.Longest);
        if (SoundPicture.FramesOf(song) != trim.Frames)
            throw new SongReadException("the file changed since it was opened");
        int start = SoundPicture.SampleAt(trim.Start, song), end = SoundPicture.SampleAt(trim.End, song);
        int Samples(int frames) => (int)((long)frames * song.Rate / RecordedSound.FramesPerSecond);

        string partial = Path + ".partial";
        try
        {
            Mp3Cut.Make(mp3, song, start, end, Samples(trim.FadeIn), Samples(trim.FadeOut), made =>
            {
                File.WriteAllBytes(partial, made);
                return SongReader.Read(partial, stop, SongTrim.Longest);
            });
            File.SetCreationTimeUtc(partial, File.GetCreationTimeUtc(Path));   // when the DJ got it
            stop.ThrowIfCancellationRequested();
            if (mayChange?.Invoke() == false)
                throw new SongReadException("GZJam opened first");
            if (FileVersion.Of(Path) != before)
                throw new SongReadException("another program changed it meanwhile");

            var was = _bin.Put(Path);
            try
            {
                BusyFile.Move(partial, Path);
                var (cut, length) = (TimeSpan.FromSeconds((double)start / song.Rate), TimeSpan.FromSeconds((double)(end - start) / song.Rate));
                if (_store.Has(Path) || _store.Library.KeptFor([Path]).Count > 0)
                    _kept = _store.Library.CropSong(Path, cut, length);
                Length = length;
            }
            catch
            {
                // All of it, or nothing: the song as it was goes back in its place.
                if (File.Exists(Path))
                    BusyFile.Delete(Path);
                _bin.TakeBack(was);
                throw;
            }
            _was = was;
            _made = FileVersion.Of(Path);
            ReadAgain();
        }
        finally
        {
            TakeAway(partial);
        }
    }

    /// <summary>The library reads the song's length and size again, if it has it.</summary>
    private void ReadAgain()
    {
        if (_store.Has(Path))
            new LibraryScanner(_store.Library).AddFiles([Path]);
    }

    /// <summary>Puts the song back as it was, with its cues where they were. Why it couldn't be; null: it was. Run off the window's thread.</summary>
    public string? Undo()
    {
        if (_was is not { } was)
            return null;
        if (FileVersion.Of(Path) is { } now && now != _made)
            return "it changed since";
        string aside = Path + ".partial";
        try
        {
            if (File.Exists(Path))
                BusyFile.Move(Path, aside);   // kept until the other is back
            try
            {
                _bin.TakeBack(was);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (File.Exists(aside))
                    BusyFile.Move(aside, Path);
                return e is FileNotFoundException ? $"it isn't in the {RecycleBin.Name} any more" : $"it couldn't be taken out of the {RecycleBin.Name}";
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "it's in use";
        }
        TakeAway(aside);
        if (_kept is not null)
            _store.Library.UncropSong(Path, _kept);
        ReadAgain();
        _was = null;
        return null;
    }

    private static void TakeAway(string path)
    {
        try
        {
            if (File.Exists(path))
                BusyFile.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left behind: no player takes it for a song.
        }
    }
}
