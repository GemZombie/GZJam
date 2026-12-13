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
    private TagSave? _saved;
    private bool _busy;

    /// <summary>For the visual designer.</summary>
    public AlbumView() => InitializeComponent();

    internal AlbumView(AlbumFix fix, LibraryDatabase database, Func<bool> gzjamOpen) : this()
    {
        _fix = fix;
        _database = database;
        _gzjamOpen = gzjamOpen;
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
        string? why = _fix.Problem
            ?? (files == 0 ? "Nothing to change: the songs already say this." : null)
            ?? (_gzjamOpen() ? "Close GZJam to save. GZCrate never changes a file GZJam might be playing." : null);
        SaveButton.IsEnabled = why is null;
        SaveButton.Content = files <= 1 ? "Save" : $"Save {files} files";
        SaveText.Text = why ?? (files == 1 ? "Saving writes the tags into 1 file." : $"Saving writes the tags into {files} files.");
    }

    private Task SaveAsync()
    {
        if (_fix is null || _database is null || _busy)
            return Task.CompletedTask;
        return Working = Run(async () =>
        {
            var changes = _fix.Changes();
            var database = _database;
            var save = await Task.Run(() => TagSave.Write(database, changes));
            _saved = save;
            UndoButton.IsVisible = save.Written > 0;
            SaveText.Text = Said(save.Written, "Saved", save.NotWritten);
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
