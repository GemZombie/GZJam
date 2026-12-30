using System.Text.Json;
using Avalonia.Controls;
using GZJam.Library;

namespace GZCrate.App.Look;

/// <summary>
/// Sizes for fingers (#550), when GZJam's Touch mode is on: one setting for both apps, so a DJ
/// with a touch screen chooses it once. Read when GZCrate starts; GZJam's settings are never written.
/// </summary>
internal static class TouchSizes
{
    private static readonly (string Key, double Size)[] Sizes =
        [("KeyHeight", 42), ("SmallKeyHeight", 40), ("FieldHeight", 38), ("RowHeight", 42), ("HeaderHeight", 40)];

    public static void Apply(IResourceDictionary resources)
    {
        foreach (var (key, size) in Sizes)
            resources[key] = size;
    }

    /// <summary>Whether Touch mode is on in GZJam's settings; false when there are none, or they can't be read.</summary>
    public static bool IsOn(string settingsFile)
    {
        try
        {
            using var settings = JsonDocument.Parse(File.ReadAllText(settingsFile));
            return settings.RootElement.ValueKind == JsonValueKind.Object
                && settings.RootElement.TryGetProperty("TouchMode", out var touch) && touch.ValueKind == JsonValueKind.True;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }
}
