using System.Text.Json;

namespace GZCrate.App;

/// <summary>GZJam's own settings, which GZCrate only reads, to do as GZJam does.</summary>
internal static class GZJamSettings
{
    /// <summary>A setting by its name; null if it isn't there, or there are no settings to read.</summary>
    public static JsonElement? Read(string file, string name)
    {
        try
        {
            using var settings = JsonDocument.Parse(File.ReadAllText(file));
            return settings.RootElement.ValueKind == JsonValueKind.Object && settings.RootElement.TryGetProperty(name, out var value) ? value.Clone() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The music servers that aren't told of hearts (#286), as chosen in GZJam.</summary>
    public static IReadOnlySet<long> ServersNotSentHearts(string file) =>
        Read(file, "ServerHeartsNotSent") is { ValueKind: JsonValueKind.Array } list
            ? list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Number).Select(e => e.GetInt64()).ToHashSet()
            : new HashSet<long>();
}
