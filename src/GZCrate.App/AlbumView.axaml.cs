using Avalonia.Controls;
using Avalonia.Threading;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// The screen for fixing one album (#76, step 3): GZCrate's proposal, changeable, what saving
/// writes, one Save, and Undo. Nothing is written while GZJam is open: a file it's playing must
/// never change under it (writing while it runs comes later, through GZJam itself).
/// </summary>
public partial class AlbumView : UserControl
{
    private readonly AlbumFix? _fix;
    private readonly LibraryDatabase? _database;
    private readonly Func<bool> _gzjamOpen = () => false;
    private readonly MusicBrainz? _musicBrainz;
    private TagSave? _saved;
    private bool _busy;
    private byte[]? _cover;   // the chosen release's, offered when the album has no picture

    /// <summary>For the visual designer.</summary>
    public AlbumView() => InitializeComponent();

    internal AlbumView(AlbumFix fix, LibraryDatabase database, Func<bool> gzjamOpen, MusicBrainz? musicBrainz = null) : this()
    {
        _fix = fix;
        _database = database;
        _gzjamOpen = gzjamOpen;
        _musicBrainz = musicBrainz;
        LookupButton.IsVisible = musicBrainz is not null;
        LookupButton.Click += async (_, _) => await LookUpAsync();
        ReleaseList.SelectionChanged += async (_, _) =>
        {
            if (ReleaseList.SelectedItem is Release release)
                await TakeAsync(release);
        };
        CoverCheck.IsCheckedChanged += (_, _) => Refresh();
        AlbumName.Text = fix.Album.Name;
        AlbumFolder.Text = fix.Album.Folder;
        Cover.SongPath = fix.Album.FirstSong;
        FieldList.ItemsSource = fix.Fields;
        SongList.ItemsSource = fix.Songs;
        fix.Changed += Refresh;
        BackButton.Click += (_, _) => Back?.Invoke(_saved is not null);
        SaveButton.Click += async (_, _) => await SaveAsync();
        UndoButton.Click += async (_, _) => await UndoAsync();
        Refresh();

        // GZJam opening or closing changes whether Save can: look now and then while this is shown.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => Refresh();
        AttachedToVisualTree += (_, _) => timer.Start();
        DetachedFromVisualTree += (_, _) => timer.Stop();
    }

    /// <summary>Back to the album list; true if anything was saved (the list reads the library again).</summary>
    internal event Action<bool>? Back;

    /// <summary>Done when the last Save or Undo is (tests wait on it).</summary>
    internal Task Working { get; private set; } = Task.CompletedTask;

    internal AlbumFix? Fix => _fix;

    private void Refresh()
    {
        if (_fix is null || _busy || _saved is not null)
            return;
        int files = _fix.Changes().Count;
        bool cover = CoverToSave is not null;
        string? why = _fix.Problem
            ?? (files == 0 && !cover ? "Nothing to change: the songs already say this." : null)
            ?? (_gzjamOpen() ? "Close GZJam to save. GZCrate never changes a file GZJam might be playing." : null);
        SaveButton.IsEnabled = why is null;
        SaveButton.Content = files <= 1 ? "Save" : $"Save {files} files";
        string writes = files == 0 ? "" : files == 1 ? "writes the tags into 1 file" : $"writes the tags into {files} files";
        SaveText.Text = why ?? "Saving " + writes + (cover ? (files > 0 ? " and saves" : "saves") + " the cover in the folder" : "") + ".";
    }

    private Task SaveAsync()
    {
        if (_fix is null || _database is null || _busy)
            return Task.CompletedTask;
        return Working = Run(async () =>
        {
            var changes = _fix.Changes();
            var database = _database;
            var cover = CoverToSave is { } picture ? (_fix.Album.FullFolder, picture) : ((string, byte[])?)null;
            var save = await Task.Run(() => TagSave.Write(database, changes, cover));
            _saved = save;
            UndoButton.IsVisible = save.Written > 0 || save.CoverSaved is not null;
            SaveText.Text = Said(save.Written, "Saved", save.NotWritten) + (save.CoverSaved is not null ? " The cover is in the folder." : "");
            LookupButton.IsEnabled = false;
            ReleaseList.IsEnabled = CoverCheck.IsEnabled = false;
            SaveButton.IsEnabled = false;
        });
    }

    private Task UndoAsync()
    {
        if (_saved is not { } saved || _busy)
            return Task.CompletedTask;
        return Working = Run(async () =>
        {
            var failed = await Task.Run(saved.Undo);
            UndoButton.IsVisible = false;
            SaveText.Text = Said(saved.Written - failed.Count, "Put back", failed);
            SaveButton.IsEnabled = false;
        });
    }

    /// <summary>The cover to save with the tags, if one's offered and ticked.</summary>
    private byte[]? CoverToSave => CoverCheck.IsVisible && CoverCheck.IsChecked == true ? _cover : null;

    /// <summary>Asks MusicBrainz for the album as the fields above name it.</summary>
    internal Task LookUpAsync()
    {
        if (_fix is null || _musicBrainz is not { } musicBrainz || _busy || _saved is not null)
            return Task.CompletedTask;
        string album = _fix.Fields[0].WillBe ?? _fix.Album.Name;
        string? artist = _fix.Fields[1].WillBe ?? (_fix.Album.Artist is "Various artists" ? null : _fix.Album.Artist);
        return Working = Run(async () =>
        {
            LookupText.Text = "Looking it up…";
            ReleaseList.ItemsSource = null;
            try
            {
                var releases = await musicBrainz.SearchAsync(album, artist);
                ReleaseList.ItemsSource = releases;
                ReleaseList.IsVisible = releases.Count > 0;
                LookupText.Text = releases.Count > 0
                    ? "Pick the record these songs came from."
                    : "MusicBrainz doesn't know this album. Change its name or artist above, then look again.";
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                LookupText.Text = Busy(e) ? "MusicBrainz is busy. Try again in a minute."
                    : $"Couldn't reach MusicBrainz ({e.Message}). Check the internet connection and look again.";
            }
        });
    }

    /// <summary>Takes a release as the album: its names, year, the songs' numbers, and its cover if the album has none.</summary>
    private Task TakeAsync(Release release)
    {
        if (_fix is null || _musicBrainz is not { } musicBrainz || _busy)
            return Task.CompletedTask;
        return Working = Run(async () =>
        {
            LookupText.Text = $"Reading \"{release.Title}\"…";
            try
            {
                var (tracks, first) = await musicBrainz.TracksAsync(release.Id);
                int matched = _fix.Take(release, tracks, first);
                int songs = _fix.Songs.Count;
                LookupText.Text = $"Matched {matched} of {songs} songs to \"{release.Title}\" by title."
                    + (matched < songs ? " The others keep their numbers: check them below." : "");

                string firstSong = _fix.Album.FirstSong;
                _cover = await Task.Run(() => AlbumArtFinder.Find(firstSong)) is null ? await musicBrainz.FrontCoverAsync(release.Id) : null;
                CoverCheck.IsVisible = _cover is not null;
                CoverCheck.IsChecked = _cover is not null;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                LookupText.Text = Busy(e) ? "MusicBrainz is busy. Pick it again in a minute."
                    : $"Couldn't read it from MusicBrainz ({e.Message}). Pick it again to retry.";
                ReleaseList.SelectedItem = null;
            }
        });
    }

    private static bool Busy(Exception e) => e is HttpRequestException { StatusCode: System.Net.HttpStatusCode.ServiceUnavailable };

    private async Task Run(Func<Task> work)
    {
        _busy = true;
        SaveButton.IsEnabled = UndoButton.IsEnabled = BackButton.IsEnabled = false;
        try
        {
            await work();
        }
        finally
        {
            _busy = false;
            UndoButton.IsEnabled = BackButton.IsEnabled = true;
            Refresh();
        }
    }

    /// <summary>"Saved 12 files." or "Saved 11 files. 1 couldn't be: Song.mp3 (the file is read-only)."</summary>
    private static string Said(int done, string what, IReadOnlyList<(string Path, string Why)> failed)
    {
        string text = $"{what} {(done == 1 ? "1 file" : $"{done} files")}.";
        if (failed.Count > 0)
            text += $" {failed.Count} couldn't be: " + string.Join("; ", failed.Take(3).Select(f => $"{Path.GetFileName(f.Path)} ({f.Why})"))
                + (failed.Count > 3 ? $"; and {failed.Count - 3} more" : "") + ".";
        return text;
    }
}
