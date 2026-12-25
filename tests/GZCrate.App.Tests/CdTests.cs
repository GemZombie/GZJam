using System.Buffers.Binary;
using System.Text;
using System.Xml.Linq;

namespace GZCrate.App.Tests;

/// <summary>What's on a CD (#41): its MusicBrainz ID, its own names, and how a Mac shows it.</summary>
public sealed class CdTests
{
    private static CdContents Disc(int leadOut, params int[] offsets) =>   // as MusicBrainz counts, 150 before the first track
        CdContents.Of(offsets.Select((o, i) => (i + 1, o - 150, true)).ToList(), leadOut - 150);

    [Fact]
    public void A_disc_has_the_id_MusicBrainz_gives_it()
    {
        // MusicBrainz's own example (Disc_ID_Calculation), and a real disc BASSCD gave the same ID for.
        Assert.Equal("49HHV7Eb8UKF3aQiNmu1GR8vKTY-", Disc(95462, 150, 15363, 32314, 46592, 63414, 80489).DiscId);
        var real = Disc(278653, 150, 17068, 42217, 66859, 81128, 107912, 122664, 146523, 171433, 185971, 210133, 231964, 259210);
        Assert.Equal("KKyIehqpLPS2RoyJ8Psujt16VP0-", real.DiscId);
        Assert.StartsWith("1+13+278653+150+17068+", real.Toc);
        Assert.Equal(13, real.Songs.Count);
    }

    [Fact]
    public void An_enhanced_CDs_data_is_not_a_song_nor_the_gap_before_it()
    {
        var disc = CdContents.Of([(1, 0, true), (2, 20_000, true), (3, 60_000, false)], 90_000);
        Assert.Equal([1, 2], disc.Songs.Select(t => t.Number));
        Assert.Equal(60_000 - 11_400 - 20_000, disc.Songs[1].Frames);
        Assert.StartsWith("1+2+48750+", disc.Toc);

        // Data first (an old CD-ROM with music): its songs follow on, nothing taken off.
        disc = CdContents.Of([(1, 0, false), (2, 20_000, true)], 30_000);
        Assert.Equal([2], disc.Songs.Select(t => t.Number));
        Assert.Equal(10_000, disc.Songs[0].Frames);
    }

    [Fact]
    public void CD_Text_names_the_album_and_its_songs()
    {
        var text = CdText.Of(["TITLE0=Songs I Like", "TITLE2=Thou Swell", "PERFORMER0=Paul", "PERFORMER2=Ella = Louis", "UPC=1", "TITLE3= "])!;
        Assert.Equal("Songs I Like", text.Album);
        Assert.Equal("Paul", text.Artist);
        Assert.Equal("Thou Swell", Assert.Single(text.Titles).Value);
        Assert.Equal("Ella = Louis", text.Artists[2]);
        Assert.Null(CdText.Of(["UPC=1"]));
        Assert.Equal("Café", BassCdDrive.TextOf("Café"u8));
        Assert.Equal("Café", BassCdDrive.TextOf([0x43, 0x61, 0x66, 0xE9]));
    }

    // ───────────── A Mac ─────────────

    private const string Plist = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple Computer//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0"><dict>
          <key>Format 0x02 TOC Data</key><data>AAAA</data>
          <key>Sessions</key><array><dict>
            <key>First Track</key><integer>1</integer>
            <key>Last Track</key><integer>2</integer>
            <key>Leadout Block</key><integer>190</integer>
            <key>Session Number</key><integer>1</integer>
            <key>Track Array</key><array>
              <dict><key>Data</key><false/><key>Point</key><integer>1</integer><key>Start Block</key><integer>150</integer></dict>
              <dict><key>Data</key><false/><key>Point</key><integer>2</integer><key>Start Block</key><integer>170</integer></dict>
            </array>
          </dict></array>
        </dict></plist>
        """;

    private static byte[] Aiff(byte[] sound, bool swapped)
    {
        using var file = new MemoryStream();
        void Text(string t) => file.Write(Encoding.ASCII.GetBytes(t));
        void Int(int n) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, n); file.Write(b); }
        void Short(short n) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteInt16BigEndian(b, n); file.Write(b); }
        Text("FORM"); Int(0); Text(swapped ? "AIFC" : "AIFF");
        Text("COMM"); Int(swapped ? 24 : 18); Short(2); Int(sound.Length / 4); Short(16);
        file.Write([0x40, 0x0E, 0xAC, 0x44, 0, 0, 0, 0, 0, 0]);
        if (swapped) { Text("sowt"); Short(0); }
        Text("SSND"); Int(sound.Length + 8); Int(0); Int(0);
        var data = sound.ToArray();
        if (!swapped)
            for (int i = 0; i < data.Length; i += 2)
                (data[i], data[i + 1]) = (data[i + 1], data[i]);
        file.Write(data);
        return file.ToArray();
    }

    [Fact]
    public void A_Mac_shows_a_CD_as_a_disk_and_its_songs_read_the_same_in_either_byte_order()
    {
        string volumes = Directory.CreateTempSubdirectory("gzcrate-volumes-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(volumes, "Macintosh HD"));
            string volume = Directory.CreateDirectory(Path.Combine(volumes, "Audio CD")).FullName;
            File.WriteAllText(Path.Combine(volume, ".TOC.plist"), Plist);
            var one = FakeCd.SoundOf(new CdTrack(1, 0, 20, true));
            var two = FakeCd.SoundOf(new CdTrack(2, 20, 20, true));
            File.WriteAllBytes(Path.Combine(volume, "1 Audio Track.aiff"), Aiff(one, swapped: false));
            File.WriteAllBytes(Path.Combine(volume, "2 Caldonia.aiff"), Aiff(two, swapped: true));

            var drive = Assert.Single(new MacCdDrives(volumes).Find());
            var disc = drive.Read()!;
            Assert.Equal([(1, 0, 20), (2, 20, 20)], disc.Songs.Select(t => (t.Number, t.Start, t.Frames)));
            Assert.Equal("1+2+190+150+170", disc.Toc);
            Assert.Null(disc.Text!.Album);   // "Audio CD" is no name
            Assert.Equal((2, "Caldonia"), (Assert.Single(disc.Text.Titles).Key, disc.Text.Titles[2]));
            Assert.Equal(one, ReadAll(drive, disc.Songs[0]));
            Assert.Equal(two, ReadAll(drive, disc.Songs[1]));

            Assert.Throws<CdReadException>(() => drive.Open(new CdTrack(1, 0, 21, true)));   // the file is short of what the disc says
            Assert.Throws<CdReadException>(() => drive.Open(new CdTrack(3, 0, 1, true)));
        }
        finally
        {
            Directory.Delete(volumes, recursive: true);
        }
    }

    private static byte[] ReadAll(ICdDrive drive, CdTrack track)
    {
        using var reader = drive.Open(track);
        using var all = new MemoryStream();
        var buffer = new byte[CdTrack.BytesPerFrame * 7];
        for (int read; (read = reader.Read(buffer, TestContext.Current.CancellationToken)) > 0;)
            all.Write(buffer, 0, read);
        return all.ToArray();
    }

    [Fact]
    public void A_property_list_with_no_tracks_is_no_CD() =>
        Assert.Null(MacCdDrive.ContentsOf(XDocument.Parse("<plist><dict><key>Sessions</key><array/></dict></plist>")));

    /// <summary>
    /// BASSCD's table of contents, as frames (Windows) and as times (Linux, where its size has its
    /// bytes the other way round): the same tracks, up to the disc's end.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BASSCDs_table_of_contents_reads_the_same_as_frames_and_as_times(bool times)
    {
        (byte Number, byte Control, int Start)[] tracks = [(1, 0x10, 0), (2, 0x12, 16918), (3, 0x14, 300_000), (170, 0x10, 330_001)];
        var toc = new byte[BassCdDrive.TocBytes];
        toc[times ? 1 : 0] = (byte)(2 + tracks.Length * 8);
        (toc[2], toc[3]) = (1, 3);
        for (int i = 0; i < tracks.Length; i++)
        {
            var entry = toc.AsSpan(4 + i * 8, 8);
            (entry[1], entry[2]) = (tracks[i].Control, tracks[i].Number);
            int start = tracks[i].Start, time = start + 150;
            if (times)
                (entry[4], entry[5], entry[6], entry[7]) = ((byte)(time / 270_000), (byte)(time / 4500 % 60), (byte)(time / 75 % 60), (byte)(time % 75));
            else
                BitConverter.TryWriteBytes(entry[4..], start);
        }

        var (starts, end) = BassCdDrive.TracksOf(toc, times);

        Assert.Equal([(1, 0, true), (2, 16918, true), (3, 300_000, false)], starts);
        Assert.Equal(330_001, end);
        Assert.Empty(BassCdDrive.TracksOf(new byte[BassCdDrive.TocBytes], times).Starts);
    }

    /// <summary>
    /// The drive on this computer, with an audio CD in it: set GZCRATE_TEST_CD=1. Reads its shortest
    /// song twice, which must be the same both times, as long as the disc says.
    /// </summary>
    [Fact]
    public void A_real_CD_reads_the_same_twice()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("GZCRATE_TEST_CD") == "1", "Needs a CD drive with an audio CD in it (GZCRATE_TEST_CD=1).");
        var drive = CdDrives.ForThisComputer().Find().First(d => d.Read() is not null);
        var disc = drive.Read()!;
        var song = disc.Songs.MinBy(t => t.Frames)!;
        byte[] first = ReadAll(drive, song), second = ReadAll(drive, song);
        drive.Release();
        Assert.Equal(song.Frames * CdTrack.BytesPerFrame, first.Length);
        Assert.True(first.AsSpan().SequenceEqual(second));
        Assert.Contains(first, b => b != 0);
        TestContext.Current.TestOutputHelper?.WriteLine($"{drive.Name}: {disc.DiscId}, {disc.Songs.Count} songs, {disc.Text?.Album}");
    }
}
