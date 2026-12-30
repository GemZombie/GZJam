using Avalonia.Controls;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>Folders as they're told of (#564), and making a new one.</summary>
internal static class FolderNames
{
    /// <summary>"Lindy › Slow" in the music, the music folder's own name for itself, and elsewhere the whole path.</summary>
    public static string Shown(string folder, IEnumerable<string> music)
    {
        folder = Path.TrimEndingDirectorySeparator(folder);
        if (music.Where(m => FileSources.IsIn(folder, m)).MaxBy(m => m.Length) is not { } root)
            return folder;
        string inside = Path.GetRelativePath(root, folder);
        return inside != "." ? inside.Replace(Path.DirectorySeparatorChar.ToString(), " › ")
            : Path.GetFileName(Path.TrimEndingDirectorySeparator(root)) is { Length: > 0 } name ? name : root;
    }

    /// <summary>Asks for a name and makes the folder. Null: canceled. <c>Why</c>: it couldn't be made.</summary>
    public static async Task<(string Path, string? Why)?> NewFolderAsync(string into, IReadOnlyList<string> music, Func<Window, Task<string?>> ask)
    {
        var window = MoveDialogs.Name($"New folder in {Shown(into, music)}", "", "Make", name => Path.Exists(Path.Combine(into, name)) ? "That name is taken there." : null);
        if (await ask(window) is not { Length: > 0 } name)
            return null;
        string path = Path.Combine(into, name);
        try
        {
            await Task.Run(() => Directory.CreateDirectory(path));
            return (path, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (path, $"“{name}” couldn't be made: {(e is UnauthorizedAccessException ? "that folder can't be written to" : e.Message.TrimEnd('.'))}.");
        }
    }
}
