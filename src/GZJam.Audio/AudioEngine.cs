using ManagedBass;
using ManagedBass.Fx;
using ManagedBass.Mix;

namespace GZJam.Audio;

/// <summary>
/// Owns BASS for the process: device enumeration and per-device initialization.
/// Create one instance at startup and dispose it on exit.
/// </summary>
public sealed class AudioEngine : IDisposable
{
    /// <summary>BASS device 0: decodes without producing output.</summary>
    internal const int NoSoundDevice = 0;

    private readonly HashSet<int> _initializedDevices = [];
    private readonly Lock _lock = new();   // analysis threads decode alongside the UI thread
    /// <summary>
    /// The device buffer BASS starts with, read before GZJam first changes it: BASS keeps one for
    /// the whole process, so a second engine would otherwise build on the first one's choice.
    /// </summary>
    private static readonly Lazy<int> s_systemDeviceBuffer = new(() => Bass.GetConfig(Configuration.DeviceBufferLength));

    private readonly int _systemDeviceBuffer;
    private SoundBuffer _buffer = SoundBuffer.Normal;
    private bool _reopenDevices;

    public AudioEngine()
    {
        // Touching the add-on versions forces bass_fx and bassmix to load alongside bass, so a
        // missing library fails here at startup rather than mid-set.
        FxVersion = BassFx.Version;
        MixVersion = BassMix.Version;
        BassVersion = Bass.Version;
        LoadFormatAddOns();

        Bass.Configure(Configuration.UpdatePeriod, 20);
        _systemDeviceBuffer = s_systemDeviceBuffer.Value;
        ApplyBuffers();
    }

    /// <summary>
    /// How much sound every output holds ready (#347): the more, the better it rides out a
    /// computer that's busy for a moment, and the later play and the crossfader are heard.
    /// Applies to outputs opened from now on; <see cref="MixEngine.SetOutputs"/> reopens the ones
    /// in use.
    /// </summary>
    public SoundBuffer Buffer
    {
        get => _buffer;
        set
        {
            if (value == _buffer)
                return;
            _buffer = value;
            ApplyBuffers();
            _reopenDevices = true;
        }
    }

    /// <summary>How much audio the exclusive speaker output (Windows) holds.</summary>
    internal float ExclusiveBufferSeconds => _buffer switch
    {
        SoundBuffer.Low => 0.15f,
        SoundBuffer.Normal => 0.25f,
        SoundBuffer.High => 0.4f,
        _ => 0.6f,
    };

    /// <summary>The mix BASS keeps ready ahead of each output, in ms: what play and the crossfader wait behind.</summary>
    internal static int PlaybackBufferMs(SoundBuffer buffer) => buffer switch
    {
        SoundBuffer.Low => 200,
        SoundBuffer.Normal => 350,
        SoundBuffer.High => 600,
        _ => 1000,
    };

    private void ApplyBuffers()
    {
        // Low is shorter than BASS's default (500 ms): the crossfader, seeking and the cue preview
        // respond at once. GZJam doesn't beatmatch or scratch, so more costs little.
        Bass.Configure(Configuration.PlaybackBufferLength, PlaybackBufferMs(_buffer));
        if (_systemDeviceBuffer > 0)   // Linux, and Windows' shared output: the device's own buffer
            Bass.Configure(Configuration.DeviceBufferLength, _buffer switch
            {
                SoundBuffer.Low => _systemDeviceBuffer,
                SoundBuffer.Normal => Math.Max(_systemDeviceBuffer * 2, 80),
                SoundBuffer.High => Math.Max(_systemDeviceBuffer * 3, 120),
                _ => Math.Max(_systemDeviceBuffer * 4, 200),
            });
    }

    public Version BassVersion { get; }
    public Version FxVersion { get; }
    public Version MixVersion { get; }

    /// <summary>
    /// un4seen's add-ons for the formats BASS doesn't play by itself (it plays MP3, MP2, OGG, WAV
    /// and AIFF), beside bass in the program's folder. AAC comes from the computer instead: Media
    /// Foundation on Windows, Core Audio on a Mac, which also plays ALAC, so there's no Mac build
    /// of bassalac. Linux has no AAC: the free add-on for it is GPL, which GZJam can't include.
    /// </summary>
    private static readonly string[] FormatAddOns = ["bassflac", "bassopus", "bassalac"];

    private static readonly Lock s_addOnsLock = new();
    private static List<string>? s_loadedAddOns;

    /// <summary>The format add-ons that loaded, e.g. "bassflac".</summary>
    public static IReadOnlyList<string> LoadedAddOns => s_loadedAddOns ?? [];

    /// <summary>Loads the add-ons once per process (BASS's plugins are process-wide).</summary>
    private static void LoadFormatAddOns()
    {
        lock (s_addOnsLock)
        {
            if (s_loadedAddOns is not null)
                return;
            s_loadedAddOns = [];
            foreach (string name in FormatAddOns)
            {
                string file = OperatingSystem.IsWindows() ? $"{name}.dll"
                    : OperatingSystem.IsMacOS() ? $"lib{name}.dylib"
                    : $"lib{name}.so";
                string path = Path.Combine(AppContext.BaseDirectory, file);
                if (File.Exists(path) && (Bass.PluginLoad(path) != 0 || Bass.LastError == Errors.Already))
                    s_loadedAddOns.Add(name);
            }
        }
    }

    /// <summary>
    /// Lists enabled output devices. BASS device 0 ("No sound") is skipped. On Linux, outputs get
    /// names that say what they are, and duplicates of others are left out (<see cref="LinuxOutputNames"/>).
    /// </summary>
    public IReadOnlyList<AudioDevice> GetOutputDevices()
    {
        var devices = new List<AudioDevice>();
        for (int i = 1; Bass.GetDeviceInfo(i, out DeviceInfo info); i++)
        {
            if (!info.IsEnabled || info.IsLoopback)
                continue;
            string driver = info.Driver ?? "";
            string? name = OperatingSystem.IsLinux()
                ? LinuxOutputNames.For(info.Name, driver, LinuxOutputNames.Describe)
                : info.Name;
            if (name is null)
                continue;
            devices.Add(new AudioDevice(i, Unique(name, devices), driver, info.IsDefault) { SystemName = info.Name });
        }
        return devices;
    }

    /// <summary>"Built-in: HDMI", then "Built-in: HDMI (2)", so two alike can be told apart.</summary>
    internal static string Unique(string name, List<AudioDevice> listed)
    {
        string unique = name;
        for (int n = 2; listed.Any(d => d.Name == unique); n++)
            unique = $"{name} ({n})";
        return unique;
    }

    /// <summary>
    /// Finds the current device matching a saved preference. Tries name and driver together,
    /// then name alone (Linux card numbers shift when USB devices move), then driver alone
    /// (Windows endpoint IDs survive a device rename).
    /// </summary>
    public AudioDevice? FindDevice(AudioDevicePreference? preference)
    {
        return preference is null ? null : Find(GetOutputDevices(), preference);
    }

    /// <summary>The microphones and line inputs there are (#121). Their numbers are their own, not the outputs'.</summary>
    public static IReadOnlyList<AudioDevice> GetInputDevices() => InputDevices.List();

    /// <summary>The one meant by <paramref name="preference"/>, as <see cref="FindDevice"/> looks.</summary>
    public static AudioDevice? Find(IReadOnlyList<AudioDevice> devices, AudioDevicePreference preference)
    {
        return devices.FirstOrDefault(d => d.Name == preference.Name && d.Driver == preference.Driver)
            ?? devices.FirstOrDefault(d => d.Name == preference.Name)
            ?? devices.FirstOrDefault(d => d.Driver.Length > 0 && d.Driver == preference.Driver);
    }

    /// <summary>The real device that is currently the OS default, rather than BASS's virtual "Default".</summary>
    public AudioDevice? GetDefaultDevice()
    {
        var devices = GetOutputDevices();
        return devices.FirstOrDefault(d => d.IsDefault && !d.FollowsSystemDefault)
            ?? devices.FirstOrDefault(d => d.IsDefault);
    }

    /// <summary>
    /// Makes BASS's "no sound" device current on this thread. Decoding (reading files, BPM
    /// detection, offline mixing) happens there so it never touches a real output.
    /// </summary>
    internal void UseNoSoundDevice()
    {
        EnsureInitialized(NoSoundDevice);
        Bass.CurrentDevice = NoSoundDevice;
    }

    /// <summary>Initializes a device for output if it isn't already.</summary>
    /// <param name="waitIfBusy">
    /// Linux: wait for a busy card (see <see cref="BusyWait"/>). Not when GZJam is only trying an
    /// unplugged output again: that runs on the UI thread, during a night.
    /// </param>
    internal void EnsureInitialized(int deviceIndex, bool waitIfBusy = true)
    {
        lock (_lock)
        {
            if (_initializedDevices.Contains(deviceIndex))
                return;

            // Linux: the desktop's sound server (PipeWire) holds a card for a few seconds after the
            // last sound through it, even GZJam's own through "Default", so a busy card is retried.
            var giveUp = DateTime.UtcNow + (OperatingSystem.IsLinux() && waitIfBusy ? BusyWait : TimeSpan.Zero);
            while (!Bass.Init(deviceIndex) && Bass.LastError != Errors.Already)
            {
                if (Bass.LastError != Errors.Busy || DateTime.UtcNow >= giveUp)
                    throw new AudioException($"Could not open output device {deviceIndex}", Bass.LastError);
                Thread.Sleep(250);
            }

            _initializedDevices.Add(deviceIndex);
        }
    }

    /// <summary>How long a busy output is retried on Linux: PipeWire lets an idle card go after 5 s.</summary>
    internal static TimeSpan BusyWait { get; set; } = TimeSpan.FromSeconds(7);

    /// <summary>
    /// Closes the output devices that aren't in <paramref name="keep"/>, so another program (or
    /// GZJam itself, through a different device) can open them. Decoding's "no sound" device stays.
    /// </summary>
    internal void ReleaseDevicesExcept(params int?[] keep)
    {
        lock (_lock)
        {
            // New buffer lengths only reach a device when it's opened again.
            if (_reopenDevices)
                keep = [];
            _reopenDevices = false;
            foreach (int device in _initializedDevices.Where(d => d != NoSoundDevice && !keep.Contains(d)).ToList())
            {
                Bass.CurrentDevice = device;
                Bass.Free();
                _initializedDevices.Remove(device);
            }
        }
    }

    /// <summary>Closes one output device, so it can be opened afresh (after being unplugged).</summary>
    internal void ReleaseDevice(int deviceIndex)
    {
        lock (_lock)
        {
            if (deviceIndex == NoSoundDevice || !_initializedDevices.Remove(deviceIndex))
                return;
            Bass.CurrentDevice = deviceIndex;
            Bass.Free();
        }
    }

    public void Dispose()
    {
        lock (_lock)
            FreeDevices();
    }

    private void FreeDevices()
    {
        foreach (int device in _initializedDevices)
        {
            // BASS is process-wide, so another engine may already have freed this device.
            if (Bass.GetDeviceInfo(device, out DeviceInfo info) && !info.IsInitialized)
                continue;
            try
            {
                Bass.CurrentDevice = device;
                Bass.Free();
            }
            catch (BassException)
            {
                // Already gone; nothing to release.
            }
        }
        _initializedDevices.Clear();
    }
}

/// <summary>
/// How much sound each output holds ready (#347, Settings › Sound › Protection against
/// crackles): enough to ride out the computer being busy for a moment, at the cost of play and
/// the crossfader being heard a little later.
/// </summary>
public enum SoundBuffer
{
    /// <summary>The least: what GZJam had before 1.7, unless extra protection was on.</summary>
    Low,
    /// <summary>The default since 1.7.</summary>
    Normal,
    /// <summary>Before 1.7, extra protection against crackles.</summary>
    High,
    Highest,
}

public sealed class AudioException : Exception
{
    public AudioException(string message, Errors error) : this(error, $"{message} (BASS error: {error})")
    {
    }

    private AudioException(Errors error, string message) : base(message) => Error = error;

    public Errors Error { get; }

    /// <summary>What it was, in the DJ's words and nothing else ("it isn't plugged in"), where that's known.</summary>
    internal string? Reason { get; private init; }

    /// <summary>A failure said plainly: <paramref name="reason"/> finishes "The microphone isn't on: …".</summary>
    internal static AudioException Because(Errors error, string reason) => new(error, reason) { Reason = reason };

    /// <summary>Kinds of file that hold AAC, which needs the computer's own decoder.</summary>
    private static readonly HashSet<string> AacExtensions = new([".m4a", ".aac", ".mp4"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A song BASS couldn't open (just after it failed, or for <paramref name="why"/>), with a
    /// reason a DJ can act on: shown as "Couldn't load {song}: {reason}".
    /// </summary>
    internal static AudioException CouldNotOpen(string path, Errors? why = null)
    {
        Errors error = why ?? Bass.LastError;
        bool aac = AacExtensions.Contains(Path.GetExtension(path));
        bool wma = string.Equals(Path.GetExtension(path), ".wma", StringComparison.OrdinalIgnoreCase);
        string reason = error switch
        {
            Errors.FileOpen => "the file couldn't be read. Has it been moved or deleted?",
            Errors.FileFormat or Errors.Codec or Errors.NotAvailable when wma && !OperatingSystem.IsWindows() =>
                "it's WMA, which GZJam plays only on Windows.",
            Errors.FileFormat or Errors.Codec or Errors.NotAvailable when wma && !HasMediaFoundation =>
                "it's WMA, which needs Windows' Media Feature Pack (missing from Windows \"N\" editions).",
            Errors.FileFormat or Errors.Codec or Errors.NotAvailable when aac && OperatingSystem.IsLinux() =>
                "it's AAC, which GZJam can't play on Linux (Apple Lossless .m4a files play).",
            Errors.FileFormat or Errors.Codec or Errors.NotAvailable when aac && OperatingSystem.IsWindows() && !HasMediaFoundation =>
                "it's AAC, which needs Windows' Media Feature Pack (missing from Windows \"N\" editions).",
            Errors.FileFormat or Errors.Codec or Errors.NotAvailable => "it's a kind of file GZJam can't play.",
            _ => $"BASS error {error}.",
        };
        return new AudioException(error, reason);
    }

    /// <summary>A WMA song locked to the player it was bought for (#228).</summary>
    internal static AudioException CopyProtected() => new(Errors.FileFormat,
        "it's copy-protected (DRM), so only the player it was bought for can play it.");

    /// <summary>A song whose file is damaged, found before BASS is asked (#224).</summary>
    internal static AudioException Damaged() => new(Errors.FileFormat, "the file is damaged, so GZJam can't find its sound.");

    /// <summary>An output another program has, said so a DJ can free it.</summary>
    internal static AudioException Busy(string device) => new(Errors.Busy, OperatingSystem.IsLinux()
        ? $"{device} is in use. The desktop's sound system keeps a card while other sound plays through it: " +
          "make another output the computer's default (or choose Default here), then try again."
        : $"{device} is in use by another program.");

    /// <summary>Windows' own decoders (AAC among them), absent from "N" editions and servers.</summary>
    internal static bool HasMediaFoundation =>
        OperatingSystem.IsWindows() && File.Exists(Path.Combine(Environment.SystemDirectory, "mfplat.dll"));
}
