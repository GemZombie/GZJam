using GZJam.Testing;

namespace GZJam.Library.Tests;

/// <summary>
/// One kind of tag in every MP3 (GZCrate, #76): one ID3v2 version, the old ID3v1 and APE tags
/// taken off with what's only in them kept, the music never touched, and the old tags put back.
/// </summary>
public sealed class Mp3TagKindsTests : IDisposable
{
    private readonly TempLibrary _lib = new();

    public void Dispose() => _lib.Dispose();

    private static readonly string[] Shown =
    [
        SongFields.Title, SongFields.Artist, SongFields.Album, SongFields.AlbumArtist, SongFields.Year,
        SongFields.Track, SongFields.Genre, SongFields.Comment, SongFields.Grouping,
    ];

    /// <summary>An MP3 with only the tags given: no ID3v1 unless asked, as Mp3tag might leave one.</summary>
    private string Mp3(string name, Action<TagLib.File>? tag = null)
    {
        string path = _lib.AddMp3(name);
        if (tag is null)
            return path;
        using var file = TagLib.File.Create(path);
        file.RemoveTags(TagLib.TagTypes.Id3v1);
        tag(file);
        file.Save();
        return path;
    }

    private static TagLib.Id3v2.Tag Id3(TagLib.File file, byte version)
    {
        var id3 = (TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2, create: true);
        id3.Version = version;
        return id3;
    }

    private static TagLib.TagTypes OnDisk(string path)
    {
        using var file = TagLib.File.Create(path);
        return file.TagTypesOnDisk;
    }

    private static byte[] Music(string path)
    {
        using var file = TagLib.File.Create(path);
        return File.ReadAllBytes(path)[(int)file.InvariantStartPosition..(int)file.InvariantEndPosition];
    }

    private static Dictionary<string, string?> Read(string path) =>
        new(TagWriter.ReadFields(path, Shown)!, StringComparer.Ordinal);

    /// <summary>The worst case from years of different apps: ID3v2.4 with an iTunes grouping, ID3v1, and APE from MP3Gain and foobar2000.</summary>
    private string Mixed() => Mp3("Mixed.mp3", file =>
    {
        var id3 = Id3(file, 4);
        id3.Title = "Caldonia";
        id3.Performers = ["Louis Jordan"];
        id3.Year = 1945;
        id3.AddFrame(TagWriter.TextFrame(id3, "GRP1", "Jump ✓"));
        var v1 = file.GetTag(TagLib.TagTypes.Id3v1, create: true);
        v1.Title = "Caldonia";
        v1.Comment = "From the 78";
        var ape = (TagLib.Ape.Tag)file.GetTag(TagLib.TagTypes.Ape, create: true);
        ape.Album = "Let the Good Times Roll";
        ape.SetValue("REPLAYGAIN_TRACK_GAIN", "-3.20 dB");
        ape.SetValue("Mood", "Happy");
    });

    [Fact]
    public void Old_tags_are_taken_off_with_what_is_only_in_them_kept_and_the_music_untouched()
    {
        string path = Mixed();
        var before = Read(path);
        byte[] music = Music(path);
        Assert.Equal(TagLib.TagTypes.Id3v2 | TagLib.TagTypes.Id3v1 | TagLib.TagTypes.Ape, OnDisk(path));

        var step = Mp3TagKinds.Plan(path, 3, takeOffOld: true);
        Assert.Equal(TagKindOutcome.Changes, step.Outcome);
        Assert.Equal("ID3v2.4 + ID3v1 + APE", step.Now);
        Assert.Equal("ID3v2.3, with the album, comment and 2 other tags from APE", step.WillBe);   // TagLib# put ID3v1's comment in the APE tag too
        Assert.Equal(TagLib.TagTypes.Id3v2 | TagLib.TagTypes.Id3v1 | TagLib.TagTypes.Ape, OnDisk(path));   // a plan writes nothing

        var (backup, why) = Mp3TagKinds.Make(path, 3, takeOffOld: true);
        Assert.Null(why);
        Assert.NotNull(backup);

        Assert.Equal(TagLib.TagTypes.Id3v2, OnDisk(path));
        using (var file = TagLib.File.Create(path))
        {
            var id3 = (TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2);
            Assert.Equal(3, id3.Version);
            Assert.Equal("-3.20 dB", TagLib.Id3v2.UserTextInformationFrame.Get(id3, "REPLAYGAIN_TRACK_GAIN", false)?.Text.Single());
            Assert.Equal("Happy", TagLib.Id3v2.UserTextInformationFrame.Get(id3, "Mood", false)?.Text.Single());
            var grp1 = Assert.IsType<TagLib.Id3v2.UnknownFrame>(Assert.Single(id3.GetFrames("GRP1")));
            Assert.Equal(1, grp1.Data[0]);   // UTF-16, as ID3v2.3 allows
        }
        Assert.Equal(before, Read(path));   // every app sees what GZJam showed
        Assert.Equal("Let the Good Times Roll", Read(path)[SongFields.Album]);
        Assert.Equal("Jump ✓", Read(path)[SongFields.Grouping]);
        Assert.Equal(music, Music(path));
        Assert.Equal(TagKindOutcome.AlreadyRight, Mp3TagKinds.Plan(path, 3, takeOffOld: true).Outcome);
        Assert.Empty(Directory.GetFiles(_lib.MusicPath, "*.gzcrate*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Restore_puts_the_file_back_as_it_was_byte_for_byte()
    {
        string path = Mixed();
        byte[] original = File.ReadAllBytes(path);

        var (backup, _) = Mp3TagKinds.Make(path, 3, takeOffOld: true);
        Assert.NotEqual(original, File.ReadAllBytes(path));

        Assert.Null(Mp3TagKinds.Restore(backup!));
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public void Restore_leaves_a_file_that_changed_since()
    {
        string path = Mixed();
        var (backup, _) = Mp3TagKinds.Make(path, 3, takeOffOld: true);
        Assert.Null(TagWriter.Write(path, new Dictionary<string, string?> { [SongFields.Title] = "Caldonia Boogie" }));
        byte[] edited = File.ReadAllBytes(path);

        Assert.Equal("it changed since", Mp3TagKinds.Restore(backup!));
        Assert.Equal(edited, File.ReadAllBytes(path));
    }

    [Fact]
    public void Without_taking_off_old_tags_only_the_version_changes()
    {
        string path = Mixed();
        string plain = Mp3("Plain.mp3", file => Id3(file, 4).Title = "Choo Choo Ch'Boogie");

        var step = Mp3TagKinds.Plan(path, 3, takeOffOld: false);
        Assert.Equal("ID3v2.3 + ID3v1 + APE", step.WillBe);
        Assert.Null(Mp3TagKinds.Make(path, 3, takeOffOld: false).Why);
        Assert.Null(Mp3TagKinds.Make(plain, 3, takeOffOld: false).Why);

        Assert.Equal(TagLib.TagTypes.Id3v2 | TagLib.TagTypes.Id3v1 | TagLib.TagTypes.Ape, OnDisk(path));
        Assert.Equal(TagLib.TagTypes.Id3v2, OnDisk(plain));   // no ID3v1 added by TagLib#
        Assert.Equal("Choo Choo Ch'Boogie", Read(plain)[SongFields.Title]);
    }

    [Fact]
    public void An_MP3_with_only_ID3v1_gets_an_ID3v2_tag_with_its_values()
    {
        string path = _lib.AddMp3("Old.mp3");
        using (var file = TagLib.File.Create(path))
        {
            file.RemoveTags(TagLib.TagTypes.Id3v2);
            var v1 = file.GetTag(TagLib.TagTypes.Id3v1, create: true);
            v1.Title = "Flying Home";
            v1.Performers = ["Lionel Hampton"];
            v1.Year = 1942;
            file.Save();
        }
        Assert.Equal(TagLib.TagTypes.Id3v1, OnDisk(path));

        Assert.Equal("ID3v2.3, with the title, artist and year from ID3v1", Mp3TagKinds.Plan(path, 3, takeOffOld: true).WillBe);
        Assert.Equal(TagKindOutcome.Stays, Mp3TagKinds.Plan(path, 3, takeOffOld: false).Outcome);
        Assert.Null(Mp3TagKinds.Make(path, 3, takeOffOld: true).Why);

        Assert.Equal(TagLib.TagTypes.Id3v2, OnDisk(path));
        Assert.Equal("Flying Home", Read(path)[SongFields.Title]);
        Assert.Equal("1942", Read(path)[SongFields.Year]);
    }

    [Fact]
    public void Other_files_stay_as_they_are()
    {
        string right = Mp3("Right.mp3", file => Id3(file, 3).Title = "Air Mail Special");
        string bare = _lib.AddMp3("Bare.mp3");
        string flac = Path.Combine(_lib.MusicPath, "tone.flac");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Formats", "tone.flac"), flac);

        Assert.Equal(new TagKindStep(right, TagKindOutcome.AlreadyRight, "ID3v2.3", "Already right"), Mp3TagKinds.Plan(right, 3, true));
        Assert.Equal(TagKindOutcome.Changes, Mp3TagKinds.Plan(right, 4, true).Outcome);
        Assert.Equal("Stays: no tags", Mp3TagKinds.Plan(bare, 3, true).WillBe);
        var other = Mp3TagKinds.Plan(flac, 3, true);
        Assert.Equal((TagKindOutcome.Stays, "Stays: not an MP3"), (other.Outcome, other.WillBe));
        Assert.Equal((null, null), Mp3TagKinds.Make(flac, 3, true));
    }

    [Fact]
    public void A_read_only_file_says_so_and_is_left_as_it_was()
    {
        string path = Mixed();
        byte[] before = File.ReadAllBytes(path);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UnixFileMode.UserRead);

            Assert.Equal("the file is read-only", Mp3TagKinds.Make(path, 3, takeOffOld: true).Why);
            Assert.Equal(before, File.ReadAllBytes(path));
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Fact]
    public void Writing_tags_never_adds_an_ID3v1_tag_but_keeps_one_up_to_date()
    {
        string without = Mp3("Without.mp3", file => Id3(file, 3).Title = "Jumpin' at the Woodside");
        string with = _lib.AddMp3("With.mp3", new TestMp3.Tags(Title: "Lester Leaps In"));
        Assert.True(OnDisk(with).HasFlag(TagLib.TagTypes.Id3v1));

        Assert.Null(TagWriter.Write(without, new Dictionary<string, string?> { [SongFields.Year] = "1938" }));
        Assert.Null(TagWriter.Write(with, new Dictionary<string, string?> { [SongFields.Title] = "Lester Leaps Again" }));

        Assert.Equal(TagLib.TagTypes.Id3v2, OnDisk(without));
        using var file = TagLib.File.Create(with);
        Assert.Equal("Lester Leaps Again", file.GetTag(TagLib.TagTypes.Id3v1).Title);
    }
}
