using System.Text;
using GZJam.Library;

namespace GZJam.Testing;

/// <summary>Builds an iTunes or Music library file (#97), in iTunes' own format.</summary>
public sealed class FakeITunes
{
    /// <summary>A song's address as iTunes writes it, on this system.</summary>
    public static string Location(string path)
    {
        string escaped = string.Join('/', path.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));
        return OperatingSystem.IsWindows() ? "file://localhost/" + escaped : "file://" + escaped;
    }

    private readonly StringBuilder _tracks = new();
    private readonly StringBuilder _playlists = new();
    private int _next = 100;

    public string? MusicFolder { get; set; }

    public int Song(string path, int? rating = null, bool computed = false, int plays = 0, DateTime? last = null, int? bpm = null,
        bool isProtected = false, string? type = "File", string? name = null, string? artist = null, string? album = null,
        string? genre = null, int? year = null, string? grouping = null, string? comments = null)
    {
        int id = _next++;
        string Text(string value) => System.Security.SecurityElement.Escape(value);
        _tracks.Append($"<key>{id}</key><dict><key>Track ID</key><integer>{id}</integer><key>Name</key><string>{Text(name ?? $"Song {id}")}</string>");
        if (artist is not null)
            _tracks.Append($"<key>Artist</key><string>{Text(artist)}</string>");
        if (album is not null)
            _tracks.Append($"<key>Album</key><string>{Text(album)}</string>");
        if (genre is not null)
            _tracks.Append($"<key>Genre</key><string>{Text(genre)}</string>");
        if (grouping is not null)
            _tracks.Append($"<key>Grouping</key><string>{Text(grouping)}</string>");
        if (comments is not null)
            _tracks.Append($"<key>Comments</key><string>{Text(comments)}</string>");
        if (year is { } y)
            _tracks.Append($"<key>Year</key><integer>{y}</integer>");
        if (type is not null)
            _tracks.Append($"<key>Track Type</key><string>{type}</string>");
        if (rating is { } r)
            _tracks.Append($"<key>Rating</key><integer>{r}</integer>");
        if (computed)
            _tracks.Append("<key>Rating Computed</key><true/>");
        if (plays > 0)
            _tracks.Append($"<key>Play Count</key><integer>{plays}</integer>");
        if (last is { } l)
            _tracks.Append($"<key>Play Date UTC</key><date>{l.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture)}</date>");
        if (bpm is { } b)
            _tracks.Append($"<key>BPM</key><integer>{b}</integer>");
        if (isProtected)
            _tracks.Append("<key>Protected</key><true/>");
        if (type is "File" or null)
            _tracks.Append($"<key>Location</key><string>{System.Security.SecurityElement.Escape(Location(path))}</string>");
        else
            _tracks.Append("<key>Location</key><string>https://example.com/stream</string>");
        _tracks.Append("</dict>");
        return id;
    }

    public void Playlist(string id, string name, string? parent = null, bool folder = false, bool smart = false,
        string? extra = null, params int[] songs)
    {
        _playlists.Append($"<dict><key>Name</key><string>{System.Security.SecurityElement.Escape(name)}</string>{extra}");
        _playlists.Append($"<key>Playlist ID</key><integer>{_next++}</integer><key>Playlist Persistent ID</key><string>{id}</string>");
        if (parent is not null)
            _playlists.Append($"<key>Parent Persistent ID</key><string>{parent}</string>");
        if (folder)
            _playlists.Append("<key>Folder</key><true/>");
        if (smart)
            _playlists.Append("<key>Smart Info</key><data>AQEAAwAAAAIAAAAZAAAAAAAAAAcAAAABAAAAAAAAAAA=</data>");
        _playlists.Append("<key>All Items</key><true/>");
        if (songs.Length > 0)
        {
            _playlists.Append("<key>Playlist Items</key><array>");
            foreach (int s in songs)
                _playlists.Append($"<dict><key>Track ID</key><integer>{s}</integer></dict>");
            _playlists.Append("</array>");
        }
        _playlists.Append("</dict>");
    }

    public string Xml() =>
        """<?xml version="1.0" encoding="UTF-8"?>""" + "\n" +
        """<!DOCTYPE plist PUBLIC "-//Apple Computer//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">""" + "\n" +
        """<plist version="1.0"><dict><key>Major Version</key><integer>1</integer><key>Application Version</key><string>12.13.2.3</string>""" +
        "<key>Date</key><date>2026-12-01T10:00:00Z</date>" +
        (MusicFolder is null ? "" : $"<key>Music Folder</key><string>{System.Security.SecurityElement.Escape(Location(MusicFolder) + "/")}</string>") +
        $"<key>Tracks</key><dict>{_tracks}</dict><key>Playlists</key><array>{_playlists}</array></dict></plist>";

    public ITunesLibrary Read() => ITunesLibrary.Read(new MemoryStream(Encoding.UTF8.GetBytes(Xml())));

    public FileInfo Save(string folder)
    {
        string path = Path.Combine(folder, "iTunes Library.xml");
        File.WriteAllText(path, Xml());
        return new FileInfo(path);
    }
}

