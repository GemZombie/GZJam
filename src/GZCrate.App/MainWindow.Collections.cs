using Avalonia.Controls;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>Collections (#573): albums by many artists marked as such in their files, or the mark taken off, one or all that are listed.</summary>
public partial class MainWindow
{
    /// <summary>Shows Mark collections; tests answer it themselves.</summary>
    internal Func<CollectionWindow, Task<IReadOnlyList<CollectionChoice>?>> ShowCollections { get; set; }

    /// <summary>The menu items that say whether the album is marked, up to date (tests wait on it).</summary>
    internal Task MarkShown { get; private set; } = Task.CompletedTask;

    private void SetUpCollections()
    {
        CollectionMenu.Click += async (_, _) => await MarkCollectionsAsync();
        AlbumCollectionItem.Click += async (_, _) => await MarkCollectionsAsync();
        ToolsMenu.SubmenuOpened += (_, e) =>
        {
            if (e.Source == ToolsMenu)   // not a menu inside it
                MarkShown = ShowMarkAsync();
        };
        AlbumMenu.Opened += (_, _) => MarkShown = ShowMarkAsync();
    }

    /// <summary>
    /// The album the selected songs are in as the menus tick it: a toggle for one album (#578), and
    /// for several the window that lists them.
    /// </summary>
    internal async Task ShowMarkAsync()
    {
        var album = AlbumsChosen() is [var one] && !one.IsMixed ? one : null;
        foreach (var item in new[] { CollectionMenu, AlbumCollectionItem })
        {
            item.Header = album is null ? "Mar_k collections…" : "Collection by various _artists…";
            item.ToggleType = album is null ? MenuItemToggleType.None : MenuItemToggleType.CheckBox;
            item.IsChecked = false;
        }
        bool marked = album is not null && await Task.Run(() => Collections.IsMarked(album));
        CollectionMenu.IsChecked = AlbumCollectionItem.IsChecked = marked;
    }

    /// <summary>The selected songs' albums, each whole.</summary>
    private List<Album> AlbumsChosen()
    {
        var whole = WholeAlbums();
        return Picked().Select(r => r.Folder).Distinct(StringComparer.Ordinal).Select(whole).OfType<Album>().ToList();
    }

    /// <summary>
    /// A folder's whole album: the library's, or in Files the one listed there. What a tool that
    /// works on albums takes the selected songs' folders for.
    /// </summary>
    private Func<string, Album?> WholeAlbums()
    {
        if (!_files)
            return AlbumIn;
        var listed = _listed.ToLookup(r => r.Folder, StringComparer.Ordinal);
        return folder => listed.Contains(folder) ? Album.InFolder(folder, listed[folder].Select(r => r.Track).ToList()) : null;
    }

    /// <summary>
    /// Marks albums as collections in their files, with the album artist Various Artists and the
    /// compilation tag, so every player knows them for one; or takes both out again. The selected
    /// songs say which albums, and each is done whole. One album is the other way round than it was,
    /// after a question; several are listed with a tick each, those by many artists. Undo puts the files back.
    /// </summary>
    internal Task MarkCollectionsAsync()
    {
        if (_store is not { } store || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        var here = AlbumsChosen();
        if (here is [{ IsMixed: true }])
        {
            StatusText.Text = "A mixed folder's songs come from many albums, so it isn't a collection of its own.";
            return Task.CompletedTask;
        }
        var albums = here.Count == 1 ? here : here.Where(a => a.IsCollection).ToList();
        if (albums.Count == 0)
        {
            StatusText.Text = "None of these albums is a collection of many artists.";
            return Task.CompletedTask;
        }
        if (WhyNotMark(albums) is { } why)
        {
            StatusText.Text = why;
            return Task.CompletedTask;
        }
        return Working = Run(async () =>
        {
            var marked = await Task.Run(() => albums.Select(a => (a, Collections.IsMarked(a))).ToList());
            List<(Album Album, bool Mark)> chosen;
            if (here.Count == 1)
            {
                var (album, isMarked) = marked[0];
                if (!await AskToMark(album, !isMarked))
                    return;
                chosen = [(album, !isMarked)];
            }
            else if (await ShowCollections(new CollectionWindow(marked)) is { Count: > 0 } choices)
                chosen = choices.Select(c => (c.Album, c.IsChosen)).ToList();
            else
                return;

            var songs = RowsIn(chosen.Select(c => c.Album).ToList());
            if (await WhyNotNowAsync(songs, "mark collections") is { } held)
            {
                StatusText.Text = held;
                return;
            }
            var marks = chosen.SelectMany(c => c.Album.Songs.Select(s => (s.Path, c.Mark))).ToDictionary(s => s.Path, s => s.Mark, StringComparer.Ordinal);
            var changes = songs.Where(s => marks.ContainsKey(s.Path)).ToDictionary(s => s.Path, s => Collections.Changes(s.Track, marks[s.Path]), StringComparer.Ordinal);
            var save = await Writing(chosen.Any(c => c.Mark) ? "Marking" : "Taking the mark off", changes.Count,
                (progress, stop) => TagSave.Write(store, changes, progress: progress, stop: stop), onLibrary: InLibrary(songs));
            _last = save;
            await ReloadAsync(save.Paths.ToHashSet(StringComparer.Ordinal));
            StatusText.Text = save.Stopped || save.NotWritten.Count > 0
                ? Said(save.Written, "Changed", save.NotWritten) + StoppedText(save.Stopped)
                : $"{SaidMarked(chosen)}: {Count(save.Written, "file")} changed.";
        });
    }

    private Task<bool> AskToMark(Album album, bool mark)
    {
        string files = album.Songs.Count == 1 ? "its file" : $"its {album.Songs.Count:N0} files";
        bool various = album.Songs.Any(s => Collections.IsVarious(s.AlbumArtist));
        return mark
            ? Ask("Mark as a collection", $"Mark “{album.Name}” as a collection?\n\nThe album artist “Various Artists” and the compilation tag go into {files}, so other players keep the album together too. "
                + "The songs keep their own artists. Choose it again to take the mark off.", "Mark")
            : Ask("Not a collection", $"Take the collection mark off “{album.Name}”?\n\nThe compilation tag{(various ? " and the album artist “Various Artists” come" : " comes")} out of {files}. "
                + "The songs keep their own artists.", "Take it off");
    }

    /// <summary>"Marked 2 albums as collections, and took the mark off “Basie”".</summary>
    private static string SaidMarked(IReadOnlyList<(Album Album, bool Mark)> chosen)
    {
        string Which(List<Album> albums) => albums.Count == 1 ? $"“{albums[0].Name}”" : $"{albums.Count:N0} albums";
        var on = chosen.Where(c => c.Mark).Select(c => c.Album).ToList();
        var off = chosen.Where(c => !c.Mark).Select(c => c.Album).ToList();
        string marked = on.Count == 0 ? "" : $"Marked {Which(on)} as {(on.Count == 1 ? "a collection" : "collections")}";
        return off.Count == 0 ? marked : on.Count == 0 ? $"Took the collection mark off {Which(off)}" : $"{marked}, and took the mark off {Which(off)}";
    }

    private string? WhyNotMark(IReadOnlyList<Album> albums)
    {
        var songs = RowsIn(albums);
        return songs.Any(s => s.IsChanged) ? "Save or revert the changes first: this writes into the files."
            : Held(songs) ? WhyHeld("mark collections")
            : null;
    }

    private List<SongRow> RowsIn(IReadOnlyList<Album> albums)
    {
        if (!_files)
            return RowsOf(albums);
        var paths = albums.SelectMany(a => a.Songs).Select(s => s.Path).ToHashSet(StringComparer.Ordinal);
        return _listed.Where(r => paths.Contains(r.Path)).ToList();
    }
}
