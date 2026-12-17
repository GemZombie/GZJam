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
