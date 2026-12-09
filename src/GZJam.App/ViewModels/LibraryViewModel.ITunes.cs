using GZJam.Library;

namespace GZJam.App.ViewModels;

/// <summary>
/// The iTunes or Music library as a source of its own (#97), beside My music: all its songs,
/// wherever they are, its playlists in their folders, and its own Media folder, kept apart from
/// My music as the servers' downloads are.
/// </summary>
public sealed partial class LibraryViewModel
{
    /// <summary>The source's name while iTunes or Music is on ("iTunes", "Music app"); null while it's off.</summary>
    public string? ITunesName { get; private set; }

    /// <summary>A music folder that's iTunes' or Music's own (in its Media folder): under its source, not My music.</summary>
    public Func<LibraryRoot, bool> IsITunesRoot { get; set; } = _ => false;

    /// <summary>The music folders that are iTunes' or Music's own: as of the tree's last making.</summary>
    private HashSet<long> _itunesRoots = [];

    /// <summary>iTunes' or Music's own folders, by path: as of the tree's last making.</summary>
    public IReadOnlyList<string> ITunesFolders { get; private set; } = [];

    /// <summary>Its "Playlists" has been in the tree: opened the first time, as the DJ left it after.</summary>
    private bool _itunesListsShown;

    /// <summary>How many of its songs are here, for its count in the sources' list.</summary>
    private int _itunesCount;

    /// <summary>Music folders left out of My music: the servers' downloads (#318) and iTunes' own (#97).</summary>
    private IReadOnlyCollection<long> NotMyMusic => _itunesRoots.Count == 0 ? _serversRoots : [.. _serversRoots, .. _itunesRoots];

    /// <summary>
    /// iTunes or Music turned on (<paramref name="name"/>, its source's name) or off (null): its
    /// source comes or goes, and its own folder with it, out of My music or back.
    /// </summary>
    public void SetITunes(string? name)
    {
        if (name == ITunesName)
            return;
        ITunesName = name;
        if (Sources.FirstOrDefault(s => s.Kind == LibrarySource.ITunes) is { } listed)
            Sources.Remove(listed);   // in again by RefreshSources, under its new name
        if (Roots.Count == 0)
            return;   // the tree isn't made yet: it will be, with the source
        if (name is null && Source == LibrarySource.ITunes)
            ChooseSource(LibrarySource.MyMusic);
        RefreshTree(remake: true);
        RunSearch("iTunes on or off");
    }

    /// <summary>The source in the sources' list, with its count, while it's on: after My music.</summary>
    private void RefreshITunesSource()
    {
        SourceViewModel? listed = Sources.FirstOrDefault(s => s.Kind == LibrarySource.ITunes);
        if (ITunesName is { } name)
        {
            if (listed is null)
                Sources.Insert(1, listed = new SourceViewModel(LibrarySource.ITunes, name) { IsCurrent = Source == LibrarySource.ITunes });
            listed.CountText = _itunesCount > 0 ? Format.Count(_itunesCount) : "";
        }
        else if (listed is not null)
        {
            Sources.Remove(listed);
            if (Source == LibrarySource.ITunes)
                ChooseSource(LibrarySource.MyMusic);
        }
    }

    /// <summary>Its playlists in the tree, under "Playlists": null when it's off or has none.</summary>
    private FolderNode? ITunesListsNode() => ITunesName is null ? null
        : FolderTree.BuildITunesLists(_database.GetITunesFolder(), _database.GetPlaylistFolders(), _database.GetPlaylists());
}
