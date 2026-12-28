using System.Reflection;
using System.Runtime.InteropServices;
using ManagedBass;

namespace GZJam.Audio;

/// <summary>
/// GZJam's own sound processing in native code (native/gzjam_dsp.c, #344): the output stage
/// (volume, mono, limiter, meter), the decks' meters and jumps, and the microphone (#121). BASS calls these on its
/// audio thread, many times a second. They used to be .NET code, and when .NET stopped GZJam to
/// tidy its memory (a garbage collection) the audio thread waited too: at Hot Jam on 2026-11-09
/// the room heard gaps (#343). Native code can't be stopped by .NET, so nothing GZJam does can
/// hold up the sound.
/// The state each one works on is native memory GZJam owns, laid out as in the C file; the
/// audio thread raises peaks and flags in it, and the window's thread takes them.
/// </summary>
internal static unsafe class NativeDsp
{
    private const string Library = "gzjam_dsp";

    /// <summary>The library's GZ_VERSION: the layouts below match it.</summary>
    private const int Version = 4;

    private static readonly Lazy<Exports> Loaded = new(Load);

    /// <summary>
    /// Fails, with what to do, when the library is missing or old: GZJam won't play without it.
    /// </summary>
    private static Exports Functions => Loaded.Value;

    private sealed record Exports(IntPtr BusDsp, IntPtr MeterDsp, IntPtr JumpSync, IntPtr SetPosition, IntPtr FadeDsp, IntPtr FadeSync,
        IntPtr MicRecord, IntPtr MicStream);

    private static Exports Load()
    {
        Assembly assembly = typeof(NativeDsp).Assembly;
        if (!NativeLibrary.TryLoad(Library, assembly, null, out IntPtr library))
            throw new AudioException($"GZJam's sound processing ({Library}) is missing: reinstall GZJam", Errors.FileOpen);
        var version = (delegate* unmanaged<int>)NativeLibrary.GetExport(library, "gz_version");
        if (version() != Version)
            throw new AudioException($"GZJam's sound processing ({Library}) is from another version: reinstall GZJam", Errors.Version);
        IntPtr bass = NativeLibrary.Load("bass", typeof(Bass).Assembly, null);
        return new Exports(
            NativeLibrary.GetExport(library, "gz_bus_dsp"),
            NativeLibrary.GetExport(library, "gz_meter_dsp"),
            NativeLibrary.GetExport(library, "gz_jump_sync"),
            NativeLibrary.GetExport(bass, "BASS_ChannelSetPosition"),
            NativeLibrary.GetExport(library, "gz_fade_dsp"),
            NativeLibrary.GetExport(library, "gz_fade_sync"),
            NativeLibrary.GetExport(library, "gz_mic_record"),
            NativeLibrary.GetExport(library, "gz_mic_stream"));
    }

    // BASS's own calls, taking a native callback where ManagedBass takes a .NET one.
    [DllImport("bass", EntryPoint = "BASS_ChannelSetDSP")]
    private static extern int ChannelSetDSP(int handle, IntPtr proc, IntPtr user, int priority);

    [DllImport("bass", EntryPoint = "BASS_ChannelSetSync")]
    private static extern int ChannelSetSync(int handle, SyncFlags type, long parameter, IntPtr proc, IntPtr user);

    [DllImport("bass", EntryPoint = "BASS_RecordStart")]
    private static extern int RecordStart(int rate, int channels, uint flags, IntPtr proc, IntPtr user);

    [DllImport("bass", EntryPoint = "BASS_StreamCreate")]
    private static extern int StreamCreate(int rate, int channels, uint flags, IntPtr proc, IntPtr user);

    private static T* Allocate<T>() where T : unmanaged => (T*)NativeMemory.AllocZeroed((nuint)sizeof(T));

    /// <summary>
    /// Frees state from <see cref="Allocate{T}"/>. Only once BASS can't call with it any more:
    /// after the stream it's on is freed, or the DSP or sync removed.
    /// </summary>
    internal static void Free(void* state) => NativeMemory.Free(state);

    // ── An output's last stage ──────────────────────────────────────────────────────────────

    /// <summary>As gz_bus in the C file.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Bus
    {
        public float Volume;
        public int Mono;
        public float Ceiling;
        public float Noticeable;
        public float Release;
        public float Gain;
        public float PeakLeft;
        public float PeakRight;
        public int Limited;
        public IntPtr JoinClass;
        public IntPtr ThreadPriority;
        public IntPtr Task;
        public uint TaskIndex;
        public int Joined;
        public IntPtr Clock;
        public long Last;
        public long LongestWait;
    }

    /// <summary>
    /// Windows' functions the bus's mixing thread joins the pro audio class with (#381), and its
    /// clock; none elsewhere, or if Windows lacks them.
    /// </summary>
    private static readonly Lazy<(IntPtr Join, IntPtr Priority, IntPtr Task, IntPtr Clock)> s_windows = new(() =>
    {
        if (!OperatingSystem.IsWindows())
            return default;
        IntPtr kernel = NativeLibrary.Load("kernel32.dll");
        IntPtr clock = NativeLibrary.GetExport(kernel, "QueryPerformanceCounter");
        if (!NativeLibrary.TryLoad("avrt.dll", out IntPtr avrt)
            || !NativeLibrary.TryGetExport(avrt, "AvSetMmThreadCharacteristicsW", out IntPtr join))
            return (IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, clock);
        return (join, NativeLibrary.GetExport(kernel, "GetThreadPriority"), Marshal.StringToHGlobalUni("Pro Audio"), clock);
    });

    internal static Bus* NewBus(float ceiling, float noticeable, float release)
    {
        _ = Functions;   // missing or old: fails before anything's allocated
        Bus* bus = Allocate<Bus>();
        bus->Volume = 1;
        bus->Ceiling = ceiling;
        bus->Noticeable = noticeable;
        bus->Release = release;
        bus->Gain = 1;
        (bus->JoinClass, bus->ThreadPriority, bus->Task, bus->Clock) = s_windows.Value;
        return bus;
    }

    internal static void SetBusDsp(int handle, Bus* bus)
    {
        if (ChannelSetDSP(handle, Functions.BusDsp, (IntPtr)bus, 0) == 0)
            throw new AudioException("Could not set up an output's volume and limiter", Bass.LastError);
    }

    // ── A deck's meter ───────────────────────────────────────────────────────────────────────

    /// <summary>As gz_meter in the C file.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Meter
    {
        public float Peak;
    }

    internal static Meter* NewMeter()
    {
        _ = Functions;
        return Allocate<Meter>();
    }

    internal static void SetMeterDsp(int handle, Meter* meter)
    {
        if (ChannelSetDSP(handle, Functions.MeterDsp, (IntPtr)meter, 0) == 0)
            throw new AudioException("Could not set up a deck's meter", Bass.LastError);
    }

    // ── A deck's jump ────────────────────────────────────────────────────────────────────────

    /// <summary>As gz_jump in the C file.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Jump
    {
        public IntPtr SetPosition;
        public ulong To;
        public int Jumped;
    }

    internal static Jump* NewJump()
    {
        Jump* jump = Allocate<Jump>();
        jump->SetPosition = Functions.SetPosition;
        return jump;
    }

    /// <summary>
    /// When <paramref name="handle"/> reaches <paramref name="at"/> bytes, it carries on from
    /// <paramref name="jump"/>'s To, as the audio is mixed (seamless), once. 0 if BASS refused.
    /// </summary>
    internal static int SetJumpSync(int handle, long at, Jump* jump) =>
        ChannelSetSync(handle, SyncFlags.Position | SyncFlags.Mixtime | SyncFlags.Onetime, at, Functions.JumpSync, (IntPtr)jump);

    // ── A deck's fade-out (#359) ─────────────────────────────────────────────────────────────

    internal const int FadeStart = 1, FadeReset = 2;

    /// <summary>As gz_fade in the C file.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Fade
    {
        public int Command;
        public uint Frames;
        public int Reason;
        public int Channels;
        public float Gain;
        public float Step;
        public float ShownGain;
        public int State;   // 0 full, 1 fading, 2 silent
        public int Why;
    }

    /// <summary>As gz_fade_at in the C file.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct FadeAt
    {
        public Fade* Fade;
        public uint Frames;
        public int Reason;
    }

    internal static Fade* NewFade()
    {
        _ = Functions;
        Fade* fade = Allocate<Fade>();
        fade->Gain = 1;
        fade->ShownGain = 1;
        return fade;
    }

    internal static FadeAt* NewFadeAt(Fade* fade)
    {
        FadeAt* at = Allocate<FadeAt>();
        at->Fade = fade;
        return at;
    }

    /// <summary>
    /// The fade on a deck's own sound. Last of its processing (BASS runs higher priorities first):
    /// after the EQ and evening out, so the compressor can't make up what the fade takes away.
    /// </summary>
    internal static void SetFadeDsp(int handle, Fade* fade)
    {
        if (ChannelSetDSP(handle, Functions.FadeDsp, (IntPtr)fade, -100) == 0)
            throw new AudioException("Could not set up a deck's fade-out", Bass.LastError);
    }

    /// <summary>When <paramref name="handle"/> reaches <paramref name="at"/> bytes, the fade <paramref name="fadeAt"/> describes starts, as the audio is mixed. 0 if BASS refused.</summary>
    internal static int SetFadeSync(int handle, long at, FadeAt* fadeAt) =>
        ChannelSetSync(handle, SyncFlags.Position | SyncFlags.Mixtime, at, Functions.FadeSync, (IntPtr)fadeAt);

    // ── A microphone or line input (#121) ────────────────────────────────────────────────────

    private const int MicRing = 32768;

    /// <summary>As gz_mic in the C file.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Mic
    {
        public int Written;
        public int Channels;
        public float Level;
        public int Open;
        public float Peak;
        public fixed float Ring[MicRing];
    }

    /// <summary>As gz_mic_out in the C file.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MicOut
    {
        public Mic* Mic;
        public float Volume;
        public float Ceiling;
        public int LeftOnly;
        public float Release;
        public float GateStep;
        public float Settle;
        public int Rate;
        public int Target;
        public int Most;
        public int Running;
        public uint Read;
        public float Fraction;
        public float Speed;
        public float Gate;
        public float Edge;
        public float Loudness;
        public float Gain;
        public float Last;
        public int Lowest;
        public int Counted;
        public float Peak;
        public int Limited;
        public int Waiting;
        public int Gaps;
    }

    internal static Mic* NewMic(int channels)
    {
        _ = Functions;
        Mic* mic = Allocate<Mic>();
        mic->Channels = channels;
        mic->Level = 1;
        return mic;
    }

    /// <summary>One output's reading of <paramref name="mic"/>, off until the MIC key opens it.</summary>
    internal static MicOut* NewMicOut(Mic* mic, int rate, bool leftOnly)
    {
        MicOut* output = Allocate<MicOut>();
        output->Mic = mic;
        output->Volume = 1;
        output->Ceiling = OutputBus.Ceiling;
        output->LeftOnly = leftOnly ? 1 : 0;
        output->Release = MathF.Exp(-1f / (0.3f * rate));    // as the speakers' own limiter
        output->GateStep = 1f / (0.1f * rate);               // 100 ms to open or close: no click
        output->Settle = 1 - MathF.Exp(-1f / (0.015f * rate));
        output->Rate = rate;
        output->Target = rate / 100;                         // 10 ms, and up to 60 if deliveries are late
        output->Most = rate * 6 / 100;
        output->Speed = 1;
        output->Gain = 1;
        output->Read = (uint)Volatile.Read(ref mic->Written);
        return output;
    }

    /// <summary>Starts recording from this thread's recording device into <paramref name="mic"/>. 0 if BASS refused.</summary>
    internal static int RecordMic(int rate, int channels, int everyMs, Mic* mic) =>
        RecordStart(rate, channels, (uint)BassFlags.Float | ((uint)everyMs << 16), Functions.MicRecord, (IntPtr)mic);

    /// <summary>A stream of the microphone on this thread's output device. 0 if BASS refused.</summary>
    internal static int StreamMic(int rate, BassFlags flags, MicOut* output) =>
        StreamCreate(rate, 2, (uint)(BassFlags.Float | flags), Functions.MicStream, (IntPtr)output);

    /// <summary>Tests: samples into <paramref name="mic"/>, as BASS hands them over.</summary>
    internal static void FeedMic(float* samples, int bytes, Mic* mic) =>
        ((delegate* unmanaged[Stdcall]<int, void*, int, void*, int>)Functions.MicRecord)(0, samples, bytes, mic);
}
