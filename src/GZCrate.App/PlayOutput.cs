using System.Text.Json;
using GZJam.Audio;

namespace GZCrate.App;

/// <summary>
/// Where GZCrate plays (#593), the same for its player and every window with a Play key. Only while
/// GZJam is closed: then the sound is GZCrate's, out loud or in the headphones, as the DJ chose.
/// </summary>
internal static class PlayOutput
{
    /// <summary>
    /// The output to play on, or why there's none. The speakers are the main output chosen in GZJam's
    /// settings, or the computer's usual one if that isn't chosen or isn't plugged in (the mixer stays
    /// with the DJ's gear; at home GZCrate still plays). The headphones are GZJam's, or the usual output
    /// if none are chosen; chosen and not plugged in, it says so rather than play out loud.
    /// </summary>
    internal static (AudioDevice? Device, string? Why) Find(string settingsFile, bool phones)
    {
        var chosen = Chosen(settingsFile, phones ? "CueDevice" : "MainDevice");
        var device = chosen is null ? null : SongReader.Engine.FindDevice(chosen);
        if (device is null && phones && chosen is not null)
            return (null, $"The headphones chosen in GZJam ({chosen.Name}) aren't plugged in.");
        device ??= SongReader.Engine.GetDefaultDevice();
        return (device, device is null ? "This computer has no sound output to play on." : null);
    }

    /// <summary>An output chosen in GZJam's settings; null if none is, or there are no settings.</summary>
    internal static AudioDevicePreference? Chosen(string settingsFile, string output) =>
        Setting(settingsFile, output) is { ValueKind: JsonValueKind.Object } chosen ? chosen.Deserialize<AudioDevicePreference>() : null;

    /// <summary>Whether GZJam plays every song about as loud (on, unless the DJ turned it off): GZCrate does as it does.</summary>
    internal static bool MatchesLoudness(string settingsFile) => Setting(settingsFile, "MatchLoudness") is not { ValueKind: JsonValueKind.False };

    private static JsonElement? Setting(string settingsFile, string name)
    {
        try
        {
            using var settings = JsonDocument.Parse(File.ReadAllText(settingsFile));
            return settings.RootElement.ValueKind == JsonValueKind.Object && settings.RootElement.TryGetProperty(name, out var value) ? value.Clone() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}

/// <summary>How the DJ listens in GZCrate (#593), kept from one time to the next.</summary>
internal sealed record ListenSettings
{
    /// <summary>In the headphones, rather than out loud.</summary>
    public bool Phones { get; init; }

    /// <summary>When a song ends, the next one in the list starts.</summary>
    public bool PlayOn { get; init; } = true;

    /// <summary>0 to 1.</summary>
    public double Volume { get; init; } = 0.75;

    public static string DefaultFile => Path.Combine(GZJam.Library.GZJamPaths.SettingsDirectory, "gzcrate-listen.json");
}
