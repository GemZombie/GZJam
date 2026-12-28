using ManagedBass;

namespace GZJam.Audio;

/// <summary>
/// What can be recorded from: microphones and line inputs, for GZJam's microphone (#121) and
/// GZCrate's recording (#523).
/// </summary>
internal static class InputDevices
{
    /// <summary>
    /// Every microphone and line input. The entries that only follow the computer's own choice are
    /// left out where the real ones are listed beside them; on Linux it's kept, as the card itself
    /// may be the desktop's.
    /// </summary>
    internal static IReadOnlyList<AudioDevice> List()
    {
        var devices = new List<AudioDevice>();
        foreach (var (index, info) in Enabled())
        {
            string driver = info.Driver ?? "";
            if (!info.IsLoopback && Name(info.Name, driver) is { } name)
                devices.Add(new AudioDevice(index, AudioEngine.Unique(name, devices), driver, info.IsDefault) { SystemName = info.Name });
        }
        return devices;
    }

    internal static IEnumerable<(int Index, DeviceInfo Info)> Enabled()
    {
        for (int i = 0; Bass.RecordGetDeviceInfo(i, out var info); i++)
        {
            if (info.IsEnabled)
                yield return (i, info);
        }
    }

    /// <summary>What to call an input, or null for an entry that's another one again.</summary>
    internal static string? Name(string systemName, string driver) =>
        OperatingSystem.IsLinux() ? LinuxName(systemName, driver) : driver.Length > 0 ? systemName : null;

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

    /// <summary>The rate to record at: the device's own if it's one of the usual two, else the one it divides into.</summary>
    internal static int RateFor(int device) => device == 0 || device % 11025 == 0 ? 44100 : 48000;

    /// <summary>Why an input won't open, for the DJ.</summary>
    internal static string Why(Errors error) => error switch
    {
        Errors.Busy or Errors.Already => "another program is using it",
        Errors.Device or Errors.Driver => "it isn't plugged in",
        Errors.NotAvailable or Errors.Unknown when OperatingSystem.IsWindows() =>
            "Windows may not let programs use it: see Settings › Privacy & security › Microphone",
        _ => $"it didn't start (BASS error: {error})",
    };
}
