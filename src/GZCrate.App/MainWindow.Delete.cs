using Avalonia.Input;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Deleting songs and folders (#570): it always asks, says what goes with them, and puts them in the
/// Recycle Bin, never away for good. GZJam's library lets go of them, and Undo brings it all back.
/// </summary>
public partial class MainWindow
{
    /// <summary>Where deleted files go (tests use a folder of their own).</summary>
    internal Bin Bin { get; set; } = Bin.Computers;

    /// <summary>Asks before deleting; tests answer it themselves.</summary>
    internal Func<MoveQuestion, Task<bool>> AskDelete { get; set; }

    private void SetUpDeleting()
    {
        DeleteMenu.Click += async (_, _) => await DeleteAsync();
        SongsDeleteItem.Click += async (_, _) => await DeleteAsync();
        AlbumDeleteItem.Click += async (_, _) => await DeleteAsync();
        DeleteFolderMenu.Click += async (_, _) => await DeleteFolderAsync(_folderItem?.Path);
        FolderDeleteItem.Click += async (_, _) => await DeleteFolderAsync(_menuFolder?.Path);
    }

    /// <summary>The Delete key (Command and Backspace on a Mac), for the list it's pressed in.</summary>
    private bool DeleteKey(KeyEventArgs e)
    {
        if (!IsDelete(e))
            return false;
        if (_files && FolderList.IsKeyboardFocusWithin)
            _ = DeleteFolderAsync(_folderItem?.Path);
        else if (SongGrid.IsKeyboardFocusWithin && PlaylistOpen is not null)
            TakeOut();
        else if (SongGrid.IsKeyboardFocusWithin || AlbumList.IsKeyboardFocusWithin)
            _ = DeleteAsync();
        else
            return false;
        return true;
    }

    private static bool IsDelete(KeyEventArgs e) =>
        e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None || OperatingSystem.IsMacOS() && e.Key == Key.Back && e.KeyModifiers == KeyModifiers.Meta;

    /// <summary>Delete…: the album open, folder and all, when all of it is selected; else the songs selected.</summary>
    internal Task DeleteAsync() => WholeAlbum() is { } folder ? DeleteFolderAsync(folder) : DeleteSongsAsync(Picked());

    internal Task DeleteSongsAsync(IReadOnlyList<SongRow> songs)
    {
        if (_store is not { } store || _busy || songs.Count == 0)
            return Task.CompletedTask;
        string? Held() => this.Held(songs) || _gzjamOpen && Roots is var roots && songs.Any(s => InMusic(s.Path, roots)) ? WhyHeld("delete songs in your music") : null;
        return DeleteAsync(() => DeleteJob.Plan(store, songs.Select(s => s.Path).ToList(), ServerDownloads(store.Library), Bin), Held,
            plan => AboutDeleting(plan, plan.Songs.Count == 1 ? These(songs.Where(s => s.Path == plan.Songs[0]).ToList()) : Count(plan.Songs.Count, "song"),
                songs.Count(s => s.IsChanged && plan.Songs.Contains(s.Path))),
            job => $"Moved {Count(job.Songs.Count, "song")} to the {RecycleBin.Name}.");
    }

    /// <summary>A folder and everything in it.</summary>
    internal Task DeleteFolderAsync(string? folder)
    {
        if (_store is not { } store || _busy || folder is null || !MayChange(folder, "delete a folder in your music"))
            return Task.CompletedTask;
        folder = Path.TrimEndingDirectorySeparator(folder);
        string name = Path.GetFileName(folder);
        return DeleteAsync(() => DeleteJob.PlanFolder(store, folder, ServerDownloads(store.Library), Bin),
            () => LibraryCame || _gzjamOpen && InMusic(folder, Roots) ? WhyHeld("delete a folder in your music") : null,
            plan => AboutDeleting(plan, $"the folder {name}", _changed.Count(r => FileSources.IsIn(r.Path, folder))),
            _ => $"Moved the folder {name} to the {RecycleBin.Name}.");
    }

    private Task DeleteAsync(Func<DeletePlan> look, Func<string?> held, Func<DeletePlan, MoveQuestion> about, Func<DeleteJob, string> said)
    {
        if (_store is not { } store)
            return Task.CompletedTask;
        if (held() is { } waits)
        {
            StatusText.Text = waits;
            return Task.CompletedTask;
        }
        return Working = Run(async () =>
        {
            StatusText.Text = "Looking at the files…";
            var plan = await Task.Run(look);
            if (plan.WhyNot is { } why)
            {
                StatusText.Text = why;
                return;
            }
            if (!await AskDelete(about(plan)))
            {
                StatusText.Text = "";
                return;
            }
            _gzjamOpen = _isGZJamOpen();
            if ((held() ?? (_gzjamOpen && await Task.Run(() => store.Library.KeptFor(plan.Songs).Count > 0) ? WhyHeld("delete these songs") : null)) is { } now)
            {
                StatusText.Text = now;   // GZJam opened meanwhile, or keeps something for a song outside the music
                return;
            }
            await StopListingAsync();
            var roots = Roots;
            // The folder listed stays when its last song goes, and so do the music folders.
            var keep = PathsOf(roots).Concat(_files && _folder is { } here ? [here] : []).ToList();
            bool music = plan.Songs.Any(s => InMusic(s, roots)) || plan.Given.Any > 0;
            var job = await Writing("Deleting", plan.Work, (progress, stop) => InBackground(() => DeleteJob.Run(store, plan, keep, Bin, progress, stop)),
                noun: plan.Folder is null ? "song" : "folder", onLibrary: music);
            if (job.Deleted)
            {
                _last = job;
                await AfterDeletedAsync(job.Songs, job.Folder);
            }
            else
                await ListAgainAsync();
            StatusText.Text = (job.Deleted ? said(job) : "Nothing was deleted.") + Failed([.. job.NotDeleted, .. plan.Stay]) + StoppedText(job.Stopped);
        });
    }

    private static MoveQuestion AboutDeleting(DeletePlan plan, string what, int changed)
    {
        int songs = plan.Songs.Count, others = plan.Others.Count;
        var about = new List<string>();
        if (plan.Folder is not null)
            about.Add(songs + others == 0 ? "There's nothing in it." : songs == 0 ? $"No songs, {Count(others, "other file")}."
                : $"{Count(songs, "song")}{(plan.Folders > 1 ? $" in {Count(plan.Folders, "folder")}" : "")}{(others > 0 ? $", and {Count(others, "other file")}" : "")}.");
        else if (plan.Songs.Select(s => Path.GetDirectoryName(s)).Distinct(StringComparer.Ordinal).ToList() is var from)
            about.Add(from is [var one] ? $"From {one}" : $"From {Count(from.Count, "folder")}");
        bool single = plan.Folder is not null || songs == 1;
        about.Add($"{(single ? "It goes" : "They go")} to the {RecycleBin.Name}{(plan.Folder is null && others > 0 ? $", with {Count(others, "cover or lyrics file", "covers and lyrics files")}" : "")}. Undo brings {(single ? "it" : "them")} back.");
        var warnings = new List<string>();
        var given = plan.Given;
        if (given.Any > 0)
        {
            string One(int n, string one, string many) => n == 0 ? "" : songs == 1 ? one : $"{n:N0} {(n == 1 ? one : many)}";
            string[] parts = [One(given.Hearts, "has a heart", "have a heart"), One(given.InPlaylists, "is in a playlist", "are in playlists"),
                One(given.More, "has cues, labels or other notes of yours", "have cues, labels or other notes of yours")];
            var said = parts.Where(p => p.Length > 0).ToList();
            string list = said.Count == 1 ? said[0] : $"{string.Join(", ", said.SkipLast(1))} and {said[^1]}";
            warnings.Add($"{(songs == 1 ? "It " : "")}{list}. GZJam lets go of that too.");
        }
        if (changed > 0)
            warnings.Add($"{Count(changed, "song")} {(changed == 1 ? "has" : "have")} changes not saved, which are forgotten.");
        if (plan.Stay.Count > 0)
            warnings.Add($"{Count(plan.Stay.Count, "song")} {(plan.Stay.Count == 1 ? "stays" : "stay")}: {string.Join(", ", plan.Stay.Select(s => s.Why).Distinct())}.");
        return new MoveQuestion($"Delete {what}?", string.Join("\n", about), string.Join(" ", warnings), false);
    }

    /// <summary>The songs are gone from every list, and Files from a folder that is.</summary>
    private async Task AfterDeletedAsync(IReadOnlyCollection<string> songs, string? folder)
    {
        foreach (string song in songs)
            ForgetRow(song);
        if (_folder is { } listed && folder is not null && FileSources.IsIn(listed, folder))
            await FollowAsync(Path.GetDirectoryName(folder)!);
        ListeningLeaves(songs);
        await ReloadAsync();
        ShowFolderChosen(scroll: _files && folder is not null);
    }
}
