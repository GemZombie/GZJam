using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using GZJam.UI;
using GZJam.UI.Controls;

namespace GZCrate.App;

/// <summary>
/// The selected songs' cover (#568): drop a picture on it, from a folder or a web page, or press
/// it to choose or paste one. The new cover shows at once and goes into the songs with Save, as
/// their tags do: it waits with them, moves with them, and Undo puts the old one back.
/// </summary>
public partial class MainWindow
{
    private NewCover? _shownCover;   // the one NewCover's picture was made from

    /// <summary>What fetches a picture dragged from a web page (tests answer it themselves).</summary>
    internal Func<HttpClient> WebClient { get; set; } = DroppedPicture.NewClient;

    /// <summary>Asks for a picture file (tests answer it themselves); null: none chosen.</summary>
    internal Func<Task<string?>> AskPicture { get; set; } = () => Task.FromResult<string?>(null);

    /// <summary>The songs a new cover is for: the selected ones, or all of the album when none is.</summary>
    private IReadOnlyList<SongRow> CoverSongs => _selected.Count > 0 ? _selected : _album is not null ? Songs.ToList() : [];

    /// <summary>How many different new covers wait for Save.</summary>
    private int Covers => _changed.Where(r => r.Cover is not null).Select(r => r.Cover).Distinct().Count();

    private void SetUpCover()
    {
        AskPicture = async () => (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a cover",
            FileTypeFilter = [new FilePickerFileType("Pictures") { Patterns = DroppedPicture.Extensions.Select(e => "*" + e).ToList(), MimeTypes = ["image/*"], AppleUniformTypeIdentifiers = ["public.image"] }],
            SuggestedStartLocation = CoverSongs is [var first, ..] ? await StorageProvider.TryGetFolderFromPathAsync(first.Folder) : null,
        })).FirstOrDefault()?.TryGetLocalPath();
        CoverChooseItem.Click += async (_, _) => await ChooseCoverAsync();
        CoverPasteItem.Click += async (_, _) => await PasteCoverAsync();
        CoverFullItem.Click += (_, _) => CoverAtFullSize();
        CoverBackItem.Click += (_, _) => ForgetCover();
        FillAsWanted(CoverButton, _ => ShowCoverMenu());
        CoverButton.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.V || e.KeyModifiers != (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control))
                return;
            e.Handled = true;
            await PasteCoverAsync();
        };

        // Anything else dropped here does what it does in the rest of the window: a song's folder opens.
        DragDrop.SetAllowDrop(CoverRow, true);
        CoverRow.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            bool takes = TakesCover(e.DataTransfer);
            CoverDrop.IsVisible = takes;
            if (!takes)
                return;
            e.DragEffects = e.DragEffects.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : e.DragEffects & DragDropEffects.Link;
            e.Handled = true;
        });
        CoverRow.AddHandler(DragDrop.DragLeaveEvent, (_, _) => CoverDrop.IsVisible = false);
        CoverRow.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            CoverDrop.IsVisible = false;
            if (!TakesCover(e.DataTransfer))
                return;
            e.Handled = true;
            await TakeCoverAsync(DroppedPicture.In(e.DataTransfer), "There's no picture in what was dropped.");
        });
    }

    private bool TakesCover(IDataTransfer dropped) => !_busy && CoverSongs.Count > 0 && DroppedPicture.MayHold(dropped);

    internal async Task ChooseCoverAsync()
    {
        if (!_busy && CoverSongs.Count > 0 && await AskPicture() is { } path)
            await TakeCoverAsync(DroppedPicture.OfFile(path), "");
    }

    internal async Task PasteCoverAsync()
    {
        if (_busy || CoverSongs.Count == 0 || Clipboard is not { } clipboard)
            return;
        using var copied = await clipboard.TryGetDataAsync();
        await TakeCoverAsync(copied is null ? null : await DroppedPicture.InAsync(copied), "There's no picture to paste. Copy one first, then paste it here.");
    }

    /// <summary>Reads the picture and gives it to the songs, or says why it can't be their cover.</summary>
    internal Task TakeCoverAsync(DroppedPicture? dropped, string none)
    {
        if (_busy)
            return Task.CompletedTask;
        if (dropped is null)
        {
            StatusText.Text = none;
            return Task.CompletedTask;
        }
        var songs = CoverSongs.ToList();
        return Working = Run(async () =>
        {
            if (dropped.Web is { } web)
                StatusText.Text = $"Getting the picture from {web.Host}…";
            var client = WebClient;
            var (data, why) = await Task.Run(() => dropped.ReadAsync(client));
            var cover = data is null ? null : await Task.Run(() => GZCrate.App.NewCover.Of(data, dropped.From));
            if (cover is null)
            {
                StatusText.Text = $"Couldn't take the picture: {why ?? "GZCrate can't read it"}.";
                return;
            }
            await GiveAndSayAsync(songs, cover);
        });
    }

    private async Task GiveAndSayAsync(IReadOnlyList<SongRow> songs, NewCover cover)
    {
        int given = await GiveCoverAsync(songs, cover);
        Done(given == 0 ? $"{(songs.Count == 1 ? "The song has" : "The songs have")} this cover already."
            : $"A new cover for {Count(given, "song")}. Not saved yet.");
    }

    /// <summary>Gives the songs a new cover to save. How many: one that has it in its file already keeps it.</summary>
    private static async Task<int> GiveCoverAsync(IReadOnlyList<SongRow> songs, NewCover cover)
    {
        var paths = songs.Select(r => r.Path).ToList();
        var have = await Task.Run(() => paths.Where(p => GZCrate.App.NewCover.IsIn(p, cover.Picture)).ToHashSet(StringComparer.Ordinal));
        foreach (var row in songs)
            row.SetCover(have.Contains(row.Path) ? null : cover);
        return songs.Count(r => r.Cover is not null);
    }

    private void ShowCoverMenu()
    {
        var cover = _shownCover;
        CoverFullItem.IsVisible = cover?.Whole is not null;
        if (cover?.Whole is { } whole)
            CoverFullItem.Header = $"Keep it full size ({CoverImages.Describe(whole)})";
        ListCovers();
        CoverBackItem.IsVisible = cover is not null && !HasCoverChoice;   // < keep > is that, in the list
    }

    /// <summary>The new cover as it came, for each song given it.</summary>
    internal void CoverAtFullSize()
    {
        if (_busy || _shownCover is not { Whole: not null } cover)
            return;
        var full = cover.AtFullSize();
        foreach (var row in _changed.Where(r => r.Cover == cover).ToList())
            row.SetCover(full);
        Done("The new cover keeps its full size. Not saved yet.");
    }

    /// <summary>The selected songs keep the cover they have after all.</summary>
    internal void ForgetCover()
    {
        if (_busy)
            return;
        foreach (var row in CoverSongs)
            row.SetCover(null);
        Done("The new cover was forgotten.");
    }

    private void ShowCover()
    {
        var songs = CoverSongs;
        var cover = songs.FirstOrDefault()?.Cover;
        if (cover != _shownCover)
        {
            (NewCover.Source as Bitmap)?.Dispose();
            NewCover.Source = cover is null ? null : Picture(cover.Picture);
            _shownCover = cover;
        }
        NewCover.IsVisible = cover is not null;
        LookAtCovers(songs);
        ShowCoverWords();
        AlbumArt.SetCache(Cover, _files && _selected.FirstOrDefault() is { InLibrary: false } ? OtherArt : _art);
        Cover.SongPath = _selected.FirstOrDefault()?.Path ?? _album?.FirstSong;
    }

    /// <summary>What's said beside the cover, and the arrow on it when there are covers to choose from.</summary>
    private void ShowCoverWords()
    {
        var songs = CoverSongs;
        var cover = _shownCover ?? CoverForAll;
        CoverArrow.IsVisible = HasCoverChoice;
        CoverText.Text = cover is null
            ? songs.Count == 0 ? "" : HasCoverChoice ? CoverChoiceWords() : "Drop a picture here, or press the cover to choose one."
            : $"{cover.From}, {CoverImages.Describe(cover.Picture)}{(cover.Whole is { } whole && CoverImages.Size(whole) is var (w, h) ? $", made smaller from {w}×{h}" : "")}. "
                + $"Save puts it into {Count(songs.Count(r => r.Cover == cover), "song")}.";
    }

    private static Bitmap? Picture(byte[] picture, int width = 320)
    {
        try
        {
            using var stream = new MemoryStream(picture);
            return Bitmap.DecodeToWidth(stream, width);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    /// <summary>", and in place of cover.png" when the folder's own picture was replaced too.</summary>
    private static string InPlaceOf(IReadOnlyList<string> pictures) => pictures.Count switch
    {
        0 => "",
        1 => $", and in place of {Path.GetFileName(pictures[0])}",
        var n => $", and in place of the pictures in {n:N0} folders",
    };
}
