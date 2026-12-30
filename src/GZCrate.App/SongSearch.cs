using System.Text.Json;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>What a list found: its songs that are here, and how many a playlist has besides, outside the music folders or gone.</summary>
internal sealed record FoundSongs(IReadOnlyList<Track> Songs, int NotHere);

/// <summary>
/// GZJam's search (#546), with what it goes by in GZJam: how near <c>~bpm:</c> is, and the venue for
/// <c>played-here:</c>, from its settings, which are only read.
/// </summary>
internal sealed record SongSearch(double NearBpm, string? Venue)
{
    public static SongSearch From(string settingsFile)
    {
        double near = LibraryDatabase.DefaultNearBpm;
        string? venue = null;
        try
        {
            using var settings = JsonDocument.Parse(File.ReadAllText(settingsFile));
            if (settings.RootElement.ValueKind == JsonValueKind.Object)
            {
                if (settings.RootElement.TryGetProperty("NearBpmPercent", out var percent) && percent.TryGetDouble(out double p) && p > 0)
                    near = p / 100;
                if (settings.RootElement.TryGetProperty("Venue", out var name) && name.ValueKind == JsonValueKind.String)
                    venue = name.GetString();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            // No settings yet, or not readable: as GZJam starts out.
        }
        return new SongSearch(near, venue);
    }

    /// <summary>The songs a search finds, among all of them (<paramref name="playlist"/> null) or in a playlist, each once.</summary>
    public FoundSongs Find(LibraryDatabase library, string text, PlaylistInfo? playlist, CancellationToken stop = default)
    {
        // As in GZJam, a smart playlist of all the music leaves out what was downloaded from a server.
        var notIn = playlist is { IsSmart: true } ? DownloadRoots(library) : null;
        var songs = new List<Track>();
        var paths = new HashSet<string>(StringComparer.Ordinal);
        int notHere = 0;
        foreach (var song in library.Search(text, cancellationToken: stop, nearBpm: NearBpm, playlist: playlist?.Id, notInRoots: notIn, venue: Venue))
        {
            if (!paths.Add(song.Path))
                continue;   // in the playlist twice: one song to tidy
            if (song.IsMissing || song.RootId == 0)
                notHere++;
            else
                songs.Add(song);
        }
        return new FoundSongs(songs, notHere);
    }

    private static List<long> DownloadRoots(LibraryDatabase library)
    {
        var downloads = library.GetServers().SelectMany(s => library.GetServerDownloads(s.Id)).Select(d => d.Path).ToList();
        return downloads.Count == 0 ? [] : library.GetRoots().Where(r => downloads.Any(d => FileSources.IsIn(d, r.Path))).Select(r => r.Id).ToList();
    }
}
