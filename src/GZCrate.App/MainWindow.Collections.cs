using GZJam.Library;

namespace GZCrate.App;

/// <summary>Collections (#573): albums by many artists marked as such in their files, one or all that are listed.</summary>
public partial class MainWindow
{
    /// <summary>Shows Mark as a collection; tests answer it themselves.</summary>
    internal Func<CollectionWindow, Task<IReadOnlyList<Album>?>> ShowCollections { get; set; }

    private void SetUpCollections()
    {
        CollectionMenu.Click += async (_, _) => await MarkCollectionsAsync();
        AlbumCollectionItem.Click += async (_, _) => await MarkCollectionsAsync();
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
    /// Writes the album artist Various Artists and the compilation tag into an album's files, so
    /// every player knows it for a collection. The selected songs say which albums, and each is
    /// done whole. One album is taken as the DJ says; of several, those with many artists that
    /// aren't marked yet. The albums are shown first, each with its artists, and Undo puts the files back.
    /// </summary>
    internal Task MarkCollectionsAsync()
    {
        if (_store is not { } store || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        var whole = WholeAlbums();
        var here = Picked().Select(r => r.Folder).Distinct(StringComparer.Ordinal).Select(whole).OfType<Album>().ToList();
        if (here is [{ IsMixed: true }])
        {
            StatusText.Text = "A mixed folder's songs come from many albums, so it isn't a collection of its own.";
            return Task.CompletedTask;
        }
        var maybe = here.Count == 1 ? here : here.Where(a => a.IsCollection).ToList();
        return Working = Run(async () =>
        {
            var albums = await Task.Run(() => maybe.Where(a => !Collections.SaysSo(a)).ToList());
            if (albums.Count == 0)
            {
                StatusText.Text = here.Count == 1 ? $"“{here[0].Name}” is marked as a collection already."
                    : maybe.Count == 0 ? "None of these albums is a collection of many artists."
                    : "The collections here are all marked already.";
                return;
            }
            if (WhyNotMark(albums) is { } why)
            {
                StatusText.Text = why;
                return;
            }
            if (await ShowCollections(new CollectionWindow(albums)) is not { Count: > 0 } chosen)
                return;
            var songs = RowsIn(chosen);
            if (await WhyNotNowAsync(songs, "mark collections") is { } held)
            {
                StatusText.Text = held;
                return;
            }
            var changes = songs.ToDictionary(s => s.Path, _ => Collections.Tags, StringComparer.Ordinal);
            var save = await Writing("Marking", changes.Count, (progress, stop) => TagSave.Write(store, changes, progress: progress, stop: stop), onLibrary: InLibrary(songs));
            _last = save;
            await ReloadAsync(save.Paths.ToHashSet(StringComparer.Ordinal));
            StatusText.Text = save.Stopped || save.NotWritten.Count > 0
                ? Said(save.Written, "Marked", save.NotWritten) + StoppedText(save.Stopped)
                : $"Marked {(chosen.Count == 1 ? $"“{chosen[0].Name}” as a collection" : $"{chosen.Count:N0} albums as collections")}: {Count(save.Written, "file")} changed.";
        });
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
