using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using GZJam.App.ViewModels;
using GZJam.App.Views;
using GZJam.Audio;
using ManagedBass;

namespace GZJam.App.Tests;

/// <summary>The MIC key, its level and its settings (#121), with a microphone of the test's own.</summary>
public class MicrophoneAppTests
{
    private const int Rate = 48000;
    private static readonly AudioDevice Usb = new(4, "USB microphone", "usb", false), LineIn = new(5, "Line In (Sound card)", "line", false);

    private sealed class Table
    {
        public MicrophoneInput? Input;
        public bool PluggedIn = true;
    }

    private static AppHarness Start(out Table table, bool chosen = true, Action<AppSettings>? change = null)
    {
        var settings = new AppSettings { MatchLoudness = false, OnAirPause = OnAirPause.Tap, MicrophoneDevice = chosen ? Usb.Preference : null };
        change?.Invoke(settings);
        var app = new AppHarness(settings: settings, start: false);
        var made = table = new Table();
        app.ViewModel.Microphone!.ListInputs = () => made.PluggedIn ? [Usb, LineIn] : [LineIn];
        app.Mix.Microphone.OpenInput = _ => made.PluggedIn
            ? made.Input = new MicrophoneInput(Rate)
            : throw AudioException.Because(Errors.Device, "it isn't plugged in");
        app.Start();
        if (chosen)
            WaitForMicrophone(app, made.PluggedIn ? MicrophoneState.Ready : MicrophoneState.Waiting);
        return app;
    }

    private static void WaitForMicrophone(AppHarness app, MicrophoneState state)
    {
        AppHarness.WaitFor(() =>
        {
            app.ViewModel.Tick();
            return app.Mix.Microphone.State == state;
        }, TimeSpan.FromSeconds(10));
        AppHarness.SettleIdle();
    }

    private static void Speak(AppHarness app, Table table, float level = 0.4f)
    {
        for (int block = 0; block < 60; block++)
        {
            table.Input!.Feed([.. Enumerable.Range(0, Rate / 100).Select(i => level * (float)Math.Sin(2 * Math.PI * 200 * i / Rate))]);
            var heard = new float[Rate / 100 * 2];
            Bass.ChannelGetData(app.Mix.Microphone.Room!.Handle, heard, (heard.Length * sizeof(float)) | (int)DataFlags.Float);
        }
        app.ViewModel.Tick();
        AppHarness.SettleIdle();
    }

    private static T Find<T>(AppHarness app, string name) where T : Control => app.Window.FindControl<T>(name)!;

    private static void Click(AppHarness app, Control control)
    {
        Point at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), app.Window)!.Value;
        app.Window.MouseDown(at, MouseButton.Left);
        app.Window.MouseUp(at, MouseButton.Left);
        AppHarness.SettleIdle();
    }

    private static void PressTalkKey(AppHarness app)
    {
        app.Window.KeyPress(Key.T, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control, PhysicalKey.T, null);
        AppHarness.SettleIdle();
    }

    [AvaloniaFact]
    public void None_is_chosen_at_first_and_the_mixer_is_as_it_was()
    {
        using var app = Start(out _, chosen: false);
        Assert.False(Find<Control>(app, "MicrophoneRow").IsVisible);
        Assert.False(Find<Control>(app, "MicrophoneTopKey").IsVisible);
        PressTalkKey(app);
        Assert.Equal("Choose a microphone in Settings › Sound first.", app.ViewModel.Notice);
        Assert.Equal(MicrophoneState.None, app.Mix.Microphone.State);
    }

    [AvaloniaFact]
    public void The_MIC_key_puts_the_DJ_in_the_room_and_takes_them_out_again()
    {
        using var app = Start(out Table table);
        var key = Find<ToggleButton>(app, "MicrophoneKey");
        Assert.True(key.IsEffectivelyVisible);
        Assert.False(app.Mix.Microphone.IsOn);   // never on by itself

        Click(app, key);
        Assert.True(app.Mix.Microphone.IsOn);
        Speak(app, table);
        Assert.InRange(app.ViewModel.Mixer!.LevelLeft, 0.3, 1);   // the speakers' meter shows it
        app.Screenshot("mic-1-on");

        PressTalkKey(app);
        AppHarness.SettleIdle();
        Assert.False(app.Mix.Microphone.IsOn);
        Assert.False(key.IsChecked);
        Speak(app, table);
        Assert.InRange(app.ViewModel.Microphone!.InputLevel, 0.3, 1);   // off, its own bar still moves
    }

    [AvaloniaFact]
    public void Its_level_is_kept_and_so_is_how_far_the_music_dips()
    {
        using var app = Start(out _);
        var mic = app.ViewModel.Microphone!;
        Assert.Equal("0 dB", mic.LevelText);
        Assert.Equal(1, app.Mix.Microphone.Level, 0.001);
        Find<GZJam.App.Controls.CrossfaderControl>(app, "MicrophoneFader").Value = 1;
        Assert.Equal("+12 dB", mic.LevelText);
        Assert.Equal(4, app.Mix.Microphone.Level, 0.001);
        Assert.Equal(100, app.Settings.MicrophoneLevel);
        mic.DipChoice = mic.DipChoices[2];
        Assert.Equal(-18, app.Settings.MicrophoneDip);
        Assert.Equal(-18, app.Mix.Microphone.DipDb);
    }

    [AvaloniaFact]
    public void Chosen_in_Settings_it_is_on_the_mixer_and_None_takes_it_off()
    {
        using var app = Start(out Table table, chosen: false);
        app.Window.OpenSettings();
        AppHarness.SettleIdle();
        var mic = app.ViewModel.Microphone!;
        Assert.Equal(["None", "USB microphone", "Line In (Sound card)"], mic.Devices.Select(d => d.Name));
        mic.Device = Usb;
        Assert.Equal(Usb.Preference, app.Settings.MicrophoneDevice);
        WaitForMicrophone(app, MicrophoneState.Ready);
        Speak(app, table);
        app.Window.GetVisualDescendants().OfType<Control>().First(c => c.Name == "MicrophoneSection").BringIntoView();
        AppHarness.SettleIdle();
        app.Screenshot("mic-2-settings");
        Assert.True(Find<Control>(app, "MicrophoneRow").IsVisible);

        mic.Device = mic.Devices[0];
        Assert.Null(app.Settings.MicrophoneDevice);
        Assert.False(Find<Control>(app, "MicrophoneRow").IsVisible);
    }

    [AvaloniaFact]
    public void Not_plugged_in_the_key_says_so_and_it_comes_by_itself()
    {
        using var app = Start(out Table table, change: _ => { });
        Find<ToggleButton>(app, "MicrophoneKey").IsChecked = true;
        table.PluggedIn = false;
        table.Input!.End();
        WaitForMicrophone(app, MicrophoneState.Waiting);
        var mic = app.ViewModel.Microphone!;
        Assert.Equal("The microphone was unplugged, so it's off.", app.ViewModel.Notice);
        Assert.False(Find<ToggleButton>(app, "MicrophoneKey").IsEffectivelyEnabled);
        Assert.False(mic.IsOn);
        Assert.Contains("it isn't plugged in", mic.KeyTip);
        app.ViewModel.Settings.RefreshDevices();
        Assert.Equal("USB microphone (not plugged in)", mic.Device!.Name);
        Assert.Equal(Usb.Preference, app.Settings.MicrophoneDevice);   // still the choice

        table.PluggedIn = true;
        WaitForMicrophone(app, MicrophoneState.Ready);
        Assert.False(mic.IsOn);
        Assert.True(Find<ToggleButton>(app, "MicrophoneKey").IsEffectivelyEnabled);
    }

    /// <summary>However the decks are, a MIC key is in sight, whole, and nothing else on the mixer is pushed out.</summary>
    [AvaloniaTheory]
    [InlineData(2, 0, false)]
    [InlineData(2, 1, false)]
    [InlineData(2, 2, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 1, false)]
    [InlineData(4, 0, false)]
    [InlineData(4, 1, false)]
    [InlineData(2, 0, true)]
    [InlineData(2, 1, true)]
    [InlineData(2, 2, true)]
    [InlineData(4, 0, true)]
    [InlineData(4, 1, true)]
    public void The_key_is_in_reach_in_every_layout(int decks, int size, bool touch)
    {
        using var app = Start(out _, change: s => { s.DeckCount = decks; s.TouchMode = touch; });
        app.ViewModel.SetDeckSizeCommand.Execute((DeckSize)size);
        AppHarness.SettleIdle(100);
        app.Screenshot($"mic-layout-{decks}-{size}{(touch ? "-touch" : "")}");
        string[] keys = ["MicrophoneKey", "MicrophoneCompactKey", "MicrophoneTopKey"];
        Assert.Equal([keys[size]], keys.Where(k => Find<Control>(app, k).IsEffectivelyVisible));
        Click(app, Find<Control>(app, keys[size]));
        Assert.True(app.Mix.Microphone.IsOn);
        if (size == 2)
            return;

        var panel = Find<Border>(app, "MixerPanel");
        string[] parts = [keys[size], .. size == 1
            ? (string[])["CompactMainFader", "CompactLimitLed", "CompactMeter", "CompactCueFader", "RoomEqCompactKey"]
            : ["MicrophoneFader", "MainVolumeFader", "CueVolumeFader", "PhonesMixFader", "RoomEqKey"],
            .. decks == 1 ? (string[])[] : ["Crossfader", "LeftSideButton", "RightSideButton"]];
        var places = parts.ToDictionary(p => p, p =>
        {
            var part = Find<Control>(app, p);
            return new Rect(part.TranslatePoint(default, panel)!.Value, part.Bounds.Size);
        });
        // (By a hair, the boxes of a compact crossfader and PHONES overlap in touch mode, not what is drawn.)
        foreach (var (part, at) in places)
        {
            Assert.True(at.Height > 0 && at.Y >= 0 && at.Bottom <= panel.Bounds.Height + 0.5 && at.Right <= panel.Bounds.Width + 0.5, $"{part}: {at} in {panel.Bounds.Size}");
            foreach (var (other, there) in places.Where(o => o.Key != part))
                Assert.False(at.Deflate(2).Intersects(there.Deflate(2)), $"{part} {at} is over {other} {there}");
        }
    }
}
