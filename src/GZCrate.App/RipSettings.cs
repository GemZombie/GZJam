using System.Text.Json;
using System.Text.Json.Serialization;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>How the DJ rips CDs (#41), kept from one disc to the next.</summary>
internal sealed record RipSettings
{
    /// <summary>The folder the albums go into; empty until chosen (the first music folder is offered).</summary>
    public string Folder { get; init; } = "";

    /// <summary>The names, as in Rename files (<see cref="FileNamePattern"/>).</summary>
    public string Pattern { get; init; } = DefaultPattern;

    public RipFormat Format { get; init; } = RipFormat.Flac;

    /// <summary>Give the disc back when every song is done.</summary>
    public bool Eject { get; init; } = true;

    /// <summary>Each song's own year where it came out before the album, as in Look up.</summary>
    public bool SongYears { get; init; } = true;

    public const string DefaultPattern = "%albumartist%/%album%/%track% - %title%";

    public static string DefaultFile => Path.Combine(GZJamPaths.SettingsDirectory, "gzcrate-rip.json");

    /// <summary>The settings kept, or the usual ones (no file yet, or one that can't be read).</summary>
    public static RipSettings Load(string file) => KeptSettings.Load<RipSettings>(file);

    public void Save(string file) => KeptSettings.Save(this, file);
}

/// <summary>What the DJ recorded from last (#523), and whether the silence is left out.</summary>
internal sealed record RecordSettings
{
    /// <summary>The source's <see cref="SoundSource.Key"/>; empty until one's chosen, so a microphone is never opened unasked.</summary>
    public string Source { get; init; } = "";

    public bool LeaveOutSilence { get; init; } = true;

    public static string DefaultFile => Path.Combine(GZJamPaths.SettingsDirectory, "gzcrate-record.json");
}

/// <summary>Reads and writes a small file of choices.</summary>
internal static class KeptSettings
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    /// <summary>The choices kept, or the usual ones (no file yet, or one that can't be read).</summary>
    public static T Load<T>(string file) where T : new()
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file), Options) ?? new() : new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new();
        }
    }

    /// <summary>Keeps them, written in full beside the file first. Not being able to only means choosing again next time.</summary>
    public static void Save<T>(T settings, string file)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            string temporary = file + ".new";
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, Options));
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
