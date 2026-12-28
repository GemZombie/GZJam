using System.Runtime.InteropServices;

namespace GZJam.Library;

/// <summary>
/// The Mac's Music app library, read through Apple's iTunesLibrary framework (#97): Music no longer
/// shares an XML file, and this is how other programs read its library now. Only read, never changed.
/// The first read asks the DJ to let GZJam see their media library (Info.plist's
/// NSAppleMusicUsageDescription); until they do, <see cref="Read"/> throws.
/// Not thread-safe: one read at a time, which <c>ITunesViewModel</c> sees to.
/// </summary>
public sealed class MusicApp : IDisposable
{
    private const string Framework = "/System/Library/Frameworks/iTunesLibrary.framework";
    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    private static readonly Lazy<bool> Loaded = new(Load);
    private IntPtr _library;   // retained ITLibrary, kept so a later read only reloads it

    /// <summary>Why the framework couldn't be loaded, on a Mac, for the log.</summary>
    public static string? LoadError { get; private set; }

    /// <summary>On a Mac with the framework (macOS 10.13 and later have it).</summary>
    public static bool IsAvailable => OperatingSystem.IsMacOS() && Loaded.Value;

    /// <summary>Music's library, the folder it writes each change into: watched to know when to read again.</summary>
    public static string LibraryBundle => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Music", "Music", "Music Library.musiclibrary");

    /// <summary>The size and newest change of the files in <see cref="LibraryBundle"/>; zero and MinValue if it isn't there.</summary>
    public static (long Size, DateTime ModifiedUtc) Stamp()
    {
        long size = 0;
        DateTime newest = DateTime.MinValue;
        try
        {
            if (!Directory.Exists(LibraryBundle))
                return (0, DateTime.MinValue);
            foreach (var file in new DirectoryInfo(LibraryBundle).EnumerateFiles())
            {
                size += file.Length;
                if (file.LastWriteTimeUtc > newest)
                    newest = file.LastWriteTimeUtc;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (0, DateTime.MinValue);
        }
        return (size, newest);
    }

    private static bool Load()
    {
        if (!OperatingSystem.IsMacOS() || !Directory.Exists(Framework))
            return false;
        // Since macOS 11 the framework's code is in the system's shared cache, not a file: load it by name.
        try
        {
            NativeLibrary.Load(Path.Combine(Framework, "iTunesLibrary"));
            if (objc_getClass("ITLibrary") != IntPtr.Zero)
                return true;
            LoadError = "the framework has no ITLibrary class";
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            LoadError = ex.Message;
        }
        return false;
    }

    /// <summary>
    /// Reads the library as it is now. Throws <see cref="InvalidOperationException"/> if the framework
    /// isn't here or won't open it (the DJ said no to GZJam seeing it, most likely).
    /// </summary>
    public ITunesLibrary Read()
    {
        if (!IsAvailable)
            throw new InvalidOperationException("The Music app's library can only be read on a Mac.");
        IntPtr pool = objc_autoreleasePoolPush();
        try
        {
            if (_library == IntPtr.Zero)
                _library = Open();
            else if (Responds(_library, "reloadData"))
                SendBool(_library, Sel("reloadData"));

            // Music's Media folder: mediaFolderLocation on macOS 27, where musicFolderLocation gives nothing.
            string? musicFolder = (Responds(_library, "mediaFolderLocation") ? UrlPath(Send(_library, Sel("mediaFolderLocation"))) : null)
                                  ?? UrlPath(Send(_library, Sel("musicFolderLocation"))) ?? MediaFolder();
            var items = new List<MusicAppItem>();
            foreach (IntPtr item in Each(Send(_library, Sel("allMediaItems"))))
                items.Add(Item(item));
            var playlists = new List<MusicAppPlaylist>();
            foreach (IntPtr playlist in Each(Send(_library, Sel("allPlaylists"))))
                playlists.Add(Playlist(playlist));
            return ITunesLibrary.FromMusicApp(musicFolder, items, playlists);
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    /// <summary>
    /// Music's Media folder where it usually is, beside its library (macOS 27's Music doesn't say
    /// where it is, seen 2026-12-08): "Media.localized" on disk, shown as Media in Finder.
    /// </summary>
    private static string? MediaFolder()
    {
        string? music = Path.GetDirectoryName(LibraryBundle);
        return music is null ? null
            : new[] { "Media.localized", "Media" }.Select(name => Path.Combine(music, name)).FirstOrDefault(Directory.Exists);
    }

    private static IntPtr Open()
    {
        IntPtr cls = objc_getClass("ITLibrary");
        string? why = null;
        foreach (string version in new[] { "1.1", "1.0" })
        {
            IntPtr library = Send(cls, Sel("libraryWithAPIVersion:error:"), NSString(version), out IntPtr error);
            if (library != IntPtr.Zero)
                return Send(library, Sel("retain"));
            if (error != IntPtr.Zero)
                why = String(Send(error, Sel("localizedDescription")));
        }
        throw new InvalidOperationException(
            "GZJam can't read the Music app's library" + (why is null ? "" : $" ({why})") +
            ". Allow it in System Settings › Privacy & Security › Media & Apple Music, then turn this off and on again.");
    }

    private static MusicAppItem Item(IntPtr item)
    {
        IntPtr last = Send(item, Sel("lastPlayedDate"));
        return new MusicAppItem(
            Id: Number(Send(item, Sel("persistentID"))) ?? 0,
            LocationType: SendLong(item, Sel("locationType")),
            MediaKind: SendLong(item, Sel("mediaKind")),
            Path: UrlPath(Send(item, Sel("location"))),
            Rating: SendLong(item, Sel("rating")),
            RatingComputed: Responds(item, "isRatingComputed") && SendBool(item, Sel("isRatingComputed")) != 0,
            PlayCount: SendLong(item, Sel("playCount")),
            LastPlayedUtc: last == IntPtr.Zero ? null : DateTime.UnixEpoch.AddSeconds(SendDouble(last, Sel("timeIntervalSince1970"))),
            Bpm: SendLong(item, Sel("beatsPerMinute")),
            DrmProtected: Responds(item, "isDRMProtected") && SendBool(item, Sel("isDRMProtected")) != 0,
            // Its names, for a file with no tags of its own (a WAV): the artist and album are objects of their own.
            Title: Responds(item, "title") ? String(Send(item, Sel("title"))) : null,
            Artist: Responds(item, "artist") && Send(item, Sel("artist")) is var artist && artist != IntPtr.Zero ? String(Send(artist, Sel("name"))) : null,
            Album: Responds(item, "album") && Send(item, Sel("album")) is var album && album != IntPtr.Zero ? String(Send(album, Sel("title"))) : null,
            Genre: Responds(item, "genre") ? String(Send(item, Sel("genre"))) : null,
            Year: Responds(item, "year") ? SendLong(item, Sel("year")) : 0,
            Grouping: Responds(item, "grouping") ? String(Send(item, Sel("grouping"))) : null,
            Comments: Responds(item, "comments") ? String(Send(item, Sel("comments"))) : null);
    }

    private static MusicAppPlaylist Playlist(IntPtr playlist)
    {
        bool master = (Responds(playlist, "isPrimary") && SendBool(playlist, Sel("isPrimary")) != 0)
                      || (Responds(playlist, "isMaster") && SendBool(playlist, Sel("isMaster")) != 0);
        long kind = SendLong(playlist, Sel("kind"));
        long distinguished = SendLong(playlist, Sel("distinguishedKind"));
        bool visible = !Responds(playlist, "isVisible") || SendBool(playlist, Sel("isVisible")) != 0;

        // The songs of only the lists kept: the whole library's are tens of thousands, and a folder's are its playlists'.
        var items = new List<ulong>();
        if (!master && distinguished == 0 && visible && kind != 3)
            foreach (IntPtr item in Each(Send(playlist, Sel("items"))))
                if (Number(Send(item, Sel("persistentID"))) is { } id)
                    items.Add(id);
        return new MusicAppPlaylist(
            Id: Number(Send(playlist, Sel("persistentID"))) ?? 0,
            ParentId: Number(Send(playlist, Sel("parentID"))),
            Name: String(Send(playlist, Sel("name"))) ?? "",
            Kind: kind,
            DistinguishedKind: distinguished,
            Visible: visible,
            Master: master,
            Items: items);
    }

    /// <summary>
    /// The framework's classes and methods this reads that this Mac lacks, as "Class method": none,
    /// if Apple hasn't renamed any. Asks nothing of the DJ (it doesn't open a library), so CI's Mac checks it.
    /// </summary>
    internal static IReadOnlyList<string> MissingSelectors()
    {
        var missing = new List<string>();
        if (!IsAvailable)
            return ["iTunesLibrary.framework"];
        (string Class, string[] Instance)[] wanted =
        [
            ("ITLibrary", ["reloadData", "musicFolderLocation", "allMediaItems", "allPlaylists"]),
            ("ITLibMediaItem", ["persistentID", "location", "locationType", "mediaKind", "rating", "isRatingComputed", "playCount",
                "lastPlayedDate", "beatsPerMinute", "isDRMProtected", "title", "artist", "album", "genre", "year", "grouping", "comments"]),
            ("ITLibArtist", ["name"]),
            ("ITLibAlbum", ["title"]),
            ("ITLibPlaylist", ["persistentID", "parentID", "name", "kind", "distinguishedKind", "isVisible", "items"]),
        ];
        foreach ((string name, string[] selectors) in wanted)
        {
            IntPtr cls = objc_getClass(name);
            if (cls == IntPtr.Zero)
            {
                missing.Add(name);
                continue;
            }
            foreach (string selector in selectors)
                if (SendBool(cls, Sel("instancesRespondToSelector:"), Sel(selector)) == 0)
                    missing.Add($"{name} {selector}");
        }
        IntPtr playlist = objc_getClass("ITLibPlaylist");
        if (playlist != IntPtr.Zero && SendBool(playlist, Sel("instancesRespondToSelector:"), Sel("isPrimary")) == 0
            && SendBool(playlist, Sel("instancesRespondToSelector:"), Sel("isMaster")) == 0)
            missing.Add("ITLibPlaylist isPrimary or isMaster");
        IntPtr library = objc_getClass("ITLibrary");
        if (library != IntPtr.Zero && !Responds(library, "libraryWithAPIVersion:error:"))
            missing.Add("ITLibrary +libraryWithAPIVersion:error:");
        return missing;
    }

    // ───────────── Objective-C, through libobjc ─────────────

    private static IEnumerable<IntPtr> Each(IntPtr array)
    {
        if (array == IntPtr.Zero)
            yield break;
        ulong count = SendULong(array, Sel("count"));
        IntPtr at = Sel("objectAtIndex:");
        for (ulong i = 0; i < count; i++)
            yield return Send(array, at, (nuint)i);
    }

    private static ulong? Number(IntPtr number) => number == IntPtr.Zero ? null : SendULong(number, Sel("unsignedLongLongValue"));

    /// <summary>A file URL's path; a string as it is (a framework method may give either); else null, never an unknown message.</summary>
    private static string? UrlPath(IntPtr url) =>
        url == IntPtr.Zero ? null
        : Responds(url, "isFileURL") ? String(Send(url, Sel("path")))
        : Responds(url, "UTF8String") ? String(url)
        : null;

    private static string? String(IntPtr nsString)
    {
        if (nsString == IntPtr.Zero)
            return null;
        IntPtr utf8 = Send(nsString, Sel("UTF8String"));
        return utf8 == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(utf8);
    }

    /// <summary>An autoreleased NSString: only for use inside the read's autorelease pool.</summary>
    private static IntPtr NSString(string text)
    {
        IntPtr utf8 = Marshal.StringToCoTaskMemUTF8(text);
        try
        {
            return Send(objc_getClass("NSString"), Sel("stringWithUTF8String:"), utf8);
        }
        finally
        {
            Marshal.FreeCoTaskMem(utf8);
        }
    }

    private static bool Responds(IntPtr obj, string selector) => SendBool(obj, Sel("respondsToSelector:"), Sel(selector)) != 0;

    private static IntPtr Sel(string name) => sel_registerName(name);

    public void Dispose()
    {
        if (_library != IntPtr.Zero)
            Send(_library, Sel("release"));
        _library = IntPtr.Zero;
    }

    [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC)] private static extern IntPtr objc_autoreleasePoolPush();
    [DllImport(ObjC)] private static extern void objc_autoreleasePoolPop(IntPtr pool);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr arg);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector, nuint arg);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr arg, out IntPtr error);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern long SendLong(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern ulong SendULong(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern byte SendBool(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern byte SendBool(IntPtr receiver, IntPtr selector, IntPtr arg);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern double SendDouble(IntPtr receiver, IntPtr selector);
}
