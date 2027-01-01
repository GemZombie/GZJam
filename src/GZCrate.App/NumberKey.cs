using GZJam.Library;

namespace GZCrate.App;

internal enum NumberKeyKind { Label, Playlist, Folder }

/// <summary>A number key under the player (#595), and where it files the song that's heard.</summary>
/// <param name="Number">1 to 9. A key keeps its number when others go: fingers learn them.</param>
/// <param name="Name">The label; for a playlist or a folder, its name when it was chosen.</param>
/// <param name="Playlist">The playlist, by its id: it may be renamed.</param>
/// <param name="Folder">The folder, in full.</param>
internal sealed record NumberKey(int Number, NumberKeyKind Kind, string Name, long Playlist = 0, string? Folder = null)
{
    public const int Most = 9;
}

/// <summary>The number keys as the DJ set them, kept from one time to the next.</summary>
internal sealed record NumberKeySettings
{
    public IReadOnlyList<NumberKey> Keys { get; init; } = [];

    public static string DefaultFile => Path.Combine(GZJamPaths.SettingsDirectory, "gzcrate-keys.json");
}
