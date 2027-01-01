using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// The selected songs' covers, when they don't share one, listed in the cover's menu (#609): one
/// of them chosen, every selected song gets it. As with a tag's values (#606), it waits for Save.
/// </summary>
public partial class MainWindow
{
    private CoverLook? _look;
    private CancellationTokenSource? _looking;
    private readonly List<Control> _coverItems = [];   // in the cover's menu, made for these songs

    /// <summary>The covers are being looked at, or have been (for tests).</summary>
    internal Task CoversLooked { get; private set; } = Task.CompletedTask;

    /// <summary>New covers the songs have that aren't in their files yet.</summary>
    private List<NewCover> NewCovers => CoverSongs.Select(r => r.Cover).OfType<NewCover>()
        .Where(c => _look?.Covers.Any(l => l.Key == c.Key) != true).DistinctBy(c => c.Key).Take(CoverLook.Most).ToList();

    /// <summary>Whether there's a cover to choose: the songs differ, now or in what was saved.</summary>
    private bool HasCoverChoice => _look is { } look && look.Different + NewCovers.Count is var covers && (covers > 1 || covers == 1 && look.Without > 0);

    /// <summary>The new cover every one of the songs will have with Save; those that have it in their files wait for nothing.</summary>
    private NewCover? CoverForAll
    {
        get
        {
            var songs = CoverSongs;
            var given = songs.Select(r => r.Cover).OfType<NewCover>().ToList();
            return given.Count > 0 && given.All(c => c.Key == given[0].Key)
                && given.Count + (_look?.Covers.FirstOrDefault(c => c.Key == given[0].Key)?.Songs ?? 0) >= songs.Count ? given[0] : null;
        }
    }

    /// <summary>Looks at the songs' covers in the background, once the selection has settled.</summary>
    private void LookAtCovers(IReadOnlyList<SongRow> songs)
    {
        _looking?.Cancel();
        _looking = null;
        var paths = songs.Count is > 1 and <= CoverLook.MostSongs ? songs.Select(r => r.Path).ToList() : [];
        if (_look?.Paths.SequenceEqual(paths, StringComparer.Ordinal) == false)
            _look = null;
        if (paths.Count == 0)
            return;
        var looking = _looking = new CancellationTokenSource();
        CoversLooked = LookAsync(looking.Token);

        async Task LookAsync(CancellationToken stop)
        {
            try
            {
                await Task.Delay(200, stop);
                var look = await Task.Run(() => CoverLook.Read(paths, () => _busy, stop), stop);
                if (stop.IsCancellationRequested)
                    return;
                _look = look;
                ShowCoverWords();
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    /// <summary>"3 different covers. Press the cover to give one of them to all."</summary>
    private string CoverChoiceWords()
    {
        int covers = _look!.Different + NewCovers.Count, without = _look.Without, songs = _look.Paths.Count;
        return covers == 1 ? $"{without:N0} of the {songs:N0} songs {(without == 1 ? "has" : "have")} no cover. Press the cover to give {(without == 1 ? "it" : "them")} the others'."
            : $"{covers:N0} different covers{(without > 0 ? $", and {Count(without, "song")} with none" : "")}. Press the cover to give one of them to all.";
    }

    /// <summary>The covers to choose from, at the top of the cover's menu.</summary>
    private void ListCovers()
    {
        var menu = (MenuFlyout)CoverButton.Flyout!;
        foreach (var old in _coverItems)
            menu.Items.Remove(old);
        _coverItems.Clear();
        if (!HasCoverChoice)
            return;
        var songs = CoverSongs;
        var look = _look!;
        Add(new TextBlock { Text = $"{SongTools.Keep}  each song's own", FontStyle = FontStyle.Italic }, $"{SongTools.Keep}, each song's own", songs.All(r => r.Cover is null), ForgetCover);
        string? chosen = CoverForAll?.Key;
        foreach (var cover in look.Covers)
            AddCover(cover.Songs == 1 && RowAt(cover.Song)?.Title is { Length: > 0 } title ? title : Count(cover.Songs, "song"), cover.About, cover.Small, cover.Key, () => _ = BorrowCoverAsync(cover.Song));
        foreach (var cover in NewCovers)
            AddCover("New, not saved yet", CoverImages.Describe(cover.Picture), cover.Picture, cover.Key, () => _ = GiveAllAsync(cover));
        if (look.Different > look.Covers.Count)
            Insert(new MenuItem { Header = $"and {look.Different - look.Covers.Count:N0} more", IsEnabled = false });
        Insert(new Separator());

        void AddCover(string name, string about, byte[] picture, string key, Action choose)
        {
            var words = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = name, MaxWidth = 240, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = about, Classes = { "muted" }, FontSize = 11 },
                },
            };
            var image = new Image { Source = Picture(picture, 96), Width = 48, Height = 48, Stretch = Stretch.UniformToFill };
            Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 2), Children = { image, words } }, $"{name}, {about}", key == chosen, choose);
        }

        void Add(Control header, string name, bool isChosen, Action choose)
        {
            var item = new MenuItem { Header = header, ToggleType = MenuItemToggleType.Radio, IsChecked = isChosen };
            AutomationProperties.SetName(item, name);
            item.Click += (_, _) => choose();
            Insert(item);
        }

        void Insert(Control item)
        {
            menu.Items.Insert(_coverItems.Count, item);
            _coverItems.Add(item);
        }
    }

    /// <summary>
    /// The cover this song has, for all the selected ones. As it is, even a big one: the songs that
    /// have it keep it untouched, and the others get the very same.
    /// </summary>
    internal Task BorrowCoverAsync(string song)
    {
        if (_busy)
            return Task.CompletedTask;
        var songs = CoverSongs.ToList();
        string title = RowAt(song)?.Title is { Length: > 0 } named ? named : Path.GetFileName(song);
        return Working = Run(async () =>
        {
            var cover = await Task.Run(() => AlbumArtFinder.Find(song)?.Data is { } data && CoverImages.ForSongs(data, int.MaxValue) is { } picture
                ? new NewCover(picture, $"From “{title}”") : null);
            if (cover is null)
                StatusText.Text = $"Couldn't read the cover of “{title}”.";
            else
                await GiveAndSayAsync(songs, cover);
        });
    }

    /// <summary>A new cover some of the selected songs have already, for the others too.</summary>
    private Task GiveAllAsync(NewCover cover)
    {
        var songs = CoverSongs.ToList();
        return _busy ? Task.CompletedTask : Working = Run(() => GiveAndSayAsync(songs, cover));
    }
}
