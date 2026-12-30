using System.Diagnostics;
using ManagedBass;
using ManagedBass.Mix;
using ManagedBass.Wasapi;

namespace GZJam.Audio;

/// <summary>How the chosen microphone or line input is.</summary>
public enum MicrophoneState
{
    /// <summary>None is chosen.</summary>
    None,
    /// <summary>Chosen, and being opened: a moment.</summary>
    Opening,
    /// <summary>Open: the MIC key puts it in the room.</summary>
    Ready,
    /// <summary>Unplugged, or it wouldn't open (<see cref="Microphone.Refusal"/>): tried again every couple of seconds.</summary>
    Waiting,
}

/// <summary>
/// A microphone or line input for announcements (#121), for a laptop plugged straight into a PA.
/// On (<see cref="IsOn"/>, the MIC key), it's in the speakers and the booth and the music dips
/// under it; off, the music comes back. Never in the headphones.
///
/// It isn't in the mix: that's kept ready ahead of the speakers (350 ms at Normal, so the room
/// never hears the computer being busy), and nobody can talk over their own voice that late. It
/// has a stream of its own on the speakers, asked for sound only as the output is mixed, and the
/// music's dip is on the mix's own playback volume, so it's heard at once too. All of it runs in
/// native code (gz_mic in native/gzjam_dsp.c), so .NET is never in the way of the sound.
///
/// The input stays open while it's chosen, so MIC works at once and its light shows it's alive.
/// </summary>
public sealed class Microphone : IDisposable
{
    /// <summary>How much the music can dip, in dB.</summary>
    public static IReadOnlyList<int> Dips { get; } = [-6, -12, -18];

    public const int DefaultDip = -12;

    /// <summary>The most its level can be: +12 dB, for a quiet one.</summary>
    public const float MaxLevel = 4;

    /// <summary>How fast the music gets out of the way, and comes back.</summary>
    internal const int DipMs = 120, BackMs = 800;

    /// <summary>An input chosen but not there is looked for this often.</summary>
    private const int RetryMs = 2000;

    /// <summary>No sound at all, not even silence, for this long: it's gone, whatever BASS says.</summary>
    private const int SilentMs = 2000;

    private readonly MixEngine _mix;
    private Task _work = Task.CompletedTask;   // opening and closing, one after the other, off the window's thread
    private Task<MicrophoneInput>? _opening;
    private MicrophoneInput? _input;
    private MicrophoneOutput? _room, _booth;
    private bool _isOn, _dipped, _disposed;
    private float _level = 1;
    private int _dip = DefaultDip;
    private long _retryAt, _outputsAt;

    internal Microphone(MixEngine mix) => _mix = mix;

    /// <summary>Opens an input; tests give one of their own, so no real microphone is ever listened to.</summary>
    internal Func<AudioDevicePreference, MicrophoneInput> OpenInput { get; set; } = MicrophoneInput.Open;

    /// <summary>The input chosen, there or not; null for none.</summary>
    public AudioDevicePreference? Chosen { get; private set; }

    public MicrophoneState State { get; private set; }

    /// <summary>While <see cref="MicrophoneState.Waiting"/>: why it isn't open, for the DJ ("it isn't plugged in").</summary>
    public string? Refusal { get; private set; }

    /// <summary><see cref="State"/>, <see cref="Refusal"/> or <see cref="IsOn"/> changed by itself. On the thread calling <see cref="MixEngine.Update"/>.</summary>
    public event EventHandler? Changed;

    /// <summary>The input stopped by itself (unplugged): it goes off, and the music comes back.</summary>
    public event EventHandler? Unplugged;

    /// <summary>
    /// In the room, or not. Only while it's open: an unplugged one goes off, and doesn't come back
    /// on by itself, as nobody expects a live microphone they didn't switch on.
    /// </summary>
    public bool IsOn
    {
        get => _isOn;
        set
        {
            _isOn = value && State == MicrophoneState.Ready;
            _input?.SetOpen(_isOn);
            Dip(slowly: true);
        }
    }

    /// <summary>Its own level, 0 to <see cref="MaxLevel"/>; 1 as it comes in.</summary>
    public float Level
    {
        get => _level;
        set
        {
            _level = Math.Clamp(value, 0, MaxLevel);
            _input?.SetLevel(_level);
        }
    }

    /// <summary>How much the music dips while it's on, in dB (one of <see cref="Dips"/>).</summary>
    public int DipDb
    {
        get => _dip;
        set
        {
            _dip = Math.Clamp(value, Dips[^1], Dips[0]);
            if (_dipped)
            {
                _dipped = false;   // from where it is, to the new one
                Dip(slowly: true);
            }
            PassOn();
        }
    }

    private float DipGain => MathF.Pow(10, _dip / 20f);

    /// <summary>
    /// The most the microphone may put out: what the dipped music, at its loudest, leaves. So the
    /// two together never go over full scale, and a shout can't distort the room.
    /// </summary>
    internal float Ceiling => OutputBus.Ceiling * (1 - DipGain);

    /// <summary>How loud the music is now under the microphone: 1, or less while it dips. For the meter.</summary>
    public float MusicGain =>
        _dipped || State != MicrophoneState.None ? (float)Bass.ChannelGetAttribute(_mix.Main.Handle, ChannelAttribute.Volume) : 1;

    /// <summary>
    /// About how late the room hears it: what's waiting on the way, the output's own buffer, and
    /// on Windows its own mixing (measured on a laptop, by listening to what Windows plays).
    /// Zero while it isn't open.
    /// </summary>
    public TimeSpan Delay => _input is { } input && _room is { } room
        ? TimeSpan.FromMilliseconds(MicrophoneInput.EveryMs) + room.Waiting(input.Rate) + room.DeviceDelay + (OperatingSystem.IsWindows() ? WindowsDelay : TimeSpan.Zero)
        : TimeSpan.Zero;

    private static readonly TimeSpan WindowsDelay = TimeSpan.FromMilliseconds(30);

    /// <summary>The loudest it's been since this was last taken, at its level, on or off: for its light.</summary>
    public float TakeInputLevel() => _input?.TakePeak() ?? 0;

    /// <summary>The loudest it's been in the speakers since this was last taken, and whether it was held down.</summary>
    public (float Level, bool Limited) TakeRoomLevel() => _room?.TakeLevel() ?? default;

    /// <summary>Times it ran out of sound for a moment, in the speakers (the log).</summary>
    public int Gaps => _room?.Gaps ?? 0;

    /// <summary>
    /// Uses this input from now on, or none. It opens in a moment, off this thread (a driver can
    /// take its time); <see cref="State"/> says when. Speakers GZJam has to itself can't take a
    /// second stream: the app opens the outputs again, which are shared while one is chosen.
    /// </summary>
    public void Choose(AudioDevicePreference? input)
    {
        if (input == Chosen)
            return;
        Close();
        Chosen = input;
        Refusal = null;
        State = input is null ? MicrophoneState.None : MicrophoneState.Opening;
        if (input is not null)
            BeginOpening(input);
    }

    private void BeginOpening(AudioDevicePreference input)
    {
        var open = OpenInput;
        Task<MicrophoneInput> opening = _work.ContinueWith(_ => open(input), TaskScheduler.Default);
        _opening = opening;
        _work = opening;
    }

    /// <summary>Lets go of the input, wherever it's got to; the closing itself off this thread.</summary>
    private void Close()
    {
        _isOn = false;
        Dip(slowly: true);
        Detach();
        if (_opening is { } opening)
        {
            _opening = null;
            _work = opening.ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully)
                    t.Result.Dispose();
                else
                    _ = t.Exception;   // seen: it's no longer wanted
            }, TaskScheduler.Default);
        }
        if (_input is { } input)
        {
            _input = null;
            _work = _work.ContinueWith(_ => input.Dispose(), TaskScheduler.Default);
        }
    }

    /// <summary>On every playback tick: takes up an input that's opened, and notices one that's gone.</summary>
    internal void Update(long now)
    {
        if (_disposed)
            return;
        if (_opening is { IsCompleted: true } opening)
        {
            _opening = null;
            if (opening.IsCompletedSuccessfully)
            {
                _input = opening.Result;
                _input.SetLevel(_level);
                Refusal = null;
                State = MicrophoneState.Ready;
                Attach();
            }
            else
            {
                Fail(opening.Exception!.InnerException is AudioException { Reason: { } why } ? why : "it didn't start", now);
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }
        else if (State == MicrophoneState.Ready && _input!.HasEnded(now, SilentMs))
        {
            Close();
            Fail("it isn't plugged in", now);
            Unplugged?.Invoke(this, EventArgs.Empty);
            Changed?.Invoke(this, EventArgs.Empty);
        }
        else if (State == MicrophoneState.Waiting && _opening is null && now >= _retryAt)
        {
            BeginOpening(Chosen!);   // still shown as waiting until it's there
        }
        if (now >= _outputsAt)
        {
            _outputsAt = now + RetryMs;
            if (_room?.HasStopped == true)
                AttachRoom();
            if (_booth?.HasStopped == true)
                AttachBooth();
        }
        PassOn();
    }

    private void Fail(string why, long now)
    {
        Refusal = why;
        State = MicrophoneState.Waiting;
        _retryAt = now + RetryMs;
    }

    /// <summary>The outputs' volumes and the limiter's ceiling, to the native code: it follows them smoothly.</summary>
    private void PassOn()
    {
        _room?.Set(_mix.Main.Volume, Ceiling);
        _booth?.Set(_mix.Booth.Volume, Ceiling);
    }

    // ── The outputs: MixEngine opens and closes them ─────────────────────────────────────────

    /// <summary>Onto the speakers and the booth, as they are now, and the music dipped or not as it should be.</summary>
    internal void Attach()
    {
        AttachRoom();
        AttachBooth();
    }

    private void AttachRoom()
    {
        _room?.Dispose();
        _room = Output(_mix.Main, leftOnly: _mix.IsSplit);
        Dip(slowly: false);
    }

    internal void AttachBooth()
    {
        _booth?.Dispose();
        _booth = Output(_mix.Booth, leftOnly: false);
        Dip(slowly: false);
    }

    private MicrophoneOutput? Output(OutputBus bus, bool leftOnly)
    {
        if (_input is not { } input || (bus.IsOffline && !_mix.IsOffline) || bus.IsExclusive)
            return null;
        try
        {
            var output = new MicrophoneOutput(_mix.Engine, input, bus.Device, leftOnly);
            output.Set(bus.Volume, Ceiling);
            return output;
        }
        catch (AudioException)
        {
            return null;   // the music plays on without it
        }
    }

    /// <summary>Off the outputs, before they close.</summary>
    internal void Detach()
    {
        _room?.Dispose();
        _room = null;
        DetachBooth();
    }

    internal void DetachBooth()
    {
        _booth?.Dispose();
        _booth = null;
    }

    /// <summary>The microphone as the room gets it, for tests to pull (offline).</summary>
    internal MicrophoneOutput? Room => _room;

    /// <summary>The same, in the booth.</summary>
    internal MicrophoneOutput? Booth => _booth;

    /// <summary>
    /// The music under the microphone, or back. On the mixes' playback volume, which BASS applies
    /// as they're played rather than as they're mixed ahead (split with the headphones, the
    /// speakers' mix is itself mixed ahead, so there it's as late as the buffer).
    /// </summary>
    private void Dip(bool slowly)
    {
        if (slowly && _dipped == _isOn)
            return;
        _dipped = _isOn;
        float gain = _isOn ? DipGain : 1;
        foreach (OutputBus bus in (OutputBus[])[_mix.Main, _mix.Booth])
        {
            if (slowly)
                Bass.ChannelSlideAttribute(bus.Handle, ChannelAttribute.Volume, gain, _isOn ? DipMs : BackMs);
            else
                Bass.ChannelSetAttribute(bus.Handle, ChannelAttribute.Volume, gain);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        Close();
        _disposed = true;
        // The input let go of before BASS is. It may never have opened (it isn't plugged in), and
        // Wait would throw that again here, as GZJam closes (#567); WaitAny only waits.
        Task.WaitAny([_work], TimeSpan.FromSeconds(3));
    }
}

/// <summary>An input that's open, writing what it hears into native memory (gz_mic).</summary>
internal sealed unsafe class MicrophoneInput : IDisposable
{
    /// <summary>How often BASS hands over what it's recorded: the least that's reliable everywhere.</summary>
    internal const int EveryMs = 10;

    private readonly int? _device;
    private int _recording;
    private int _written;
    private long _writtenAt;

    /// <summary>One with nothing recording into it: tests <see cref="Feed"/> it.</summary>
    internal MicrophoneInput(int rate, int channels = 1)
    {
        Rate = rate;
        Mic = NativeDsp.NewMic(channels);
    }

    private MicrophoneInput(int device, int rate, int channels) : this(rate, channels) => _device = device;

    internal static MicrophoneInput Open(AudioDevicePreference preference)
    {
        var devices = InputDevices.List();
        AudioDevice device = AudioEngine.Find(devices, preference) ?? throw AudioException.Because(Errors.Device, InputDevices.Why(Errors.Device));
        if (!Bass.RecordInit(device.Index) && Bass.LastError != Errors.Already)
            throw AudioException.Because(Bass.LastError, InputDevices.Why(Bass.LastError));
        Bass.CurrentRecordingDevice = device.Index;
        int rate = InputDevices.RateFor(Bass.RecordGetInfo(out var info) ? info.Frequency : 0);
        MicrophoneInput? input = null;
        foreach (int channels in (int[])[2, 1])   // some give one side only
        {
            input = new MicrophoneInput(device.Index, rate, channels);
            input._recording = NativeDsp.RecordMic(rate, channels, EveryMs, input.Mic);
            if (input._recording != 0)
                return input;
            Errors error = Bass.LastError;
            NativeDsp.Free(input.Mic);
            if (error == Errors.SampleFormat && channels == 2)
                continue;
            Bass.CurrentRecordingDevice = device.Index;
            Bass.RecordFree();
            throw AudioException.Because(error, InputDevices.Why(error));
        }
        throw new UnreachableException();
    }

    internal int Rate { get; }
    internal NativeDsp.Mic* Mic { get; }

    internal void SetOpen(bool open) => Volatile.Write(ref Mic->Open, open ? 1 : 0);
    internal void SetLevel(float level) => Volatile.Write(ref Mic->Level, level);
    internal float TakePeak() => Interlocked.Exchange(ref Mic->Peak, 0);

    /// <summary>Stopped by itself, or nothing has come from it for <paramref name="silentMs"/>.</summary>
    internal bool HasEnded(long now, int silentMs)
    {
        if (_ended)
            return true;
        if (_recording == 0)
            return false;   // a test's
        int written = Volatile.Read(ref Mic->Written);
        if (written != _written || _writtenAt == 0)
            (_written, _writtenAt) = (written, now);
        return Bass.ChannelIsActive(_recording) == PlaybackState.Stopped || now - _writtenAt > silentMs;
    }

    private bool _ended;

    /// <summary>Tests: as if it were unplugged.</summary>
    internal void End() => _ended = true;

    /// <summary>Tests: sound as BASS would hand it over.</summary>
    internal void Feed(ReadOnlySpan<float> samples)
    {
        fixed (float* at = samples)
            NativeDsp.FeedMic(at, samples.Length * sizeof(float), Mic);
    }

    public void Dispose()
    {
        if (_recording != 0)
        {
            Bass.ChannelStop(_recording);   // waits for the native code to be done with it
            _recording = 0;
        }
        if (_device is { } device && Bass.RecordGetDeviceInfo(device, out var info) && info.IsInitialized)
        {
            Bass.CurrentRecordingDevice = device;
            Bass.RecordFree();
        }
        NativeDsp.Free(Mic);
    }
}

/// <summary>
/// The microphone's own stream on one output (gz_mic_out). On Windows it's played beside BASS's
/// own, straight to Windows (WASAPI, shared): BASS keeps a device buffer of 80 ms at Normal, and
/// more goes by on the way, which is right for music and too late for a voice. Elsewhere, and on
/// an output that follows Windows' own choice, BASS plays it with no buffer beyond the device's.
/// </summary>
internal sealed unsafe class MicrophoneOutput : IDisposable
{
    /// <summary>What Windows is asked to hold; it takes its sound 10 ms at a time.</summary>
    private const float WindowsBufferSeconds = 0.02f;

    private readonly NativeDsp.MicOut* _out;
    private readonly int _stream;
    private readonly int _mixer;     // Windows: to the output's own rate and channels
    private readonly int? _wasapi;   // Windows: BASSWASAPI's device, ours to free

    /// <param name="device">Where it plays; null for one tests pull.</param>
    internal MicrophoneOutput(AudioEngine engine, MicrophoneInput input, AudioDevice? device, bool leftOnly)
    {
        _out = NativeDsp.NewMicOut(input.Mic, input.Rate, leftOnly);
        try
        {
            if (device is null)
            {
                engine.UseNoSoundDevice();
                _stream = Stream(input, BassFlags.Decode);
                return;
            }
            if (OperatingSystem.IsWindows() && ExclusiveOutput.FindDevice(device.Driver) is { } wasapi
                && BassWasapi.GetDeviceInfo(wasapi, out WasapiDeviceInfo info) && info.MixChannels >= 2)
            {
                engine.UseNoSoundDevice();
                _stream = Stream(input, BassFlags.Decode);
                _mixer = BassMix.CreateMixerStream(info.MixFrequency, info.MixChannels, BassFlags.Float | BassFlags.Decode | BassFlags.MixerNonStop);
                if (_mixer != 0 && BassMix.MixerAddChannel(_mixer, _stream, BassFlags.MixerChanNoRampin)
                    // WASAPIPROC_BASS (-1): BASSWASAPI reads the mixer itself, on its own thread.
                    && BassWasapi.InitEx(wasapi, info.MixFrequency, info.MixChannels, WasapiInitFlags.Shared | WasapiInitFlags.EventDriven,
                        WindowsBufferSeconds, 0, new IntPtr(-1), new IntPtr(_mixer)))
                {
                    _wasapi = wasapi;
                    if (BassWasapi.Start())
                    {
                        DeviceDelay = TimeSpan.FromSeconds(BassWasapi.GetInfo(out WasapiInfo opened) && opened.BufferLength > 0
                            ? opened.BufferLength / (double)(opened.Frequency * opened.Channels * sizeof(float))
                            : WindowsBufferSeconds);
                        return;
                    }
                    BassWasapi.Free();
                    _wasapi = null;
                }
                // Windows wouldn't: with the music's, then.
                if (_mixer != 0)
                    Bass.StreamFree(_mixer);
                _mixer = 0;
                Bass.StreamFree(_stream);
                _stream = 0;
            }
            Bass.CurrentDevice = device.Index;
            _stream = Stream(input, BassFlags.Default);
            // No buffer of its own: BASS asks for its sound as the output is mixed, and no sooner.
            if (!Bass.ChannelSetAttribute(_stream, ChannelAttribute.Buffer, 0) || !Bass.ChannelPlay(_stream))
                throw Refused();
            DeviceDelay = TimeSpan.FromMilliseconds(Bass.GetConfig(Configuration.DeviceBufferLength));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private int Stream(MicrophoneInput input, BassFlags flags) =>
        NativeDsp.StreamMic(input.Rate, flags, _out) is var stream and not 0 ? stream : throw Refused();

    private static AudioException Refused() => new("Could not put the microphone on an output", Bass.LastError);

    internal void Set(float volume, float ceiling)
    {
        Volatile.Write(ref _out->Volume, volume);
        Volatile.Write(ref _out->Ceiling, ceiling);
    }

    internal int Handle => _stream;
    internal int Gaps => Volatile.Read(ref _out->Gaps);
    internal TimeSpan Waiting(int rate) => TimeSpan.FromSeconds((double)Volatile.Read(ref _out->Waiting) / rate);

    /// <summary>What the output itself holds.</summary>
    internal TimeSpan DeviceDelay { get; }

    /// <summary>Straight to Windows, rather than with the music's stream.</summary>
    internal bool IsDirect => _wasapi is not null;

    /// <summary>Windows ended it: the output was unplugged, or its settings were changed.</summary>
    internal bool HasStopped
    {
        get
        {
            if (_wasapi is not { } device)
                return false;   // BASS starts its own again
            BassWasapi.CurrentDevice = device;
            return !BassWasapi.IsStarted;
        }
    }

    internal (float, bool) TakeLevel() =>
        (Interlocked.Exchange(ref _out->Peak, 0), Interlocked.Exchange(ref _out->Limited, 0) != 0);

    public void Dispose()
    {
        if (_wasapi is { } device)
        {
            BassWasapi.CurrentDevice = device;
            BassWasapi.Stop(true);
            BassWasapi.Free();
        }
        if (_mixer != 0)
            Bass.StreamFree(_mixer);
        if (_stream != 0)
            Bass.StreamFree(_stream);
        NativeDsp.Free(_out);
    }
}
