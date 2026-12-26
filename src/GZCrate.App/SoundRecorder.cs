using System.Collections.Concurrent;

namespace GZCrate.App;

/// <summary>
/// Listens to a source to show its level, and records it when asked (#523). The sound comes in on
/// the source's own thread, which only measures and queues it: writing is another thread's, so a
/// slow drive never makes a hole in the recording.
/// </summary>
internal sealed class SoundRecorder(ISoundSources sources) : IDisposable
{
    /// <summary>Samples in a row at the very top that make a sound cut off: too loud for the input.</summary>
    private const int CutOff = 4;

    /// <summary>Recording stops with this much of the drive left: enough for the computer to go on.</summary>
    private const long LeaveFree = 200L * 1024 * 1024;

    /// <summary>Sound under this is no sound at all: an input with nothing on it, or nothing playing.</summary>
    private const int NoSound = 33;   // -60 dB

    private const long LongAgo = -(1L << 40);   // in ms: decades, and still a TimeSpan

    private readonly Lock _lock = new();
    private ISoundInput? _input;
    private BlockingCollection<short[]>? _queue;
    private Thread? _writer;
    private RecordedSound? _to;
    private int _left, _right, _flatLeft, _flatRight;
    private long _cutOffAt = LongAgo, _heardAt;
    private string? _failed;

    /// <summary>The source it listens to; null: none.</summary>
    public SoundSource? Source { get; private set; }

    public bool IsRecording => _to is not null;

    public int Rate => _input?.Rate ?? 44100;

    /// <summary>Opens a source and shows its level, in place of the one before. Throws <see cref="SoundSourceException"/>. Off the window's thread.</summary>
    public void Listen(SoundSource source)
    {
        Stop();
        _heardAt = Environment.TickCount64;
        _cutOffAt = LongAgo;
        (_left, _right, _failed) = (0, 0, null);
        _input = sources.Open(source, OnSound);
        Source = source;
    }

    /// <summary>Lets the source go, and ends a recording first.</summary>
    public void Stop()
    {
        End();
        _input?.Dispose();
        _input = null;
        Source = null;
    }

    /// <summary>Records what comes in from now on, onto the end of <paramref name="to"/>.</summary>
    public void Record(RecordedSound to)
    {
        if (_input is null || IsRecording)
            return;
        _failed = null;
        _heardAt = Environment.TickCount64;
        var queue = new BlockingCollection<short[]>();
        _writer = new Thread(() => Write(queue, to)) { IsBackground = true, Name = "GZCrate recording to the drive", Priority = ThreadPriority.AboveNormal };
        _writer.Start();
        lock (_lock)
            (_queue, _to) = (queue, to);
    }

    /// <summary>Ends the recording: everything that came in is written, and the file is whole.</summary>
    public void End()
    {
        BlockingCollection<short[]>? queue;
        RecordedSound? to;
        lock (_lock)
        {
            (queue, to) = (_queue, _to);
            (_queue, _to) = (null, null);
        }
        if (queue is null || to is null)
            return;
        queue.CompleteAdding();
        _writer!.Join();
        _writer = null;
        queue.Dispose();
        try
        {
            to.Finish();
        }
        catch (IOException e)
        {
            _failed ??= Why(e);
        }
    }

    /// <summary>Why the recording can't go on, for the DJ; null while it can.</summary>
    public string? Problem => Volatile.Read(ref _failed) ?? (_input is { Ended: true } ? "the sound stopped coming: it may have been unplugged" : null);

    /// <summary>The loudest sample on each side since last asked, 0 to 1.</summary>
    public (float Left, float Right) TakePeaks() => (Interlocked.Exchange(ref _left, 0) / 32768f, Interlocked.Exchange(ref _right, 0) / 32768f);

    /// <summary>How long since the sound was cut off for being too loud.</summary>
    public TimeSpan SinceCutOff => TimeSpan.FromMilliseconds(Environment.TickCount64 - Volatile.Read(ref _cutOffAt));

    /// <summary>How long since there was any sound.</summary>
    public TimeSpan SinceSound => TimeSpan.FromMilliseconds(Environment.TickCount64 - Volatile.Read(ref _heardAt));

    // On the source's thread.
    private void OnSound(ReadOnlySpan<short> stereo)
    {
        int left = 0, right = 0;
        bool cutOff = false;
        for (int i = 0; i + 1 < stereo.Length; i += 2)
        {
            int l = Math.Abs((int)stereo[i]), r = Math.Abs((int)stereo[i + 1]);
            left = Math.Max(left, l);
            right = Math.Max(right, r);
            _flatLeft = l >= short.MaxValue ? _flatLeft + 1 : 0;
            _flatRight = r >= short.MaxValue ? _flatRight + 1 : 0;
            cutOff |= _flatLeft >= CutOff || _flatRight >= CutOff;
        }
        Louder(ref _left, left);
        Louder(ref _right, right);
        long now = Environment.TickCount64;
        if (cutOff)
            Volatile.Write(ref _cutOffAt, now);
        if (Math.Max(left, right) >= NoSound)
            Volatile.Write(ref _heardAt, now);
        lock (_lock)
            _queue?.Add(stereo.ToArray());
    }

    private static void Louder(ref int kept, int now)
    {
        for (int was = Volatile.Read(ref kept); now > was;)
        {
            int found = Interlocked.CompareExchange(ref kept, now, was);
            if (found == was)
                return;
            was = found;
        }
    }

    private void Write(BlockingCollection<short[]> queue, RecordedSound to)
    {
        long lookAt = 0;
        foreach (short[] sound in queue.GetConsumingEnumerable())
        {
            if (_failed is not null)
                continue;   // what's written stays; the window stops it
            try
            {
                to.Append(sound);
                if (to.Frames >= to.MostFrames)
                    _failed = "that's as long as one recording can be";
                if (Environment.TickCount64 < lookAt)
                    continue;
                lookAt = Environment.TickCount64 + 5000;
                if (Free(to.Path) is { } free && free < LeaveFree)
                    _failed = "the drive is almost full";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _failed = Why(e);
            }
        }
    }

    private static string Why(Exception e) => CdRip.IsFull(e) ? "the drive is full" : $"the recording couldn't be written ({e.Message.TrimEnd('.')})";

    /// <summary>The room on a file's drive, in bytes; null when it can't be told.</summary>
    private static long? Free(string path)
    {
        try
        {
            return new DriveInfo(Path.GetDirectoryName(Path.GetFullPath(path))!).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>How long a recording there's room for; null when it can't be told.</summary>
    public TimeSpan? RoomFor(string path)
    {
        if (Environment.TickCount64 - _lookedAt > 5000)   // asked many times a second
            (_lookedAt, _free) = (Environment.TickCount64, Free(path));
        return _free is { } free ? TimeSpan.FromSeconds(Math.Max(0, free - LeaveFree) / 4.0 / Rate) : null;
    }

    private long _lookedAt = LongAgo;
    private long? _free;

    public void Dispose() => Stop();
}
