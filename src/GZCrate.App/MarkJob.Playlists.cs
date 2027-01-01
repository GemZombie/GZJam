using GZJam.Library;

namespace GZCrate.App;

/// <summary>The playlists themselves (#596): made, renamed, moved, deleted, put in another order, and what a smart one searches for.</summary>
internal sealed partial class MarkJob
{
    private static MarkJob OnPlaylists(bool changed, Action undo, string said, PlaylistInfo? made = null) =>
        new([], undo, playlists: true) { Changed = changed, Said = said, Made = made };

    public static MarkJob NewFolder(LibraryDatabase library, string name, long? parent)
    {
        var folder = library.CreatePlaylistFolder(name, parent);
        return new MarkJob([], () =>
        {
            // Not with what was put in it since.
            if (library.GetPlaylistFolders().All(f => f.ParentId != folder.Id) && library.GetPlaylists().All(p => p.FolderId != folder.Id))
                library.DeletePlaylistFolder(folder.Id);
        }, playlists: true) { Changed = true, Said = $"Made the folder {folder.Name}.", MadeFolder = folder.Id };
    }

    public static MarkJob NewSmart(LibraryDatabase library, string name, string search, string? searchIn, long? folder)
    {
        var made = library.CreateSmartPlaylist(name, search, searchIn, folder);
        return OnPlaylists(true, () =>
        {
            if (library.GetPlaylist(made.Id)?.Search == made.Search)
                library.DeletePlaylist(made.Id);
        }, $"Made the smart playlist {made.Name}.", made);
    }

    public static MarkJob SetSearch(LibraryDatabase library, PlaylistInfo playlist, string search)
    {
        string? was = library.GetPlaylist(playlist.Id)?.Search;
        library.SetPlaylistSearch(playlist.Id, search);
        string? now = library.GetPlaylist(playlist.Id)?.Search;
        return OnPlaylists(now != was, () =>
        {
            if (library.GetPlaylist(playlist.Id)?.Search == now)
                library.SetPlaylistSearch(playlist.Id, was!);
        }, $"{playlist.Name} searches for {now} now.");
    }

    public static MarkJob Rename(LibraryDatabase library, PlaylistInfo playlist, string name)
    {
        string now = library.RenamePlaylist(playlist.Id, name);
        return OnPlaylists(now != playlist.Name, () =>
        {
            if (library.GetPlaylist(playlist.Id)?.Name == now)
                library.RenamePlaylist(playlist.Id, playlist.Name);
        }, $"The playlist {playlist.Name} is {now} now.{Taken(name, now)}");
    }

    public static MarkJob RenameFolder(LibraryDatabase library, PlaylistFolder folder, string name)
    {
        string now = library.RenamePlaylistFolder(folder.Id, name);
        return OnPlaylists(now != folder.Name, () =>
        {
            if (FolderOf(library, folder.Id)?.Name == now)
                library.RenamePlaylistFolder(folder.Id, folder.Name);
        }, $"The folder {folder.Name} is {now} now.{Taken(name, now)}");
    }

    public static MarkJob Move(LibraryDatabase library, PlaylistInfo playlist, long? into)
    {
        if (library.GetPlaylist(playlist.Id) is not { } was || was.FolderId == into)
            return Stays(library, playlist.Name, into);
        string now = library.MovePlaylist(playlist.Id, into);
        return OnPlaylists(true, () =>
        {
            if (library.GetPlaylist(playlist.Id) is not { } is_ || is_.FolderId != into)
                return;
            library.MovePlaylist(playlist.Id, was.FolderId);
            if (is_.Name == now)
                library.RenamePlaylist(playlist.Id, was.Name);
        }, $"Moved {was.Name} to {PathOf(library, into)}.{Taken(was.Name, now)}");
    }

    public static MarkJob MoveFolder(LibraryDatabase library, PlaylistFolder folder, long? into)
    {
        if (FolderOf(library, folder.Id) is not { } was || was.ParentId == into)
            return Stays(library, folder.Name, into);
        if (!library.MovePlaylistFolder(folder.Id, into))
            return OnPlaylists(false, () => { }, $"{folder.Name} can't go inside itself.");
        string now = FolderOf(library, folder.Id)!.Name;
        return OnPlaylists(true, () =>
        {
            if (FolderOf(library, folder.Id) is not { } is_ || is_.ParentId != into || !library.MovePlaylistFolder(folder.Id, was.ParentId))
                return;
            if (is_.Name == now)
                library.RenamePlaylistFolder(folder.Id, was.Name);
        }, $"Moved {was.Name} to {PathOf(library, into)}.{Taken(was.Name, now)}");
    }

    private static MarkJob Stays(LibraryDatabase library, string name, long? into) => OnPlaylists(false, () => { }, $"{name} is in {PathOf(library, into)} already.");

    public static MarkJob Delete(LibraryDatabase library, PlaylistInfo playlist)
    {
        var removed = library.RemovePlaylist(playlist.Id);
        return OnPlaylists(removed.Ids.Count > 0, () => library.PutBack(removed), $"Deleted the playlist {playlist.Name}. Its songs stay.");
    }

    public static MarkJob DeleteFolder(LibraryDatabase library, PlaylistFolder folder)
    {
        var removed = library.RemovePlaylistFolder(folder.Id);
        return OnPlaylists(true, () => library.PutBack(removed), $"Deleted the folder {folder.Name}{(removed.Ids.Count == 0 ? "." : $", with {(removed.Ids.Count == 1 ? "1 playlist" : $"{removed.Ids.Count} playlists")}. Their songs stay.")}");
    }

    /// <summary>
    /// Puts songs of a playlist before or after one of them, in the order they were in. A song that's in
    /// it twice is moved from, and to, its first place: the one it's listed at.
    /// </summary>
    public static MarkJob Reorder(LibraryDatabase library, PlaylistInfo playlist, IReadOnlyList<string> paths, string beside, bool after, string songs)
    {
        var were = library.GetPlaylistEntries(playlist.Id);
        var first = were.Select((e, at) => (e.EntryId, e.Path, At: at)).DistinctBy(e => e.Path, StringComparer.Ordinal).ToDictionary(e => e.Path, StringComparer.Ordinal);
        if (!first.TryGetValue(beside, out var there))
            return OnPlaylists(false, () => { }, $"{playlist.Name} has changed: nothing was moved.");
        library.MovePlaylistEntries(playlist.Id, paths.Where(first.ContainsKey).Select(p => first[p].EntryId), there.At + (after ? 1 : 0));
        var left = library.GetPlaylistEntries(playlist.Id).Select(e => e.Path).ToList();
        return OnPlaylists(!left.SequenceEqual(were.Select(e => e.Path), StringComparer.Ordinal), () =>
        {
            var now = library.GetPlaylistEntries(playlist.Id);
            if (!left.SequenceEqual(now.Select(e => e.Path), StringComparer.Ordinal))
                return;
            // By song: an entry taken out and put back since has another number.
            var by = now.GroupBy(e => e.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => new Queue<long>(g.Select(e => e.EntryId)), StringComparer.Ordinal);
            library.OrderPlaylist(playlist.Id, were.Select(e => by[e.Path].Dequeue()).ToList());
        }, $"Moved {songs} in {playlist.Name}.");
    }

    private static PlaylistFolder? FolderOf(LibraryDatabase library, long id) => library.GetPlaylistFolders().FirstOrDefault(f => f.Id == id);

    /// <summary>"Setlists › 2026", or "the top".</summary>
    private static string PathOf(LibraryDatabase library, long? folder) => folder is null ? "the top" : string.Join(" › ", library.PlaylistFolderPath(folder));

    private static string Taken(string wanted, string got) => wanted.Trim() == got ? "" : " The name was taken, so it has a number.";
}
