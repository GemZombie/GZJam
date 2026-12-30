using ManagedBass;

namespace GZJam.Audio.Tests;

/// <summary>
/// The microphone or line input (#121). Tests hand it sound as BASS would, and pull each output:
/// no real microphone is ever opened.
/// </summary>
[Collection("BASS")]
public sealed class MicrophoneTests : IDisposable
{
    private const int Rate = 48000;
    private static readonly AudioDevicePreference Usb = new("USB microphone", "usb");

    private readonly AudioEngine _engine = new();
    private readonly MixEngine _mix;
    private MicrophoneInput? _input;
    private bool _pluggedIn = true;
    private long _now = 1_000_000;

    public MicrophoneTests()
    {
        _mix = new MixEngine(_engine, offline: true);
        _mix.Microphone.OpenInput = _ => _pluggedIn
            ? _input = new MicrophoneInput(Rate)
            : throw AudioException.Because(Errors.Device, "it isn't plugged in");
    }

    private Microphone Mic => _mix.Microphone;

    public void Dispose()
    {
        _mix.Dispose();
        _engine.Dispose();
    }

    private async Task Choose()
    {
        Mic.Choose(Usb);
        Assert.Equal(MicrophoneState.Opening, Mic.State);
        await Until(() => Mic.State != MicrophoneState.Opening);
    }

    private async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 500 && !done(); i++)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
            Mic.Update(_now);
        }
        Assert.True(done());
    }

    private double _phase;

    private float[] Tone(int frames, float level)
    {
        var sound = new float[frames];
        for (int i = 0; i < frames; i++, _phase += 2 * Math.PI * 440 / Rate)
            sound[i] = level * (float)Math.Sin(_phase);
        return sound;
    }

    private static float[] Pull(MicrophoneOutput output, int frames)
    {
        var sound = new float[frames * 2];
        Assert.Equal(sound.Length * sizeof(float), Bass.ChannelGetData(output.Handle, sound, (sound.Length * sizeof(float)) | (int)DataFlags.Float));
        return sound;
    }

    /// <summary>Speaks for a while, 10 ms at a time, with each output taking its share; what the room and the booth got last.</summary>
    private (float[] Room, float[] Booth) Speak(float level, int blocks = 60)
    {
        float[] room = [], booth = [];
        for (int i = 0; i < blocks; i++)
        {
            _input!.Feed(Tone(Rate / 100, level));
            room = Pull(Mic.Room!, Rate / 100);
            booth = Pull(Mic.Booth!, Rate / 100);
        }
        return (room, booth);
    }

    private static float Peak(float[] sound, int? side = null) =>
        sound.Where((_, i) => side is null || i % 2 == side).Max(Math.Abs);

    /// <summary>
    /// Waits until the speakers' and the booth's music has got there and stopped sliding, so a
    /// check never reads it halfway on a busy machine (#543).
    /// </summary>
    private Task UntilSettled(Func<bool> there) => Until(() =>
        there()
        && !Bass.ChannelIsSliding(_mix.Main.Handle, ChannelAttribute.Volume)
        && !Bass.ChannelIsSliding(_mix.Booth.Handle, ChannelAttribute.Volume));

    private float GainOf(OutputBus bus) => (float)Bass.ChannelGetAttribute(bus.Handle, ChannelAttribute.Volume);

    [Fact]
    public async Task Off_it_is_silent_and_on_its_in_the_speakers_and_the_booth_at_their_volumes()
    {
        await Choose();
        Assert.Equal(MicrophoneState.Ready, Mic.State);
        Assert.False(Mic.IsOn);
        Assert.Equal(0, Peak(Speak(0.2f).Room));
        Assert.InRange(Mic.TakeInputLevel(), 0.19f, 0.21f);   // off, its light still shows it's alive

        _mix.Booth.Volume = 0.5f;
        Mic.IsOn = true;
        Mic.Update(_now);
        var (room, booth) = Speak(0.2f);
        Assert.InRange(Peak(room, 0), 0.19f, 0.21f);
        Assert.InRange(Peak(room, 1), 0.19f, 0.21f);
        Assert.InRange(Peak(booth), 0.09f, 0.11f);

        Mic.Level = 2;
        Assert.InRange(Peak(Speak(0.2f).Room), 0.38f, 0.42f);

        Mic.IsOn = false;
        Assert.Equal(0, Peak(Speak(0.2f).Room));
    }

    [Fact]
    public async Task It_opens_and_closes_without_a_click()
    {
        await Choose();
        Speak(0);
        var ones = Enumerable.Repeat(0.5f, Rate / 100).ToArray();
        float last = 0, step = 0;
        for (int i = 0; i < 100; i++)
        {
            Mic.IsOn = i is >= 20 and < 60;
            _input!.Feed(ones);
            foreach (float x in Pull(Mic.Room!, Rate / 100).Where((_, n) => n % 2 == 0))
                (last, step) = (x, Math.Max(step, Math.Abs(x - last)));
        }
        Assert.Equal(0, last);
        Assert.InRange(step, 0.00001f, 0.005f);
    }

    [Theory]
    [InlineData(-6)]
    [InlineData(-12)]
    [InlineData(-18)]
    public async Task A_shout_and_the_loudest_music_under_it_never_go_over_full_scale(int dip)
    {
        await Choose();
        Mic.DipDb = dip;
        Mic.Level = Microphone.MaxLevel;
        Mic.IsOn = true;
        Mic.Update(_now);
        float shout = Peak(Speak(1).Room);
        Assert.True(Mic.TakeRoomLevel().Limited);
        Assert.InRange(shout + OutputBus.Ceiling * Math.Pow(10, dip / 20.0), 0.9, 1);
    }

    [Fact]
    public async Task The_music_dips_under_it_in_the_speakers_and_the_booth_but_not_the_headphones()
    {
        await Choose();
        Mic.IsOn = true;
        await UntilSettled(() => GainOf(_mix.Main) < 0.26 && GainOf(_mix.Booth) < 0.26);
        Assert.Equal(0.251, GainOf(_mix.Main), 0.005);
        Assert.Equal(1, GainOf(_mix.Cue));
        Assert.Equal(GainOf(_mix.Main), Mic.MusicGain);

        // The booth opened again while it's on: still dipped, at once.
        _mix.Reopen(TableOutput.Booth, null);
        Assert.Equal(0.251, GainOf(_mix.Booth), 0.005);
        Assert.NotNull(Mic.Booth);

        Mic.DipDb = -6;
        await UntilSettled(() => GainOf(_mix.Main) > 0.4999);
        Assert.Equal(0.501, GainOf(_mix.Main), 0.005);

        Mic.IsOn = false;
        await Until(() => GainOf(_mix.Main) > 0.999 && GainOf(_mix.Booth) > 0.999);
    }

    [Fact]
    public async Task Unplugged_it_goes_off_and_the_music_comes_back_and_plugged_in_again_it_stays_off()
    {
        await Choose();
        int unplugged = 0;
        Mic.Unplugged += (_, _) => unplugged++;
        Mic.IsOn = true;
        _pluggedIn = false;
        _input!.End();
        Mic.Update(_now);
        Assert.Equal(1, unplugged);
        Assert.Equal(MicrophoneState.Waiting, Mic.State);
        Assert.Equal("it isn't plugged in", Mic.Refusal);
        Assert.False(Mic.IsOn);
        Mic.IsOn = true;
        Assert.False(Mic.IsOn);   // there's nothing to switch on
        await Until(() => GainOf(_mix.Main) > 0.999);

        _pluggedIn = true;
        _now += 2500;
        await Until(() => Mic.State == MicrophoneState.Ready);
        Assert.False(Mic.IsOn);
        Assert.Null(Mic.Refusal);

        Mic.Choose(null);
        Assert.Equal(MicrophoneState.None, Mic.State);
        Assert.Null(Mic.Room);
    }

    [Fact]
    public async Task Closing_with_the_input_not_plugged_in_is_no_error()
    {
        _pluggedIn = false;
        Mic.Choose(new AudioDevicePreference("Test", "test"));
        await Until(() => Mic.State == MicrophoneState.Waiting);
        Mic.Dispose();   // threw what kept the input from opening (#567)
    }

    [Fact]
    public async Task Split_with_the_headphones_its_on_the_rooms_side_only()
    {
        await Choose();
        using var left = new MicrophoneOutput(_engine, _input!, null, leftOnly: true);
        left.Set(1, 1);
        Mic.IsOn = true;
        float[] heard = [];
        for (int i = 0; i < 40; i++)
        {
            _input!.Feed(Tone(Rate / 100, 0.3f));
            heard = Pull(left, Rate / 100);
        }
        Assert.InRange(Peak(heard, 0), 0.29f, 0.31f);
        Assert.Equal(0, Peak(heard, 1));
    }

    [Fact]
    public async Task Held_up_it_picks_up_from_the_newest_rather_than_stay_late()
    {
        await Choose();
        Speak(0.1f);
        for (int i = 0; i < 40; i++)   // 400 ms the speakers never took
            _input!.Feed(Tone(Rate / 100, 0.1f));
        Pull(Mic.Room!, Rate / 100);
        Assert.InRange(Mic.Room!.Waiting(Rate).TotalMilliseconds, 0, 25);
        Assert.Equal(0, Mic.Gaps);
    }

    [Fact]
    public async Task Late_deliveries_are_a_gap_or_two_and_then_theres_more_in_hand()
    {
        await Choose();
        Speak(0.1f);
        void SpeakUnevenly(int blocks)
        {
            for (int i = 0; i < blocks; i++)
            {
                if (i % 4 == 3)   // 40 ms at a time, not 10
                    _input!.Feed(Tone(Rate / 25, 0.1f));
                Pull(Mic.Room!, Rate / 100);
            }
        }
        SpeakUnevenly(400);
        int gaps = Mic.Gaps;
        Assert.InRange(gaps, 1, 12);
        SpeakUnevenly(6000);   // a minute
        Assert.Equal(gaps, Mic.Gaps);
    }

    [Theory]
    [InlineData(481)]   // its clock 0.2% fast: twice what a poor one is
    [InlineData(480)]
    [InlineData(479)]
    public async Task Its_clock_and_the_speakers_never_quite_agree_and_it_neither_falls_behind_nor_runs_dry(int frames)
    {
        await Choose();
        Speak(0.1f);
        int gaps = Mic.Gaps;
        double late = 0;
        for (int i = 0; i < 30_000; i++)   // five minutes
        {
            _input!.Feed(Tone(i % 2 == 0 ? frames : 480, 0.1f));   // 0.1%
            Pull(Mic.Room!, 480);
            late = Math.Max(late, Mic.Room!.Waiting(Rate).TotalMilliseconds);
        }
        Assert.Equal(gaps, Mic.Gaps);
        Assert.InRange(late, 0, 30);
    }

    [Fact]
    public void Chosen_the_speakers_are_shared_so_its_voice_can_be_added_late()
    {
        _mix.ExclusiveSpeakers = true;
        var card = new AudioDevice(3, "Card", "card", false);
        Assert.Equal(OperatingSystem.IsWindows(), _mix.WantsExclusive(card));
        Mic.Choose(Usb);
        Assert.False(_mix.WantsExclusive(card));
    }

    [Theory]
    [InlineData("USB Audio CODEC: USB Audio", "pipewire", null)]
    [InlineData("Default", "default", "The desktop's usual input")]
    [InlineData("Something: else", "plughw", "Something: else")]
    public void Linux_inputs_are_named_plainly(string system, string driver, string? shown) =>
        Assert.Equal(shown, InputDevices.LinuxName(system, driver));
}
