using System.Security.Cryptography;

namespace GZCrate.App.Tests;

/// <summary>A CD drive with a disc of made-up sound in it, and the troubles a real one has.</summary>
internal sealed class FakeCd : ICdDrives, ICdDrive
{
    public FakeCd(params int[] frames)
    {
        int start = 0;
        var starts = new List<(int, int, bool)>();
        foreach (int length in frames)
        {
            starts.Add((starts.Count + 1, start, true));
            start += length;
        }
        Disc = CdContents.Of(starts, start);
    }

    /// <summary>The disc in the drive; null once it's out.</summary>
    public CdContents? Disc { get; set; }

    public bool Ejected { get; private set; }

    /// <summary>Tracks with frames that can't be read, or are doubtful.</summary>
    public Dictionary<int, (int Unreadable, int Doubtful)> Scratches { get; } = [];

    /// <summary>Called as each block of a track is read (the track's number, the frames read so far).</summary>
    public Action<int, int>? Reading { get; set; }

    public IReadOnlyList<ICdDrive> Find() => [this];
    public string Name => "Audio CD (X:)";
    public CdContents? Read() => Disc;
    public void Release() { }

    public void Eject()
    {
        Ejected = true;
        Disc = null;
    }

    public ICdTrackReader Open(CdTrack track) => new Reader(this, track);

    /// <summary>A track's sound: noise, the same each time, not silence an encoder might mangle unseen.</summary>
    public static byte[] SoundOf(CdTrack track)
    {
        var sound = new byte[track.Frames * CdTrack.BytesPerFrame];
        new Random(track.Number).NextBytes(sound);
        for (int i = 1; i < sound.Length; i += 2)
            sound[i] = (byte)(sbyte)((sbyte)sound[i] / 8);   // quiet: loud noise is no music
        return sound;
    }

    public static string Md5Of(CdTrack track) => Convert.ToHexString(MD5.HashData(SoundOf(track)));

    private sealed class Reader(FakeCd cd, CdTrack track) : ICdTrackReader
    {
        private readonly byte[] _sound = SoundOf(track);
        private int _at;

        public int Unreadable => cd.Scratches.GetValueOrDefault(track.Number).Unreadable;
        public int Doubtful => cd.Scratches.GetValueOrDefault(track.Number).Doubtful;

        public int Read(byte[] buffer, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            cd.Reading?.Invoke(track.Number, _at / CdTrack.BytesPerFrame);
            if (cd.Disc is null)
                throw new CdReadException("the CD was taken out");
            int read = Math.Min(buffer.Length, _sound.Length - _at);
            Array.Copy(_sound, _at, buffer, 0, read);
            _at += read;
            return read;
        }

        public void Dispose() { }
    }
}
