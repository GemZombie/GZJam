using System.Buffers.Binary;
using System.Text;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using GZCrate.App.Look;
using GZJam.Library;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// An MP3 cropped over itself (#590): what's kept is the same sound to the sample, as nothing is encoded
/// again; its tags stay; its cues move; the MP3 as it was goes to the bin, and Undo brings it back.
/// </summary>
public sealed class CropTests : IDisposable
{
    private const int Second = RecordedSound.FramesPerSecond;

    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-crop-").FullName;
    private readonly string _music;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;
    private bool _hasBin = true;

    public CropTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _music = Path.Combine(_folder, "Music");
        Directory.CreateDirectory(_music);
        _root = _database.AddRoot(_music);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Bin TestBin => new(_ => _hasBin, _ => null, path => RecycleBin.Freedesktop.Recycle(path, Path.Combine(_folder, "trash"), path), RecycleBin.Restore);

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>12 seconds of a tone that wanders, with noise that comes and goes, so its frames are all kinds of sizes.</summary>
    private string Song(string name = "Caldonia.mp3", RipFormat format = RipFormat.Mp3V0, int rate = 44100, int channels = 2)
    {
        string path = Path.GetFullPath(Path.Combine(_music, name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        int samples = 12 * rate;
        var noise = new Random(590);
        var sound = new byte[samples * channels * 2];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / rate;
            for (int c = 0; c < channels; c++)
            {
                double value = 0.4 * Math.Sin(2 * Math.PI * (220 + 25 * t + 110 * c) * t) + (Math.Sin(5 * t + c) > 0 ? 0.15 * (noise.NextDouble() - 0.5) : 0);
                BinaryPrimitives.WriteInt16LittleEndian(sound.AsSpan((i * channels + c) * 2), (short)(value * 32767));
            }
        }
        using (var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite))
        using (var encoder = new SongEncoder(format, file, samples, rate, channels))
        {
            encoder.Write(sound, sound.Length);
            encoder.Finish();
        }
        using var tagged = TagLib.File.Create(path);
        TagWriter.Apply(tagged, new Dictionary<string, string?> { [SongFields.Title] = "Caldonia", [SongFields.Artist] = "Louis Jordan" });
        tagged.Save();
        return path;
    }

    private byte[] Cut(byte[] mp3, Recording song, int start, int end, int fadeIn = 0, int fadeOut = 0) => Mp3Cut.Make(mp3, song, start, end, fadeIn, fadeOut, Play);

    private Recording Play(byte[] mp3)
    {
        string path = Path.Combine(_folder, "played.bin");
        File.WriteAllBytes(path, mp3);
        return SongReader.Read(path, Token);
    }

    // ───────────── The cut ─────────────

    [Theory]
    [InlineData(false, 44100, 2)]
    [InlineData(true, 44100, 2)]
    [InlineData(true, 48000, 1)]
    [InlineData(true, 22050, 2)]
    [InlineData(true, 11025, 1)]
    public void What_is_kept_is_the_same_to_the_sample(bool v0, int rate, int channels)
    {
        string path = Song(format: v0 ? RipFormat.Mp3V0 : RipFormat.Mp3320, rate: rate, channels: channels);
        byte[] mp3 = File.ReadAllBytes(path);
        var song = SongReader.Read(path, Token);
        Assert.Equal((rate, channels), (song.Rate, song.Channels.Length));
        foreach (var (start, end) in new[] { (0, 7 * rate + 123), (3 * rate + 77, song.Samples), (3 * rate + 77, 8 * rate + 5), (rate / 100, 8 * rate) })
        {
            byte[] made = Cut(mp3, song, start, end);
            var kept = Play(made);
            Assert.Equal((end - start, rate), (kept.Samples, kept.Rate));
            Assert.True(made.Length < mp3.Length * ((end - start) / (double)song.Samples + 0.08), $"{made.Length} of {mp3.Length}");
            int from = start > 0 ? 3000 : 0, to = end < song.Samples ? kept.Samples - 3000 : kept.Samples;   // a cut end fades for a moment
            for (int c = 0; c < channels; c++)
                Assert.True(song.Channels[c].AsSpan(start + from, to - from).SequenceEqual(kept.Channels[c].AsSpan(from, to - from)));
            // Cut again, it's still the same: nothing is lost each time.
            var again = Play(Cut(made, kept, rate, kept.Samples - rate));
            Assert.True(song.Channels[0].AsSpan(start + rate + 3000, again.Samples - 6000).SequenceEqual(again.Channels[0].AsSpan(3000, again.Samples - 6000)));
        }
    }

    [Fact]
    public void A_fade_turns_the_frames_down_and_a_cut_end_doesnt_click()
    {
        string path = Song();
        byte[] mp3 = File.ReadAllBytes(path);
        var song = SongReader.Read(path, Token);
        int rate = song.Rate;
        var faded = Play(Cut(mp3, song, 2 * rate, 10 * rate, rate, 3 * rate));
        double Loud(Recording sound, double at, double length = 0.1)
        {
            var part = sound.Channels[0].AsSpan((int)(at * rate), (int)(length * rate));
            double sum = 0;
            foreach (float s in part)
                sum += s * s;
            return Math.Sqrt(sum / part.Length);
        }
        // As the FLAC copy fades, within a step or so.
        foreach (double at in (double[])[0.3, 0.5, 0.7, 5.5, 6, 6.5, 7])
            Assert.InRange(Loud(faded, at) / Loud(song, 2 + at) / SongFade.At(at + 0.05, 8, 1, 3), 0.8, 1.25);
        Assert.True(Loud(faded, 7.95, 0.04) < 0.002 && Loud(faded, 0, 0.02) < 0.01);
        Assert.Equal(song.Channels[0][(5 * rate)..(6 * rate)], faded.Channels[0][(3 * rate)..(4 * rate)]);

        var cut = Play(Cut(mp3, song, 2 * rate, 10 * rate));
        Assert.True(Math.Abs(cut.Channels[0][0]) < 0.02 && Math.Abs(cut.Channels[0][^1]) < 0.02, $"{cut.Channels[0][0]} {cut.Channels[0][^1]}");
    }

    [Fact]
    public void A_damaged_part_is_never_kept_but_what_a_ripper_left_at_the_end_is_let_go()
    {
        string path = Song();
        byte[] mp3 = File.ReadAllBytes(path);
        var song = SongReader.Read(path, Token);
        int rate = song.Rate;
        byte[] junk = [.. mp3, .. new byte[700], .. Encoding.ASCII.GetBytes("MLLT and other leftovers"), .. new byte[3000], .. "TAG"u8, .. new byte[125]];
        byte[] cleaned = Cut(junk, song, 0, 6 * rate);
        Assert.Equal(6 * rate, Play(cleaned).Samples);
        Assert.True(cleaned.AsSpan(cleaned.Length - 128).StartsWith("TAG"u8));

        byte[] damaged = [.. mp3];
        damaged.AsSpan(mp3.Length * 3 / 4, 3000).Clear();
        var sound = Play(damaged);
        Assert.Equal(5 * rate, Play(Cut(damaged, sound, 0, 5 * rate)).Samples);   // before it: as good as ever
        Assert.Throws<SongReadException>(() => Cut(damaged, sound, rate, sound.Samples));
        Assert.Equal("it isn't an MP3 GZCrate knows how to cut", Mp3Cut.WhyNot(new byte[5000]));
    }

    [Fact]
    public void Tags_stay_byte_for_byte_but_for_the_ones_that_told_its_old_length()
    {
        string path = Song();
        using (var file = TagLib.File.Create(path))
        {
            var id3 = (TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2, true);
            id3.SetTextFrame("TLEN", "12000");
            id3.SetTextFrame("TCMP", "1");
            id3.AddFrame(new TagLib.Id3v2.CommentsFrame("iTunSMPB", "eng") { Text = " 00000000 00000210 00000A2C 000000000021C2C4" });
            id3.AddFrame(new TagLib.Id3v2.CommentsFrame("", "eng") { Text = "Great for Lindy" });
            id3.AddFrame(new TagLib.Id3v2.PopularimeterFrame("GZ") { Rating = 255, PlayCount = 7 });
            file.Save();
        }
        byte[] mp3 = File.ReadAllBytes(path);
        var song = SongReader.Read(path, Token);
        byte[] made = Cut(mp3, song, song.Rate, 6 * song.Rate);
        File.WriteAllBytes(path, made);
        using var cut = TagLib.File.Create(path);
        var tag = (TagLib.Id3v2.Tag)cut.GetTag(TagLib.TagTypes.Id3v2);
        Assert.Equal(("Caldonia", "Louis Jordan", "Great for Lindy"), (tag.Title, tag.FirstPerformer, tag.Comment));
        Assert.Equal(7ul, tag.GetFrames<TagLib.Id3v2.PopularimeterFrame>().Single().PlayCount);
        Assert.Empty(tag.GetFrames("TLEN"));
        Assert.Single(tag.GetFrames("TCMP"));
        Assert.DoesNotContain("iTunSMPB", Encoding.Latin1.GetString(made).Replace("\0", ""));
        Assert.InRange(cut.Properties.Duration.TotalSeconds, 4.95, 5.1);   // as other players read it from its header

        // Nothing of the kind in them: not a byte changes.
        byte[] plain = [.. "ID3"u8, 3, 0, 0, 0, 0, 0, 30, .. "TIT2"u8, 0, 0, 0, 9, 0, 0, 0, .. "Caldonia"u8, .. new byte[11]];
        Assert.Equal(plain, Mp3Cut.WithoutTimes([.. plain]));
    }

    // ───────────── The job ─────────────

    private static TrimOrder Order(string path, double from, double to, int frames) => new(path, new SongTrim((int)(from * Second), (int)(to * Second), 0, 0, frames), OverSong: true);

    [Fact]
    public void Cues_move_the_rest_stays_and_Undo_puts_back_every_byte()
    {
        string path = Song();
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        byte[] before = File.ReadAllBytes(path);
        int frames = SoundPicture.FramesOf(SongReader.Read(path, Token));
        SongCue[] cues = [new(1, S(1)), new(2, S(5)), new(3, S(11))];
        _database.SetCues(path, cues);
        _database.SetJumps(path, [new(S(4), S(6))]);
        _database.SetTrim(path, new ManualTrim(S(2), S(10), FadeOut: true));
        _database.SetRating([path], Rating.Loved);
        _database.AddLabel([path], "Lindy");
        long list = _database.CreatePlaylist("Friday").Id;
        _database.AddToPlaylist(list, [path]);

        var job = CropJob.Run(_database, Order(path, 2, 10, frames), TestBin, Token);
        Assert.Null(job.Why);
        Assert.Equal([path], Directory.GetFiles(_music));
        Assert.Equal(8, SongReader.Read(path, Token).Length.TotalSeconds, 0.001);
        Assert.Equal(8, _database.FindTrack(path)!.Duration.TotalSeconds, 0.1);
        Assert.Equal([new SongCue(2, S(3))], _database.GetCues(path));
        Assert.Equal([new SongJump(S(2), S(4))], _database.GetJumps(path));
        Assert.True(_database.GetTrim(path).IsEmpty);
        Assert.Equal((Rating.Loved, "Lindy"), (_database.FindTrack(path)!.Rating, Assert.Single(_database.GetLabels(path))));
        Assert.Equal(path, Assert.Single(_database.GetPlaylistEntries(list)).Path);

        Assert.Null(job.Undo());
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal([path], Directory.GetFiles(_music));
        Assert.Equal(cues, _database.GetCues(path));
        Assert.Equal([new SongJump(S(4), S(6))], _database.GetJumps(path));
        Assert.Equal(new ManualTrim(S(2), S(10), FadeOut: true), _database.GetTrim(path));
        Assert.Equal(12, _database.FindTrack(path)!.Duration.TotalSeconds, 0.1);
        Assert.Equal(path, Assert.Single(_database.GetPlaylistEntries(list)).Path);
    }

    [Fact]
    public void When_it_cant_be_done_the_song_is_as_it_was()
    {
        string path = Song();
        byte[] before = File.ReadAllBytes(path);
        int frames = SoundPicture.FramesOf(SongReader.Read(path, Token));
        void Unchanged(CropJob job, string why)
        {
            Assert.Equal((why, false), (job.Why, job.Done));
            Assert.Equal(before, File.ReadAllBytes(path));
            Assert.Equal([path], Directory.GetFiles(_music));
        }
        Unchanged(CropJob.Run(_database, Order(path, 2, 10, frames), TestBin, Token, () => false), "GZJam opened first");
        Unchanged(CropJob.Run(_database, Order(path, 2, 10, frames + 9), TestBin, Token), "the file changed since it was opened");
        using (var stop = new CancellationTokenSource())
        {
            stop.Cancel();
            Unchanged(CropJob.Run(_database, Order(path, 2, 10, frames), TestBin, stop.Token), "it was stopped");
        }
        var stuck = TestBin with { Put = _ => throw new IOException("in use") };
        Unchanged(CropJob.Run(_database, Order(path, 2, 10, frames), stuck, Token), "it's in use, or can't be replaced (in use)");

        Assert.Null(CropJob.WhyNot(path, TestBin));
        _hasBin = false;
        Assert.StartsWith($"There's no {RecycleBin.Name} for its drive", CropJob.WhyNot(path, TestBin));
        _hasBin = true;

        // Changed since, or gone from the bin: Undo leaves what's there.
        var job = CropJob.Run(_database, Order(path, 2, 10, frames), TestBin, Token);
        byte[] cropped = File.ReadAllBytes(path);
        Directory.Move(Path.Combine(_folder, "trash"), Path.Combine(_folder, "emptied"));
        Assert.NotNull(job.Undo());
        Assert.Equal(cropped, File.ReadAllBytes(path));
        Directory.Move(Path.Combine(_folder, "emptied"), Path.Combine(_folder, "trash"));
        File.AppendAllText(path, "x");
        Assert.Equal("it changed since", job.Undo());
    }

    // ───────────── The window ─────────────

    [AvaloniaFact]
    public async Task The_main_window_crops_the_MP3_and_Undo_brings_it_back()
    {
        string path = Song("Jump/01 Caldonia.mp3");
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        _database.SetCues(path, [new(1, S(5))]);
        _database.SetRating([path], Rating.Loved);
        byte[] before = File.ReadAllBytes(path);
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => false) { NewPlayer = () => new CleanTests.QuietPlayer(), NewSongPlayer = () => new QuietSongs(), Bin = TestBin };
        window.Show();
        await window.AlbumsLoaded;
        window.Open(window.AllAlbums[0]);
        window.SongGrid.SelectAll();
        await window.ListenAsync(window.Songs[0]);
        bool copy = false;
        string? saves = null, cues = null;
        window.ShowTrim = async trim =>
        {
            await trim.Loaded;
            Assert.True(trim.OverPart.IsVisible);
            trim.SaveOver(!copy);
            trim.MoveEdge(new SongEdge(0, IsEnd: false), 2 * Second);
            (saves, cues) = (trim.SavesText.Text, trim.CuesText.Text);
            Assert.Equal(copy, trim.MoveCheck.IsVisible);   // cropped itself, it keeps its heart
            trim.Save();
            return trim.Result;
        };
        await window.TrimAsync();
        Assert.Equal($"Saved over the MP3, with no loss of quality. The MP3 as it was goes to the {RecycleBin.Name}, and Undo brings it back.", saves);
        Assert.Equal("Its cue stays at the same place in the music.", cues);
        Assert.StartsWith("Cropped “01 Caldonia.mp3”: it's 0:10.0 now.", window.StatusText.Text);
        Assert.Equal([new SongCue(1, S(3))], _database.GetCues(path));
        Assert.Equal([new SongCue(1, S(3))], window.Cues);   // in the player too
        Assert.Single(window.Songs);

        await window.UndoAsync();
        Assert.Equal("Put back “01 Caldonia.mp3” as it was.", window.StatusText.Text);
        Assert.Equal([new SongCue(1, S(5))], window.Cues);
        Assert.Equal(before, File.ReadAllBytes(path));

        copy = true;
        await window.TrimAsync();
        Assert.StartsWith("Saved as a new FLAC beside the song.", saves);
        Assert.Equal("Saved “01 Caldonia (trimmed).flac” beside the song.", window.StatusText.Text);
        Assert.Equal(before, File.ReadAllBytes(path));

        // Changes not saved would be lost when its file is read again: only a copy, then.
        window.SongGrid.SelectedItem = null;
        window.SongGrid.SelectedItem = window.Songs.Single(s => s.Path == path);
        window.UpdateLayout();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.Fields.Single(f => f.Field == SongFields.Genre).Text = "Jump blues";
        window.ShowTrim = async trim =>
        {
            await trim.Loaded;
            trim.SaveOver(true);
            saves = trim.SavesText.Text;
            Assert.False(trim.OverKey.IsEnabled);
            return null;
        };
        await window.TrimAsync();
        Assert.StartsWith("Save or revert this song's changes to crop the MP3 itself. Saved as a new FLAC", saves);
        window.Revert();
        window.Close();
    }

    [AvaloniaFact]
    public async Task Everything_fits_small_and_in_both_themes()
    {
        string path = Song("Moanin' Low, Live at the Camp Hollywood National Jitterbug Championships.mp3");
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        foreach (var theme in new[] { Avalonia.Styling.ThemeVariant.Light, Avalonia.Styling.ThemeVariant.Dark })
        {
            var window = new TrimWindow(new SongRow(_database.FindTrack(path)!), [new(1, S(1)), new(2, S(5))], new ManualTrim(S(2), S(10)),
                new SongMarks(Rating.Loved, default, ["Lindy"]), new CleanTests.QuietPlayer(), () => false, () => null) { RequestedThemeVariant = theme };
            window.Show();
            await window.Loaded;
            void Shoot(string name)
            {
                window.UpdateLayout();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                using var frame = window.CaptureRenderedFrame();
                frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName, $"crop-{name}-{theme}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                foreach (var part in new Avalonia.Controls.Control[] { window.SaveButton, window.CancelButton, window.ResetButton, window.EndLater, window.FadeOutBox, window.CopyKey, window.EndKey })
                {
                    var at = Avalonia.VisualExtensions.TranslatePoint(part, default, window)!.Value;
                    Assert.True(at.X >= 0 && at.X + part.Bounds.Width <= window.Bounds.Width && at.Y + part.Bounds.Height <= window.Bounds.Height, $"{part.Name} at {at}, {part.Bounds.Size} in {window.Bounds.Size}");
                }
            }
            window.SaveOver(true);
            Shoot("over");
            window.LookAt(new SongEdge(0, IsEnd: true));
            Shoot("end");
            window.SaveOver(false);
            Shoot("copy");
            (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
            Shoot("small-copy");
            if (theme == Avalonia.Styling.ThemeVariant.Dark)
            {
                TouchSizes.Apply(window.Resources);
                (window.Width, window.Height) = (860, 620);
                Shoot("touch");
            }
            window.SaveOver(true);
            window.Close();
        }
    }
}
