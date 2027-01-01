using System.ComponentModel;
using Avalonia;
using Avalonia.Media;
using GZJam.Library;

namespace GZCrate.App;

internal enum LibraryItemKind { Songs, Albums, Playlists, Folder, Playlist }

/// <summary>
/// A line under Library (#546): every song, the albums, or a playlist, smart ones too. The heading
/// above the playlists and the folders they're in only open and close.
/// </summary>
internal sealed class LibraryItem(LibraryItemKind kind, string name, long id = 0, int depth = 0) : INotifyPropertyChanged
{
    private static readonly Dictionary<string, Geometry> s_icons = [];
    private int? _count;
    private bool _isExpanded;

    public LibraryItemKind Kind { get; } = kind;
    public string Name { get; } = name;

    /// <summary>The playlist's, or the folder's.</summary>
    public long Id { get; } = id;

    /// <summary>The playlist, as GZJam has it.</summary>
    public PlaylistInfo? Playlist { get; init; }

    public string Tip => Playlist?.Tip ?? Name;

    /// <summary>What's typed in the search box while it's open; still there when it's opened again.</summary>
    public string Search { get; set; } = "";

    /// <summary>It lists songs in the table.</summary>
    public bool HasSongs => Kind is LibraryItemKind.Songs or LibraryItemKind.Playlist;

    /// <summary>It only opens and closes what's under it.</summary>
    public bool Folds => Kind is LibraryItemKind.Playlists or LibraryItemKind.Folder;

    /// <summary>The heading over the playlists, with the key that makes another.</summary>
    public bool IsHeading => Kind == LibraryItemKind.Playlists;

    public Thickness Indent { get; } = new(depth * 16, 1, 0, 1);

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            _isExpanded = value;
            Changed(nameof(IsExpanded));
        }
    }

    /// <summary>How many songs, albums or playlists; null while a smart playlist's aren't counted yet.</summary>
    public int? Count
    {
        get => _count;
        set
        {
            _count = value;
            Changed(nameof(CountText));
        }
    }

    public string CountText => Count?.ToString("N0") ?? "";

    public const string FolderIcon = "M3.5 6A1.5 1.5 0 0 1 5 4.5H9L11.5 7H19A1.5 1.5 0 0 1 20.5 8.5V18A1.5 1.5 0 0 1 19 19.5H5A1.5 1.5 0 0 1 3.5 18Z",
        PlaylistIcon = "M4 6H20 M4 12H20 M4 18H14";

    public Geometry Icon => IconOf(Kind switch
    {
        LibraryItemKind.Songs => "M9 17.5V5.5L19.5 3.5V15.5 M6.5 15A2.5 2.5 0 1 1 6.5 20A2.5 2.5 0 1 1 6.5 15Z M17 13A2.5 2.5 0 1 1 17 18A2.5 2.5 0 1 1 17 13Z",
        LibraryItemKind.Albums => "M12 3.5A8.5 8.5 0 1 1 12 20.5A8.5 8.5 0 1 1 12 3.5Z M12 9.5A2.5 2.5 0 1 1 12 14.5A2.5 2.5 0 1 1 12 9.5Z",
        LibraryItemKind.Folder => FolderIcon,
        LibraryItemKind.Playlist when Playlist?.IsSmart == true => "M10.5 3.5A7 7 0 1 1 10.5 17.5A7 7 0 1 1 10.5 3.5Z M15.5 15.5L20.5 20.5",
        _ => PlaylistIcon,
    });

    internal static Geometry IconOf(string data) => s_icons.TryGetValue(data, out var icon) ? icon : s_icons[data] = Geometry.Parse(data);

    private void Changed(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// The playlists as GZJam's panel has them: in each folder its folders first, then its
    /// playlists, both by name; what's in a folder only while it's open.
    /// </summary>
    public static IReadOnlyList<LibraryItem> Tree(IReadOnlyList<PlaylistFolder> folders, IReadOnlyList<PlaylistInfo> playlists, IReadOnlySet<long> open)
    {
        var items = new List<LibraryItem>();
        var known = folders.Select(f => f.Id).ToHashSet();
        Add(null, 1);
        return items;

        void Add(long? parent, int depth)
        {
            foreach (var folder in folders.Where(f => f.ParentId == parent))
            {
                items.Add(new LibraryItem(LibraryItemKind.Folder, folder.Name, folder.Id, depth) { Count = folder.Count, IsExpanded = open.Contains(folder.Id) });
                if (open.Contains(folder.Id) && depth < 32)
                    Add(folder.Id, depth + 1);
            }
            foreach (var playlist in playlists.Where(p => (p.FolderId is { } f && known.Contains(f) ? f : (long?)null) == parent))
                items.Add(new LibraryItem(LibraryItemKind.Playlist, playlist.Name, playlist.Id, depth) { Playlist = playlist, Count = playlist.IsSmart ? null : playlist.Count });
        }
    }
}
