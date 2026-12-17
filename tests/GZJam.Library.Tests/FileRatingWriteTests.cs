namespace GZJam.Library.Tests;

/// <summary>
/// Hearts written into the files as stars (GZCrate, #76): each kind of file that keeps a rating
/// takes 1-5 stars where the players that read it look, a rating already there is changed in its
/// own place and scale, and the music isn't touched.
/// </summary>
public sealed class FileRatingWriteTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzjam-ratings-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Copy(string sample)
    {
        string path = Path.Combine(_folder, sample);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Formats", sample), path, overwrite: true);
        return path;
    }

    [Theory]
    [InlineData("tone.mp3")]
    [InlineData("tone.flac")]
    [InlineData("tone.opus")]
    [InlineData("tone.wma")]
    public void Each_kind_of_file_takes_every_number_of_stars_and_keeps_its_music(string sample)
    {
        string path = Copy(sample);
        Assert.True(FileRatings.CanHold(path));
        Assert.Null(FileRatings.Read(path));
        foreach (int stars in new[] { 5, 1, 2, 3, 4 })
        {
            var (backup, why) = SafeTagWrite.Make(path, file =>
            {
                FileRatings.Write(file, stars);
                return true;
            });
            Assert.Null(why);
            Assert.NotNull(backup);
            Assert.Equal(stars, FileRatings.Read(path));
        }
    }

    [Fact]
    public void M4a_files_keep_no_rating()
    {
        Assert.False(FileRatings.CanHold("song.m4a"));
        Assert.False(FileRatings.CanHold("song.aac"));
        Assert.True(FileRatings.CanHold("song.WAV"));
    }

    [Fact]
    public void A_new_MP3_rating_is_written_as_Windows_Media_Player_does()
    {
        string path = Copy("tone.mp3");
        using (var file = TagLib.File.Create(path))
        {
            FileRatings.Write(file, 5);
            file.Save();
        }
        using (var file = TagLib.File.Create(path))
        {
            var popm = Assert.Single(((TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2)).GetFrames<TagLib.Id3v2.PopularimeterFrame>());
            Assert.Equal("Windows Media Player 9 Series", popm.User);
            Assert.Equal(255, popm.Rating);
        }
    }

    [Fact]
    public void An_MP3_rating_already_there_changes_in_its_own_frames()
    {
        string path = Copy("tone.mp3");
        using (var file = TagLib.File.Create(path))
        {
            var id3 = (TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2, create: true);
            var popm = TagLib.Id3v2.PopularimeterFrame.Get(id3, "no@email", create: true);
            popm.Rating = 0;
            popm.PlayCount = 12;
            TagLib.Id3v2.UserTextInformationFrame.Get(id3, "FMPS_Rating", create: true).Text = ["0.6"];
            file.Save();
        }
        using (var file = TagLib.File.Create(path))
        {
            FileRatings.Write(file, 1);
            file.Save();
        }
        using (var file = TagLib.File.Create(path))
        {
            var id3 = (TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2);
            var popm = Assert.Single(id3.GetFrames<TagLib.Id3v2.PopularimeterFrame>());
            Assert.Equal(("no@email", (byte)1, 12UL), (popm.User, popm.Rating, popm.PlayCount));
            Assert.Equal(["0.2"], TagLib.Id3v2.UserTextInformationFrame.Get(id3, "FMPS_Rating", create: false)!.Text);
        }
    }

    [Fact]
    public void A_FLAC_rating_keeps_the_scale_it_was_written_in()
    {
        string path = Copy("tone.flac");
        using (var file = TagLib.File.Create(path))
        {
            ((TagLib.Ogg.XiphComment)file.GetTag(TagLib.TagTypes.Xiph, create: true)).SetField("RATING", "60");   // MediaMonkey's 0-100
            file.Save();
        }
        using (var file = TagLib.File.Create(path))
        {
            FileRatings.Write(file, 5);
            file.Save();
        }
        using (var file = TagLib.File.Create(path))
        {
            var xiph = (TagLib.Ogg.XiphComment)file.GetTag(TagLib.TagTypes.Xiph);
            Assert.Equal("100", xiph.GetFirstField("RATING"));
            Assert.Null(xiph.GetFirstField("FMPS_RATING"));
        }

        string fresh = Copy("tone.opus");
        using (var file = TagLib.File.Create(fresh))
        {
            FileRatings.Write(file, 4);
            file.Save();
        }
        using (var file = TagLib.File.Create(fresh))
        {
            var xiph = (TagLib.Ogg.XiphComment)file.GetTag(TagLib.TagTypes.Xiph);
            Assert.Equal(("4", "0.8"), (xiph.GetFirstField("RATING"), xiph.GetFirstField("FMPS_RATING")));
        }
    }

    [Theory]
    [InlineData("RATING", null, 4, "4")]
    [InlineData("RATING", "3", 5, "5")]
    [InlineData("RATING", "60", 2, "40")]
    [InlineData("RATING", "0.6", 1, "0.2")]
    [InlineData("RATING", "1.0", 4, "0.8")]
    [InlineData("FMPS_RATING", null, 5, "1.0")]
    [InlineData("FMPS_Rating", "0.4", 3, "0.6")]
    public void Ratings_as_text_are_written_in_the_scale_they_were_in(string field, string? old, int stars, string text)
    {
        Assert.Equal(text, FileRatings.RatingText(field, old, stars));
        Assert.Equal(stars, FileRatings.StarsFromText(field, text));
    }
}
