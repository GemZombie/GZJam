using GZJam.Testing;

namespace GZJam.Library.Tests;

/// <summary>
/// Pictures inside songs (GZCrate's Covers, #76), in every kind of file GZJam plays that holds
/// tags: a cover put in, read back as GZJam finds it, swapped for a smaller one, the music never
/// touched, and the file put back byte for byte.
/// </summary>
public sealed class SongCoversTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzjam-covers-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static readonly byte[] Big = [0xFF, 0xD8, 0xFF, 0xE0, .. new byte[40_000], 0xFF, 0xD9];   // in one Ogg page
    private static readonly byte[] Small = [0xFF, 0xD8, 0xFF, 0xE0, .. new byte[100], 0xFF, 0xD9];

    public static TheoryData<string> Samples() =>
        new(Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Formats")).Select(Path.GetFileName).OfType<string>());

    private string Copy(string sample)
    {
        string path = Path.Combine(_folder, sample);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Formats", sample), path);
        return path;
    }

    private static IReadOnlyList<int> Sizes(string path)
    {
        using var file = TagLib.File.Create(path);
        return SongCovers.Pictures(file).Select(p => p.Data.Count).ToList();
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void A_cover_goes_in_gets_smaller_and_comes_out_again_without_touching_the_music(string sample)
    {
        string path = Copy(sample);
        byte[] before = File.ReadAllBytes(path);
        TagLib.TagTypes kinds;
        using (var file = TagLib.File.Create(path))
            kinds = file.TagTypesOnDisk;

        var (put, why) = SafeTagWrite.Make(path, file =>
        {
            SongCovers.Put(file, Big);
            return true;
        });
        Assert.Null(why);
        Assert.NotNull(put);
        Assert.Equal([Big.Length], Sizes(path));
        Assert.Equal(Big, AlbumArtFinder.Embedded(path));   // GZJam shows it
        using (var file = TagLib.File.Create(path))
            Assert.False(file.TagTypesOnDisk.HasFlag(TagLib.TagTypes.Id3v1) && !kinds.HasFlag(TagLib.TagTypes.Id3v1));   // no old ID3v1 tag added

        byte[] withCover = File.ReadAllBytes(path);
        var (swapped, _) = SafeTagWrite.Make(path, file => SongCovers.Swap(file, _ => Small));
        Assert.NotNull(swapped);
        Assert.Equal([Small.Length], Sizes(path));
        // The file is smaller too, but M4A and WMA files keep the room (SongCovers.KeepsItsSize).
        Assert.Equal(!SongCovers.KeepsItsSize(path), new FileInfo(path).Length < withCover.Length - 30_000);
        Assert.Equal((null, null), SafeTagWrite.Make(path, file => SongCovers.Swap(file, _ => null)));   // nothing to change
        Assert.Null(SafeTagWrite.Restore(swapped));
        Assert.Equal(withCover, File.ReadAllBytes(path));

        // The first change can't be put back over one after it, but can once that one is undone:
        // the file and its date are as the first change left them (a recipe's Undo, #76).
        var (later, _) = SafeTagWrite.Make(path, file => SongCovers.Swap(file, _ => Small));
        Assert.NotNull(later);
        Assert.Equal("it changed since", SafeTagWrite.Restore(put));
        Assert.Null(SafeTagWrite.Restore(later));
        Assert.Null(SafeTagWrite.Restore(put));
        Assert.Equal(before, File.ReadAllBytes(path));

        // A file with nothing after the change is put back as it was, byte for byte.
        string other = Path.Combine(_folder, "again-" + sample);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Formats", sample), other);
        var (once, _) = SafeTagWrite.Make(other, file =>
        {
            SongCovers.Put(file, Big);
            return true;
        });
        Assert.Null(SafeTagWrite.Restore(once!));
        Assert.Equal(before, File.ReadAllBytes(other));
        Assert.Empty(Directory.GetFiles(_folder, "*.gzcrate*"));
    }

    /// <summary>
    /// An MP3's other tags stay as they are when its cover changes (#581), each there once. The
    /// ID3v1 tag, if it has one, cuts text at 30 characters: none of that comes into the main tag.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Changing_a_cover_never_doubles_or_cuts_the_other_tags(bool oldTag, bool smaller)
    {
        const string Album = "Lindy Focus - The Music of Earl Hines and his Orchestra";
        string path = Path.Combine(_folder, "song.mp3");
        TestMp3.Write(path, new(Title: "Second Balcony Jump", Artist: "Earl Hines"));
        using (var file = TagLib.File.Create(path))
        {
            if (!oldTag)
                file.RemoveTags(TagLib.TagTypes.Id3v1);
            file.Tag.Album = Album;
            file.Tag.Comment = "From the dance";
            SongCovers.Put(file, Big);
            file.Save();
        }
        using (var file = TagLib.File.Create(path))
            Assert.Equal(oldTag, file.TagTypesOnDisk.HasFlag(TagLib.TagTypes.Id3v1));
        var before = Frames(path);
        Assert.Contains("TALB " + Album, before);

        var (saved, _) = SafeTagWrite.Make(path, file => smaller ? SongCovers.Swap(file, _ => Small) : SongCovers.SetFront(file, Small));
        Assert.NotNull(saved);
        Assert.Equal([Small.Length], Sizes(path));
        Assert.Equal(before, Frames(path));
        Assert.Equal(Album, TagReader.Read(1, _folder, new FileInfo(path)).Album);
    }

    private static List<string> Frames(string path)
    {
        using var file = TagLib.File.Create(path);
        return ((TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2)).GetFrames().Where(f => f is not TagLib.Id3v2.AttachmentFrame)
            .Select(f => $"{f.FrameId} {f}").Order(StringComparer.Ordinal).ToList();
    }

    [Fact]
    public void A_cover_put_in_replaces_the_ones_in_other_tags_too()
    {
        string path = Copy("tone.mp3");
        using (var file = TagLib.File.Create(path))
        {
            file.GetTag(TagLib.TagTypes.Ape, create: true).Pictures = [new TagLib.Picture(new TagLib.ByteVector(Small)) { MimeType = "image/jpeg" }];
            file.Save();
        }

        SafeTagWrite.Make(path, file =>
        {
            SongCovers.Put(file, Big);
            return true;
        });

        using var reread = TagLib.File.Create(path);
        Assert.Equal(Big.Length, Assert.Single(reread.GetTag(TagLib.TagTypes.Id3v2).Pictures).Data.Count);
        Assert.Equal(Big.Length, Assert.Single(reread.GetTag(TagLib.TagTypes.Ape).Pictures).Data.Count);
    }

    [Theory]
    [InlineData(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 1 }, "image/png")]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF }, "image/jpeg")]
    [InlineData(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8' }, "image/gif")]
    public void A_pictures_type_comes_from_its_first_bytes(byte[] data, string type) =>
        Assert.Equal(type, SongCovers.MimeType(data));
}
