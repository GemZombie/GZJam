using System.Runtime.InteropServices;
using GZJam.Audio;
using ManagedBass;
using Sound = ManagedBass.Bass;

namespace GZCrate.App;

/// <summary>Something to record from (#523).</summary>
/// <param name="Key">What tells it from the others, kept to choose it again next time.</param>
/// <param name="Name">As the system calls it: "Line In (USB Audio CODEC)".</param>
/// <param name="IsComputer">What this computer is playing, rather than something plugged into it.</param>
internal sealed record SoundSource(string Key, string Name, bool IsComputer)
{
    /// <summary>What it is, under its name.</summary>
    public string About => IsComputer ? "Computer audio: whatever this computer plays" : "Line in, USB or a microphone";

    /// <summary>As the recorded files' comment says it: "computer audio", "line in (USB Audio CODEC)".</summary>
    public string Note => IsComputer ? "computer audio" : $"line in ({Name})";
}

/// <summary>Sound as it comes in: 16-bit, left and right in turn. Called on a thread of the source's own.</summary>
internal delegate void SoundTaken(ReadOnlySpan<short> stereo);

/// <summary>A source that's open, giving sound until it's disposed.</summary>
internal interface ISoundInput : IDisposable
{
    /// <summary>Samples a second: the source's own rate, 44,100 or 48,000.</summary>
    int Rate { get; }

    /// <summary>It gives no more: unplugged, perhaps.</summary>
    bool Ended { get; }
}

/// <summary>What there is to record from on this computer.</summary>
internal interface ISoundSources
{
    IReadOnlyList<SoundSource> Find();

    /// <summary>Opens one. Throws <see cref="SoundSourceException"/>, saying why it can't. Off the window's thread: it can take a moment.</summary>
    ISoundInput Open(SoundSource source, SoundTaken taken);
}

/// <summary>A source that can't be recorded from; the message says why, for the DJ.</summary>
internal sealed class SoundSourceException(string why) : Exception(why);

/// <summary>
/// The sources BASS knows: every input, and on Windows what each output is playing. On Linux what's
/// playing comes from the sound server (<see cref="PulseMonitor"/>). macOS offers it to nobody
/// without native code of our own, so there it's inputs only.
/// </summary>
internal sealed class SoundSources : ISoundSources
{
    private const string PulseKey = "monitor";

    public IReadOnlyList<SoundSource> Find()
    {
        var computer = new List<(SoundSource Source, bool First)>();
        var inputs = new List<(SoundSource Source, bool First)>();
        try
        {
            string? playing = null;
            if (OperatingSystem.IsWindows())
            {
                Sound.Configure(Configuration.LoopbackRecording, true);
                playing = SongReader.Engine.GetDefaultDevice()?.Driver;
            }
            foreach (var (_, info) in Devices())
            {
                string driver = info.Driver ?? "";
                if (info.IsLoopback)
                    computer.Add((new SoundSource(driver, info.Name, true), driver == playing));
                // "Default" with no driver is one of the others, by another name.
                else if ((OperatingSystem.IsLinux() ? LinuxName(info.Name, driver) : driver.Length > 0 ? info.Name : null) is { } name)
                    inputs.Add((new SoundSource(driver, name, false), info.IsDefault));
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or SongReadException)
        {
            return [];
        }
        if (OperatingSystem.IsLinux() && PulseMonitor.IsHere)
            computer.Add((new SoundSource(PulseKey, "Everything playing", true), true));
        return [.. computer.OrderByDescending(s => s.First).Select(s => s.Source), .. inputs.OrderByDescending(s => s.First).Select(s => s.Source)];
    }

    private static IEnumerable<(int Index, DeviceInfo Info)> Devices()
    {
        for (int i = 0; Sound.RecordGetDeviceInfo(i, out var info); i++)
        {
            if (info.IsEnabled)
                yield return (i, info);
        }
    }

    /// <summary>ALSA's cryptic names said plainly, by the card; null for an entry that's another one again.</summary>
    internal static string? LinuxName(string systemName, string driver)
    {
        if (driver is "pipewire" or "pulse")
            return null;   // the sound server's own, where "Default" goes
        if (!driver.StartsWith("hw:", StringComparison.Ordinal))
            return driver.Length == 0 || driver == "default" ? "The desktop's usual input" : systemName;
        string card = LinuxOutputNames.CardOf(driver) ?? "";
        string input = systemName[(systemName.IndexOf(": ", StringComparison.Ordinal) is var at and >= 0 ? at + 2 : 0)..].Trim();
        return card.Length == 0 ? systemName : input.Length == 0 || input == "USB Audio" ? card : $"{card}: {input}";
    }

    public ISoundInput Open(SoundSource source, SoundTaken taken)
    {
        try
        {
            if (source.Key == PulseKey)
                return new PulseMonitor(taken);
            if (OperatingSystem.IsWindows())
                Sound.Configure(Configuration.LoopbackRecording, true);
            foreach (var (index, info) in Devices())
            {
                if ((info.Driver ?? "") == source.Key && info.IsLoopback == source.IsComputer)
                    return new BassInput(index, source.IsComputer ? source.Key : null, taken);
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or SongReadException)
        {
            throw new SoundSourceException("GZCrate's sound libraries aren't here");
        }
        throw new SoundSourceException("it isn't plugged in");
    }

    /// <summary>The rate to record at: the device's own if it's one of the usual two, else the one it divides into.</summary>
    internal static int RateFor(int device) => device == 0 || device % 11025 == 0 ? 44100 : 48000;

    /// <summary>
    /// An input, or what an output is playing, through BASS. Windows gives nothing at all of an
    /// output while nothing plays, so the silence between songs would go missing: GZCrate plays
    /// silence there itself, which keeps it coming.
    /// </summary>
    private sealed class BassInput : ISoundInput
    {
        private const int EveryMs = 50;

        private readonly SoundTaken _taken;
        private readonly RecordProcedure _record;   // kept: BASS calls them
        private readonly StreamProcedure _silence = Silence;
        private readonly int _device, _channels;
        private int _recording, _silent;
        private int? _output;
        private short[] _sound = [];

        public BassInput(int device, string? outputDriver, SoundTaken taken)
        {
            _taken = taken;
            _record = OnRecorded;
            _device = device;
            if (outputDriver is not null)
                KeepPlaying(outputDriver);
            try
            {
                if (!Sound.RecordInit(device) && Sound.LastError != Errors.Already)
                    throw new SoundSourceException(Why(Sound.LastError));
                Sound.CurrentRecordingDevice = device;
                Rate = RateFor(Sound.RecordGetInfo(out var info) ? info.Frequency : 0);
                _channels = 2;
                _recording = Sound.RecordStart(Rate, 2, BassFlags.Default, EveryMs, _record);
                if (_recording == 0 && Sound.LastError == Errors.SampleFormat)   // one channel only: both sides get it
                {
                    _channels = 1;
                    _recording = Sound.RecordStart(Rate, 1, BassFlags.Default, EveryMs, _record);
                }
                if (_recording == 0)
                    throw new SoundSourceException(Why(Sound.LastError));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public int Rate { get; }

        public bool Ended => Sound.ChannelIsActive(_recording) == PlaybackState.Stopped;

        private void KeepPlaying(string driver)
        {
            var engine = SongReader.Engine;
            var output = engine.GetOutputDevices().FirstOrDefault(d => d.Driver == driver);
            if (output is null)
                throw new SoundSourceException("it isn't plugged in");
            try
            {
                engine.EnsureInitialized(output.Index);
                _output = output.Index;
                Sound.CurrentDevice = output.Index;
                _silent = Sound.CreateStream(44100, 2, BassFlags.Default, _silence);
                if (_silent == 0 || !Sound.ChannelPlay(_silent))
                    throw new SoundSourceException(Why(Sound.LastError));
            }
            catch (AudioException e)
            {
                throw new SoundSourceException(Why(e.Error));
            }
            catch
            {
                Dispose();
                throw;
            }
            finally
            {
                engine.UseNoSoundDevice();
            }
        }

        private static unsafe int Silence(int handle, IntPtr buffer, int length, IntPtr user)
        {
            new Span<byte>((void*)buffer, length).Clear();
            return length;
        }

        private static string Why(Errors error) => error switch
        {
            Errors.Busy or Errors.Already => "another program is using it",
            Errors.Device or Errors.Driver => "it isn't plugged in",
            Errors.NotAvailable or Errors.Unknown when OperatingSystem.IsWindows() =>
                "Windows may not let programs use it: see Settings › Privacy & security › Microphone",
            _ => $"it didn't start (BASS error: {error})",
        };

        // On BASS's own thread.
        private unsafe bool OnRecorded(int handle, IntPtr buffer, int length, IntPtr user)
        {
            var sound = new ReadOnlySpan<short>((void*)buffer, length / sizeof(short));
            if (_channels == 1)
            {
                if (_sound.Length < sound.Length * 2)
                    _sound = new short[sound.Length * 2];
                for (int i = 0; i < sound.Length; i++)
                    _sound[i * 2] = _sound[i * 2 + 1] = sound[i];
                sound = _sound.AsSpan(0, sound.Length * 2);
            }
            _taken(sound);
            return true;
        }

        public void Dispose()
        {
            if (_recording != 0)
            {
                Sound.ChannelStop(_recording);   // waits for OnRecorded to be done
                _recording = 0;
            }
            if (Sound.RecordGetDeviceInfo(_device, out var info) && info.IsInitialized)
            {
                Sound.CurrentRecordingDevice = _device;
                Sound.RecordFree();
            }
            if (_silent != 0)
                Sound.StreamFree(_silent);
            _silent = 0;
            if (_output is { } output)
            {
                SongReader.Engine.ReleaseDevice(output);
                SongReader.Engine.UseNoSoundDevice();
            }
            _output = null;
        }
    }
}

/// <summary>
/// What a Linux computer is playing: the monitor of the sound server's usual output, from
/// PulseAudio's simple client library. PipeWire answers it too, and every desktop has it.
/// </summary>
internal sealed partial class PulseMonitor : ISoundInput
{
    private const string Library = "libpulse-simple.so.0", Errors = "libpulse.so.0";
    private const int Record = 2, S16LE = 3, EveryMs = 50;

    private readonly SoundTaken _taken;
    private readonly Thread _thread;
    private readonly nint _server;
    private volatile bool _stop, _ended;

    /// <summary>Whether the library is there to ask.</summary>
    public static bool IsHere { get; } = OperatingSystem.IsLinux() && NativeLibrary.TryLoad(Library, out _);

    public PulseMonitor(SoundTaken taken)
    {
        _taken = taken;
        var format = new Format { Kind = S16LE, Rate = Rate, Channels = 2 };
        uint piece = Rate / 1000 * EveryMs * 4;
        var buffer = new Buffer { Most = uint.MaxValue, Target = uint.MaxValue, Before = uint.MaxValue, Least = uint.MaxValue, Piece = piece };
        _server = pa_simple_new(null, "GZCrate", Record, "@DEFAULT_MONITOR@", "Recording", format, 0, buffer, out int error);
        if (_server == 0)
            throw new SoundSourceException($"the sound server didn't answer ({Marshal.PtrToStringUTF8(pa_strerror(error))})");
        _thread = new Thread(() => Read(new short[piece / sizeof(short)])) { IsBackground = true, Name = "GZCrate recording", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    int ISoundInput.Rate => (int)Rate;

    private const uint Rate = 48000;

    public bool Ended => _ended;

    private unsafe void Read(short[] sound)
    {
        fixed (short* at = sound)
        {
            while (!_stop)
            {
                if (pa_simple_read(_server, at, (nuint)(sound.Length * sizeof(short)), out _) < 0)
                {
                    _ended = true;
                    return;
                }
                _taken(sound);
            }
        }
    }

    public void Dispose()
    {
        if (_stop)
            return;
        _stop = true;
        // A server that's gone quiet never comes back from a read: then it's left, rather than freed under it.
        if (_thread.Join(TimeSpan.FromSeconds(2)))
            pa_simple_free(_server);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Format
    {
        public int Kind;
        public uint Rate;
        public byte Channels;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Buffer
    {
        public uint Most, Target, Before, Least, Piece;
    }

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint pa_simple_new(string? server, string name, int direction, string device, string stream, in Format format, nint map, in Buffer buffer, out int error);

    [LibraryImport(Library)]
    private static unsafe partial int pa_simple_read(nint server, short* sound, nuint bytes, out int error);

    [LibraryImport(Library)]
    private static partial void pa_simple_free(nint server);

    [LibraryImport(Errors)]
    private static partial nint pa_strerror(int error);
}
