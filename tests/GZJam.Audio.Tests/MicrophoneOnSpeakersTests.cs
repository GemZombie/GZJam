using System.Diagnostics;
using System.Runtime.InteropServices;
using GZJam.Testing;
using ManagedBass;
using ManagedBass.Mix;
using ManagedBass.Wasapi;

namespace GZJam.Audio.Tests;

/// <summary>
/// How soon the room hears a microphone (#121), and the music dip, on this computer's real
/// speakers: sounds far too quiet to hear, found again in what Windows is playing. No microphone
/// is opened. Windows only (nothing else gives back what it plays), and not on CI.
/// </summary>
[Collection("BASS")]
public sealed class MicrophoneOnSpeakersTests : IDisposable
{
    private const int Rate = 48000;
    private const float Quiet = 0.002f;   // -54 dB
    private readonly AudioEngine _engine = new();
    private readonly MixEngine _mix;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private MicrophoneInput? _input;

    public MicrophoneOnSpeakersTests() => _mix = new MixEngine(_engine);

    public void Dispose()
    {
        _mix.Dispose();
        _engine.Dispose();
    }

    /// <summary>The loudest sample Windows played in each millisecond, by when it was handed back (some 20 ms after).</summary>
    private sealed class Listener : IDisposable
    {
        private readonly int _device = -1;
        private readonly WasapiProcedure _heard;
        private bool _closed;

        public List<(double At, float Peak)> Heard { get; } = [];

        public Listener(AudioDevice device, Stopwatch clock)
        {
            WasapiDeviceInfo info = default;
            for (int i = 0; BassWasapi.GetDeviceInfo(i, out WasapiDeviceInfo each); i++)
            {
                if (each.IsLoopback && each.IsEnabled && each.Name.StartsWith(device.Name, StringComparison.Ordinal))
                    (_device, info) = (i, each);
            }
            _heard = (data, length, _) =>
            {
                double end = clock.Elapsed.TotalMilliseconds;
                var sound = new float[length / sizeof(float)];
                Marshal.Copy(data, sound, 0, sound.Length);
                int each = info.MixFrequency / 1000 * info.MixChannels, pieces = sound.Length / each;
                for (int p = 0; p < pieces; p++)
                {
                    float peak = 0;
                    foreach (float x in sound.AsSpan(p * each, each))
                        peak = Math.Max(peak, Math.Abs(x));
                    Heard.Add((end - (pieces - p), peak));
                }
                return 1;
            };
            Assert.SkipWhen(_device < 0, "Windows gives back nothing of what it plays here");
            Assert.True(BassWasapi.Init(_device, info.MixFrequency, info.MixChannels, WasapiInitFlags.Shared, 0.05f, 0.003f, _heard), Bass.LastError.ToString());
            Assert.True(BassWasapi.Start());
        }

        public void Dispose()
        {
            if (_closed)
                return;
            _closed = true;
            BassWasapi.CurrentDevice = _device;
            BassWasapi.Free();   // it's been called for the last time
            GC.KeepAlive(_heard);
        }
    }

    private async Task<AudioDevice> Open(SoundBuffer buffer)
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows() || TestMachine.IsCi, TestMachine.NeedsRealSpeakers);
        AudioDevice? device = _engine.GetDefaultDevice();
        Assert.SkipWhen(device is null, TestMachine.NeedsRealSpeakers);
        _engine.Buffer = buffer;
        _mix.SetOutputs(device, null);
        _mix.Microphone.OpenInput = _ => _input = new MicrophoneInput(Rate);
        _mix.Microphone.Choose(new AudioDevicePreference("Test", "test"));
        await Pass(() => _mix.Microphone.State == MicrophoneState.Ready);
        Assert.True(_mix.Microphone.Room!.IsDirect);
        return device!;
    }

    private async Task Pass(Func<bool> until)
    {
        while (!until())
        {
            await Task.Delay(15, TestContext.Current.CancellationToken);
            _mix.Update();
        }
    }

    [Theory]
    [InlineData(SoundBuffer.Normal)]
    [InlineData(SoundBuffer.Highest)]
    public async Task A_voice_is_heard_at_once_however_much_of_the_music_is_kept_ready(SoundBuffer buffer)
    {
        AudioDevice device = await Open(buffer);
        _mix.Microphone.IsOn = true;
        using var listener = new Listener(device, _clock);

        // Silence with a click every half second, as it would come from a microphone.
        var spoken = new List<double>();
        double from = _clock.Elapsed.TotalMilliseconds;
        var speaking = new Thread(() =>
        {
            long given = 0;
            while (_clock.Elapsed.TotalMilliseconds - from < 4000)
            {
                long due = (long)((_clock.Elapsed.TotalMilliseconds - from) * Rate / 1000) / 480 * 480;
                for (; given < due; given += 480)
                {
                    var block = new float[480];
                    if (given % 24000 == 0 && given > 24000)
                    {
                        block.AsSpan(0, 48).Fill(Quiet);
                        spoken.Add(from + given * 1000.0 / Rate);
                    }
                    _input!.Feed(block);
                }
                Thread.Sleep(2);
            }
        }) { IsBackground = true, Priority = ThreadPriority.Highest };
        speaking.Start();
        await Pass(() => !speaking.IsAlive);
        listener.Dispose();

        var clicks = listener.Heard.Where(h => h.Peak > Quiet / 4).Select(h => h.At).ToList();
        Assert.SkipWhen(clicks.Count == 0, "Windows gave back nothing of what it played");
        var delays = spoken.Select(s => clicks.FirstOrDefault(c => c > s) - s).Where(d => d is > 0 and < 450).Order().ToList();
        double typical = delays[delays.Count / 2];
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{buffer}: heard after {typical:0} ms ({delays[0]:0} to {delays[^1]:0}, {delays.Count} clicks), said to be {_mix.Microphone.Delay.TotalMilliseconds:0} ms; ran out {_mix.Microphone.Gaps} times");
        Assert.InRange(typical, 5, 150);
        Assert.InRange(_mix.Microphone.Gaps, 0, 6);
    }

    [Fact]
    public async Task The_music_gets_out_of_the_way_at_once_too()
    {
        AudioDevice device = await Open(SoundBuffer.Highest);   // a second of music ready
        double phase = 0;
        StreamProcedure tone = (_, data, length, _) =>
        {
            var sound = new float[length / sizeof(float)];
            for (int i = 0; i < sound.Length; i += 2, phase += 2 * Math.PI * 1000 / Rate)
                sound[i] = sound[i + 1] = Quiet * (float)Math.Sin(phase);
            Marshal.Copy(sound, 0, data, sound.Length);
            return length;
        };
        int music = Bass.CreateStream(Rate, 2, BassFlags.Float | BassFlags.Decode, tone);
        Assert.True(BassMix.MixerAddChannel(_mix.Main.Handle, music, BassFlags.Default));
        using var listener = new Listener(device, _clock);
        double start = _clock.Elapsed.TotalMilliseconds;
        await Pass(() => _clock.Elapsed.TotalMilliseconds - start > 1800);
        double on = _clock.Elapsed.TotalMilliseconds;
        _mix.Microphone.IsOn = true;
        await Pass(() => _clock.Elapsed.TotalMilliseconds - on > 1200);
        double off = _clock.Elapsed.TotalMilliseconds;
        _mix.Microphone.IsOn = false;
        await Pass(() => _clock.Elapsed.TotalMilliseconds - off > 1800);
        listener.Dispose();
        Bass.StreamFree(music);
        GC.KeepAlive(tone);

        float Loudness(double at) => listener.Heard.Where(h => h.At >= at && h.At < at + 50).Select(h => h.Peak).DefaultIfEmpty().Max();
        float before = Loudness(on - 100);
        Assert.SkipWhen(before < Quiet / 2, "Windows gave back nothing of what it played");
        double down = listener.Heard.First(h => h.At > on && Loudness(h.At) < before * 0.3).At - on;
        double back = listener.Heard.First(h => h.At > off && Loudness(h.At) > before * 0.95).At - off;
        TestContext.Current.TestOutputHelper?.WriteLine($"Down after {down:0} ms, back after {back:0} ms; {Loudness(off - 100) / before:0.00} under it");
        Assert.InRange(Loudness(off - 100) / before, 0.23, 0.27);
        Assert.InRange(down, Microphone.DipMs / 2, 450);
        Assert.InRange(back, Microphone.BackMs / 2, 1300);
    }
}
