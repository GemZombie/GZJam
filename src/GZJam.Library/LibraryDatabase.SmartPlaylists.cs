using Microsoft.Data.Sqlite;

namespace GZJam.Library;

/// <summary>
/// Smart playlists (#455): a search kept by name among the playlists. It holds no songs of its own:
/// they're found again each time it's opened, queued or exported (<see cref="Search"/> with its id),
/// so they change as the library and History do.
/// </summary>
public sealed partial class LibraryDatabase
{
    /// <summary>What <see cref="PlaylistInfo.SearchIn"/> says for all of the iTunes or Music library (#97).</summary>
    public const string InITunes = "itunes:";

    /// <summary>
    /// Makes a smart playlist of <paramref name="search"/>, in <paramref name="folderId"/> or at the top.
    /// A name taken there gets a number, as any playlist's does.
    /// </summary>
    /// <param name="searchIn">Where it looks: a folder by its full path, <see cref="InITunes"/>, or null for all of My music.</param>
    public PlaylistInfo CreateSmartPlaylist(string name, string search, string? searchIn = null, long? folderId = null)
    {
        if (TidySearch(search) is not { Length: > 0 } tidy)
            throw new ArgumentException("A smart playlist needs a search.", nameof(search));
        PlaylistInfo made = CreatePlaylist(name, folderId);
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE playlists SET search = $search, search_in = $in WHERE id = $id;";
        cmd.Parameters.AddWithValue("$search", tidy);
        cmd.Parameters.AddWithValue("$in", (object?)searchIn ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$id", made.Id);
        cmd.ExecuteNonQuery();
        return made with { Search = tidy, SearchIn = searchIn };
    }

    /// <summary>Changes what a smart playlist searches for. An empty search changes nothing, nor does it make a playlist of songs smart.</summary>
    public void SetPlaylistSearch(long id, string search)
    {
        if (TidySearch(search) is not { Length: > 0 } tidy)
            return;
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE playlists SET search = $search WHERE id = $id AND search IS NOT NULL;";
        cmd.Parameters.AddWithValue("$search", tidy);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// A search as it's kept: one space between its words, a quote left open closed, and no <c>OR</c>
    /// at either end waiting for a word, so more can be added after it.
    /// </summary>
    public static string TidySearch(string search)
    {
        var tokens = SearchQuery.Tokenize(search).Select(t => t.Count(ch => ch == '"') % 2 == 0 ? t : t + '"').ToList();
        while (tokens.Count > 0 && tokens[0] == OrWord)
            tokens.RemoveAt(0);
        while (tokens.Count > 0 && tokens[^1] == OrWord)
            tokens.RemoveAt(tokens.Count - 1);
        return string.Join(' ', tokens);
    }

    /// <summary>A label was renamed: smart playlists that search for it follow. Returns how many did.</summary>
    public int RenameLabelInSmartPlaylists(string name, string newName)
    {
        int renamed = 0;
        foreach (PlaylistInfo playlist in GetPlaylists())
        {
            if (playlist.Search is not { } search)
                continue;
            string follows = string.Join(' ', SearchQuery.Tokenize(search).Select(Renamed));
            if (follows == search)
                continue;
            SetPlaylistSearch(playlist.Id, follows);
            renamed++;
        }
        return renamed;

        string Renamed(string token)
        {
            int colon = token.IndexOf(':');
            return colon > 0 && token[..colon].TrimStart('-').ToLowerInvariant() is "label" or "labels"
                && token[(colon + 1)..].Trim('"').Equals(name, StringComparison.OrdinalIgnoreCase)
                ? token[..(colon + 1)] + (newName.Any(char.IsWhiteSpace) ? $"\"{newName}\"" : newName)
                : token;
        }
    }

    /// <summary>What a playlist searches for and where; null for one of songs (or none).</summary>
    private static (string Search, string? In)? ReadSmartPlaylist(SqliteConnection c, long id)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT search, search_in FROM playlists WHERE id = $id AND search IS NOT NULL;";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1)) : null;
    }

    /// <summary>
    /// The folder at <paramref name="path"/> as the library has it now, in the innermost music folder
    /// around it: kept by path, as a music folder taken out and added again gets another number.
    /// Null once no music folder has it.
    /// </summary>
    private FolderScope? ScopeOf(string path) =>
        GetRoots().Where(r => string.Equals(r.Path, path, PathComparison) || LibraryScanner.IsInside(path, r.Path)).MaxBy(r => r.Path.Length) is { } root
            ? new FolderScope(root.Id, TagReader.RelativeFolder(root.Path, path))
            : null;

    private static StringComparison PathComparison => OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
}
