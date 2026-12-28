using CommunityToolkit.Mvvm.ComponentModel;
using GZJam.Audio;

namespace GZJam.App.ViewModels;

/// <summary>
/// The microphone or line input (#121): chosen in Settings › Sound, and once it is, a MIC key and
/// its level on the mixer. On, the DJ is in the speakers and the booth and the music dips under
/// them. It's always off when GZJam starts.
/// </summary>
public sealed partial class MicrophoneViewModel : ObservableObject
{
    /// <summary>A device number no input has: chosen, but not plugged in.</summary>
    private const int NotPluggedIn = -2;

    private static readonly AudioDevice NoInput = new(-1, "None", "", false);

    private readonly MainWindowViewModel _owner;
    private readonly MixEngine _mix;
    private readonly AppSettings _settings;
    private bool _listing;
    private int _gaps;

    public MicrophoneViewModel(MainWindowViewModel owner, MixEngine mix, AppSettings settings)
    {
        _owner = owner;
        _mix = mix;
        _settings = settings;
        Mic.Level = Gain(settings.MicrophoneLevel);
        Mic.DipDb = settings.MicrophoneDip;
        settings.MicrophoneDip = Mic.DipDb;
        Mic.Changed += (_, _) => OnChanged();
        Mic.Unplugged += (_, _) =>
        {
            Log.Error($"Microphone stopped (unplugged?): {Mic.Chosen?.Name}; waiting for it to come back");
            _owner.ShowNotice("The microphone was unplugged, so it's off.");
        };
        owner.Keys.Changed += (_, _) => OnPropertyChanged(nameof(KeyTip));
    }

    private Microphone Mic => _mix.Microphone;

    /// <summary>What there is to choose from; tests say.</summary>
    internal Func<IReadOnlyList<AudioDevice>> ListInputs { get; set; } = AudioEngine.GetInputDevices;

    // ── Settings › Sound ─────────────────────────────────────────────────────────────────────

    [ObservableProperty]
    public partial IReadOnlyList<AudioDevice> Devices { get; private set; } = [NoInput];

    [ObservableProperty]
    public partial AudioDevice? Device { get; set; } = NoInput;

    /// <summary>Lists the inputs again, with the one chosen even if it isn't there.</summary>
    internal void RefreshDevices()
    {
        _listing = true;
        var found = ListInputs();
        AudioDevice? chosen = _settings.MicrophoneDevice is { } saved
            ? AudioEngine.Find(found, saved) ?? new AudioDevice(NotPluggedIn, $"{saved.Name} (not plugged in)", saved.Driver, false)
            : null;
        Devices = [NoInput, .. chosen is { Index: NotPluggedIn } ? [chosen] : (AudioDevice[])[], .. found];
        Device = chosen ?? NoInput;
        _listing = false;
    }

    partial void OnDeviceChanged(AudioDevice? value)
    {
        if (!_listing && value is not null && value.Index != NotPluggedIn)
            Choose(value == NoInput ? null : value.Preference);
    }

    private void Choose(AudioDevicePreference? input)
    {
        _settings.MicrophoneDevice = input;
        Log.Info($"Microphone or line input: {input?.Name ?? "none"}");
        Open(input);
        // The speakers are GZJam's alone, or shared so the microphone can be added to them: opened
        // again if that changes.
        if (_mix is { IsOffline: false, ExclusiveSpeakers: true, Main.Device: not null } && _mix.SpeakersAreExclusive == IsChosen)
            _owner.SetOutputs(_mix.Main.Device, _mix.Cue.Device, _mix.Booth.Device, remember: false);
    }

    /// <summary>Opens the input chosen last time, off until the MIC key is pressed.</summary>
    internal void Start() => Open(_settings.MicrophoneDevice);

    private void Open(AudioDevicePreference? input)
    {
        Mic.Choose(input);
        OnChanged();
    }

    /// <summary>One is chosen, plugged in or not: the mixer has its key and level.</summary>
    public bool IsChosen => Mic.Chosen is not null;

    /// <summary>Exclusive mode is on, and can't be used with a microphone: Settings says so under it.</summary>
    public bool HoldsOffExclusive => IsChosen && _settings.ExclusiveSpeakers;

    internal void ExclusiveChanged() => OnPropertyChanged(nameof(HoldsOffExclusive));

    /// <summary>Why it can't be used now, or null.</summary>
    public string? Problem => Mic is { State: MicrophoneState.Waiting, Refusal: { } why }
        ? $"It isn't open: {why}. GZJam keeps trying."
        : null;

    /// <summary>How late the room hears it, to the nearest 10 ms, or what it's for until that's known.</summary>
    public string About
    {
        get
        {
            double late = Math.Round(Mic.Delay.TotalMilliseconds / 10) * 10;
            return late > 0
                ? $"Switch it on with MIC on the mixer. The room hears you about {late:0} ms late."
                : "Switch it on with MIC on the mixer.";
        }
    }

    public IReadOnlyList<Choice<int>> DipChoices { get; } =
    [
        new(-6, "A little · −6 dB"),
        new(-12, "Well down · −12 dB"),
        new(-18, "Far down · −18 dB"),
    ];

    public Choice<int> DipChoice
    {
        get => DipChoices.FirstOrDefault(c => c.Value == _settings.MicrophoneDip) ?? DipChoices[1];
        set
        {
            if (value is null || value.Value == _settings.MicrophoneDip)
                return;
            _settings.MicrophoneDip = Mic.DipDb = value.Value;
            OnPropertyChanged();
        }
    }

    // ── The mixer ────────────────────────────────────────────────────────────────────────────

    /// <summary>The MIC key: in the room, or not.</summary>
    public bool IsOn
    {
        get => Mic.IsOn;
        set
        {
            if (value == Mic.IsOn)
                return;
            Mic.IsOn = value;
            if (Mic.IsOn == value)
                Log.Info($"Microphone {(value ? "on" : "off")}");
            OnPropertyChanged();
            OnPropertyChanged(nameof(KeyTip));
        }
    }

    /// <summary>It's open, so MIC works.</summary>
    public bool IsReady => Mic.State == MicrophoneState.Ready;

    /// <summary>The key on the keyboard: MIC on or off, or what's in the way.</summary>
    public void Toggle()
    {
        if (!IsChosen)
            _owner.ShowNotice("Choose a microphone in Settings › Sound first.");
        else if (!IsReady)
            _owner.ShowNotice(Problem ?? "The microphone is still opening.");
        else
            IsOn = !IsOn;
    }

    public string KeyTip => !IsReady ? $"Microphone: {Problem ?? "opening…"}"
        : (IsOn ? "The microphone is on: the room hears it, and the music is down. Press to switch it off."
            : "Microphone: puts you in the speakers and the booth, with the music down while it's on") + _owner.Keys.Tip(new(KeyCommand.Microphone));

    /// <summary>Its level, 0-100: 50 as it comes in, 100 four times that (+12 dB).</summary>
    public double Level
    {
        get => _settings.MicrophoneLevel;
        set
        {
            value = Math.Clamp(Math.Round(value), 0, 100);
            if (value == _settings.MicrophoneLevel)
                return;
            _settings.MicrophoneLevel = value;
            Mic.Level = Gain(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(Fader));
            OnPropertyChanged(nameof(LevelText));
            OnPropertyChanged(nameof(LevelTip));
        }
    }

    /// <summary>The level as 0-1, for the fader.</summary>
    public double Fader
    {
        get => Level / 100;
        set => Level = value * 100;
    }

    private static float Gain(double percent) => (float)(Microphone.MaxLevel * Math.Pow(Math.Clamp(percent, 0, 100) / 100, 2));

    public string LevelText
    {
        get
        {
            if (Level <= 0)
                return "off";
            double db = 20 * Math.Log10(Gain(Level));
            return Math.Abs(db) < 0.05 ? "0 dB" : $"{(db < 0 ? "−" : "+")}{Math.Abs(db):0.#} dB";
        }
    }

    public string LevelTip => $"Microphone level: {LevelText}. The bar under it moves as you speak, with MIC on or off.";

    /// <summary>What's coming in, along a meter: on or off, so the DJ can see it's alive.</summary>
    [ObservableProperty]
    public partial double InputLevel { get; private set; }

    /// <summary>On every playback tick.</summary>
    internal void Update()
    {
        if (!IsChosen)
        {
            if (InputLevel > 0)
                InputLevel = 0;
            return;
        }
        InputLevel = Math.Max(Controls.LevelMeter.FromPeak(Mic.TakeInputLevel()), InputLevel - Controls.LevelMeter.Fall);
        if (Mic.Gaps is var gaps && gaps != _gaps)
        {
            // A few as it finds how much to keep in hand are usual; one now and then on a night isn't.
            if (gaps > _gaps && gaps > 5)
                Log.Info($"The microphone ran out of sound for a moment ({gaps} times since it opened)");
            _gaps = gaps;
        }
    }

    private MicrophoneState _state;

    private void OnChanged()
    {
        if (Mic.State != _state)
        {
            _state = Mic.State;
            if (_state == MicrophoneState.Ready)
                Log.Info($"Microphone open: {Mic.Chosen?.Name}, about {Mic.Delay.TotalMilliseconds:0} ms late");
            else if (_state == MicrophoneState.Waiting)
                Log.Info($"Microphone not open: {Mic.Refusal}");
        }
        OnPropertyChanged(string.Empty);   // all of it
    }
}
