using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>What the DJ asked for with Rip: each song's tags and file, and the album's cover and disc.</summary>
internal sealed record RipOrder(CdAlbum Album, IReadOnlyList<RipStep> Steps, RipFormat Format, RipAlbum Files, bool Eject, string Folder);

/// <summary>
/// The CD in a drive, shown where an album's songs are (#41): its names, looked up when it's first
/// opened and changed as the DJ likes, where each song's file goes, and Rip, which hands the window
/// a <see cref="RipOrder"/>. A recording's songs (#523) are named and saved here the same way.
/// </summary>
public partial class CdView : UserControl
{
    private static readonly (RipFormat Format, string Text)[] Formats =
    [
        (RipFormat.Flac, "FLAC, exactly as on the CD"),
        (RipFormat.Mp3320, "MP3, 320 kbps"),
        (RipFormat.Mp3V0, "MP3, V0 (a little smaller)"),
    ];

    private string _file = RipSettings.DefaultFile;
    private RipSettings? _kept;
    private CdAlbum? _album;
    private IReadOnlyList<RipStep> _plan = [];
    private bool _showing, _ripping, _planQueued, _low;
    private CheckBox? _all;

    public CdView()
    {
        InitializeComponent();
        ShowKind(recording: false);
        foreach (string preset in (string[])[RipSettings.DefaultPattern, .. FileNamePattern.Presets.Where(p => p != RipSettings.DefaultPattern),
                     "%albumartist%/%album%/%track% - %artist% - %title%"])
        {
            var item = new MenuItem { Header = preset };
            item.Click += (_, _) => PatternBox.Text = preset;
            ((MenuFlyout)PatternButton.Flyout!).Items.Add(item);
        }
        MatchBox.SelectionChanged += async (_, _) =>
        {
            if (!_showing && MatchBox.SelectedItem is DiscMatch match)
                await TakeAsync(match);
        };
        LookupButton.Click += async (_, _) => await LookUpAsync(asked: true);
        SearchButton.Click += async (_, _) => await SearchAsync();
        SongYearsCheck.IsCheckedChanged += (_, _) =>
        {
            if (_showing || _album is null)
                return;
            _album.SongYears = SongYearsCheck.IsChecked == true;
            Keep();
        };
        FolderBox.TextChanged += (_, _) => Chosen();
        PatternBox.TextChanged += (_, _) => Chosen();
        FormatBox.SelectionChanged += (_, _) => Chosen();
        EjectCheck.IsCheckedChanged += (_, _) => Chosen();
        CoverCheck.IsCheckedChanged += (_, _) => ShowPlan();
        FolderButton.Click += async (_, _) => await ChooseFolderAsync();
        RipButton.Click += (_, _) => Rip();
        SongGrid.SelectionChanged += (_, _) =>
        {
            if (!_showing && SongGrid.SelectedIndex >= 0)
                SongChosen?.Invoke(SongGrid.SelectedIndex);
        };
        SongGrid.AddHandler(GotFocusEvent, (_, e) =>
        {
            if (e.Source is TextBox { DataContext: CdSong song })
                SongGrid.SelectedItem = song;   // typing its name chooses it
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        // In a column's header, so not a field of this class.
        _all = SongGrid.Columns[0].Header as CheckBox;
        if (_all is not null)
            _all.IsCheckedChanged += (_, _) =>
            {
                if (_showing || _album is null || _all.IsChecked is not { } all)
                    return;
                foreach (var song in _album.Songs)
                    song.Rip = all;
            };
    }

    internal MusicBrainz? MusicBrainz { get; set; }

    /// <summary>The DJ's music folders: the first is offered to rip into.</summary>
    internal IReadOnlyList<LibraryRoot> Roots { get; set; } = [];

    /// <summary>The albums the DJ has, to say when this one is among them.</summary>
    internal Func<IReadOnlyList<Album>> Albums { get; set; } = () => [];

    /// <summary>Why the window can't rip now ("Close GZJam to rip…"); null: it can.</summary>
    internal Func<string?> WhyNot { get; set; } = () => null;

    /// <summary>Shows the search window; the main window sets it, tests answer it.</summary>
    internal Func<LookupWindow, Task<LookupChoice?>> ShowLookup { get; set; } = _ => Task.FromResult<LookupChoice?>(null);

    /// <summary>The DJ went to a song's row.</summary>
    internal event Action<int>? SongChosen;

    /// <summary>Marks a song's row as the one chosen, without saying so.</summary>
    internal void ChooseSong(int song)
    {
        bool showing = _showing;
        _showing = true;
        SongGrid.SelectedIndex = song;
        _showing = showing;
    }

    /// <summary>Rip was pressed.</summary>
    internal event Action<RipOrder>? RipAsked;

    /// <summary>Done when the last look-up is, its cover too (tests wait on it).</summary>
    internal Task Working { get; private set; } = Task.CompletedTask;

    internal CdAlbum? Album => _album;

    internal IReadOnlyList<RipStep> Plan => _plan;

    /// <summary>Where the choices are kept (tests use their own).</summary>
    internal string SettingsFile
    {
        get => _file;
        set
        {
            _file = value;
            _kept = null;
        }
    }

    /// <summary>The choices kept from last time, read when first needed.</summary>
    private RipSettings Settings
    {
        get => _kept ??= RipSettings.Load(_file);
        set => _kept = value;
    }

    // ───────────── The disc ─────────────

    private bool IsRecording => _album?.IsRecording == true;

    /// <summary>A low window: where the songs go is two rows under everything, so the songs have more room.</summary>
    internal void SetLow(bool low)
    {
        RipBar.Padding = new Thickness(12, low ? 4 : 10);
        RipRows.Spacing = low ? 3 : 6;
        FormatBox.MinWidth = low ? 180 : 220;
        Choices.RowDefinitions[1].Height = new GridLength(low ? 3 : 6);
        Choices.RowDefinitions[3].Height = new GridLength(low ? 0 : 6);
        if (low == _low)
            return;
        _low = low;
        LowBar.Child = null;
        SongsPart.Children.Remove(RipBar);
        if (low)
            LowBar.Child = RipBar;
        else
            SongsPart.Children.Insert(0, RipBar);
        LowBar.IsVisible = low;
        RipBar.BorderThickness = new Thickness(0, low ? 0 : 1, 0, 0);

        // Into and Named side by side, and the button beside the format
        Choices.ColumnDefinitions[3].Width = new GridLength(low ? 12 : 0);
        Choices.ColumnDefinitions[5].Width = low ? GridLength.Star : new GridLength(0);
        int named = low ? 0 : 2, right = low ? 4 : 0;
        foreach (var (part, column) in new (Control, int)[] { (NamedText, 0), (PatternBox, 1), (PatternButton, 2) })
        {
            Grid.SetRow(part, named);
            Grid.SetColumn(part, right + column);
        }
        Grid.SetRow(AsText, low ? 2 : 4);
        Grid.SetRow(FormatPart, low ? 2 : 4);
        RipRow.Children.Remove(RipButton);
        Choices.Children.Remove(RipButton);
        (low ? Choices : RipRow).Children.Add(RipButton);
        Grid.SetRow(RipButton, low ? 2 : 0);
        Grid.SetColumn(RipButton, low ? 4 : 1);
        Grid.SetColumnSpan(RipButton, low ? 3 : 1);
        RipButton.HorizontalAlignment = low ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        ShowRipText();
    }

    /// <summary>In a low window, a line that says nothing takes no room.</summary>
    private void ShowRipText() => RipRow.IsVisible = !_low || !string.IsNullOrEmpty(RipText.Text);

    /// <summary>What's said of a CD, and what of a recording, which has no disc to look up or give back.</summary>
    private void ShowKind(bool recording)
    {
        KindText.Text = recording ? "Album" : "Audio CD";
        LookupButton.IsVisible = EjectCheck.IsVisible = !recording;
        int format = FormatBox.SelectedIndex;
        FormatBox.ItemsSource = Formats.Select(f => f.Format == RipFormat.Flac && recording ? "FLAC, exactly as recorded" : f.Text).ToList();
        FormatBox.SelectedIndex = format;
    }

    /// <summary>Shows a disc, and the first time, asks MusicBrainz what it is.</summary>
    internal void Show(CdAlbum album)
    {
        if (ReferenceEquals(_album, album))
        {
            ShowPlan();
            return;
        }
        if (_album is not null)
            _album.PropertyChanged -= OnAlbumChanged;
        _album = album;
        _showing = true;
        ShowKind(album.IsRecording);
        DataContext = album;
        album.SongYears = Settings.SongYears;
        SongYearsCheck.IsChecked = Settings.SongYears;
        FolderBox.Text = Settings.Folder.Length > 0 ? Settings.Folder : Roots.FirstOrDefault()?.Path ?? "";
        PatternBox.Text = Settings.Pattern;
        FormatBox.SelectedIndex = Math.Max(0, Array.FindIndex(Formats, f => f.Format == Settings.Format));
        EjectCheck.IsChecked = Settings.Eject;
        SongGrid.ItemsSource = album.Songs;
        _showing = false;
        album.PropertyChanged += OnAlbumChanged;
        ShowMatches();
        ShowCover();
        ShowPlan();
        if (album.Matches is null)
            _ = LookUpAsync(asked: false);
    }

    private void OnAlbumChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CdAlbum.Cover))
            ShowCover();
        else if (e.PropertyName is not (nameof(CdAlbum.ListName) or nameof(CdAlbum.ListSummary)))
            QueuePlan();
    }

    /// <summary>The files' names worked out again, once however many songs changed.</summary>
    private void QueuePlan()
    {
        if (_planQueued)
            return;
        _planQueued = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _planQueued = false;
            ShowPlan();
        });
    }

    /// <summary>
    /// Asks MusicBrainz which CD this is, by its disc ID. A release it knows fills in the names,
    /// unless the DJ typed some and didn't ask; one that's only about as long never takes the place
    /// of the disc's own names.
    /// </summary>
    internal Task LookUpAsync(bool asked)
    {
        if (_album is not { } album || MusicBrainz is not { } musicBrainz || album.IsRecording)
            return Task.CompletedTask;
        return Working = Look();

        async Task Look()
        {
            LookupButton.IsEnabled = false;
            LookupText.Text = "Asking MusicBrainz what it is…";
            string? failed = null;
            try
            {
                album.Matches = await musicBrainz.DiscAsync(album.Contents);
            }
            catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                album.Matches = [];
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                failed = e is HttpRequestException { StatusCode: System.Net.HttpStatusCode.ServiceUnavailable }
                    ? "MusicBrainz is busy: look up again in a minute."
                    : "Couldn't reach MusicBrainz: check the internet connection and look up again.";
            }
            LookupButton.IsEnabled = true;
            if (!ReferenceEquals(album, _album))
                return;   // another disc meanwhile
            if (failed is null && album.Matches is [var best, ..] && (asked || !album.Typed) && (best.IsExact || album.Contents.Text is null) && !_ripping)
                await TakeAsync(best);
            else
                ShowMatches();
            if (failed is not null)
                LookupText.Text = failed + (album.Contents.Text is not null ? " The names here are from the CD itself." : "");
        }
    }

    /// <summary>Takes a release's names, then its cover when it comes.</summary>
    internal Task TakeAsync(DiscMatch match)
    {
        if (_album is not { } album || _ripping)
            return Task.CompletedTask;
        album.Take(match);
        ShowMatches();
        return Working = CoverAsync(album, match);
    }

    private async Task CoverAsync(CdAlbum album, DiscMatch match)
    {
        album.Cover = null;
        if (MusicBrainz is not { } musicBrainz)
            return;
        CoverNone.Text = "Loading its cover…";
        int limit = CoverImages.Limit;
        byte[]? cover = null;
        string said = "MusicBrainz has no cover for it";
        try
        {
            cover = await Task.Run(async () => await musicBrainz.FrontCoverAsync(match.Release.Id) is { } data ? CoverImages.Shrink(data, limit) ?? data : null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            said = "Couldn't load its cover";
        }
        if (!ReferenceEquals(album.Match, match))
            return;   // another release picked meanwhile
        album.Cover = cover;
        if (cover is null && ReferenceEquals(album, _album))
            CoverNone.Text = said;
    }

    /// <summary>Finds the album by its name instead, when MusicBrainz doesn't know this pressing.</summary>
    internal async Task SearchAsync()
    {
        if (_album is not { } album || MusicBrainz is not { } musicBrainz || _ripping)
            return;
        if (await ShowLookup(new LookupWindow(musicBrainz, album.Name, album.Artist, album.Cover)) is not { } choice || !ReferenceEquals(album, _album))
            return;
        // The disc of the set a recording's songs are plainly on; else the one with as many songs as this one, else the first.
        var discs = choice.Tracks.GroupBy(t => t.Disc).OrderBy(d => d.Key).ToList();
        if (discs.Count == 0)
            return;
        var all = discs.Select(d => new DiscMatch(choice.Release with { FirstReleaseDate = choice.FirstReleaseDate ?? choice.Release.FirstReleaseDate, TrackCount = d.Count() },
            d.ToList(), d.Key, discs.Count, IsExact: false)).ToList();
        var match = (album.IsRecording
                ? all.Select(m => (Match: m, Guess: album.Guess(m))).Where(m => m.Guess.How is SongMatch.ByTitle or SongMatch.ByLength).OrderBy(m => m.Guess.Off).FirstOrDefault().Match
                : null)
            ?? all.FirstOrDefault(m => m.Tracks.Count == album.Songs.Count) ?? all[0];
        album.Matches = [.. album.IsRecording ? all : [match], .. (album.Matches ?? []).Where(m => m.Release.Id != match.Release.Id)];
        album.SongYears = choice.SongYears;
        _showing = true;
        SongYearsCheck.IsChecked = choice.SongYears;
        _showing = false;
        album.Take(match);
        ShowMatches();
        if (choice.Cover is { } cover)
            album.Cover = cover;
        if (!album.IsRecording && match.Tracks.Count != album.Songs.Count)
            LookupText.Text = $"That release has {match.Tracks.Count} songs and the CD {album.Songs.Count}: check the names.";
    }

    /// <summary>How a recording's songs got their names, and what to do where they're wrong (#563).</summary>
    private static string SaidOfSongs(CdAlbum album, DiscMatch match)
    {
        int songs = album.Songs.Count(s => s.Number > 0), tracks = match.Tracks.Count;
        string disc = match.Discs > 1 ? $"disc {match.Disc}'s" : "the album's";
        return album.Matched switch
        {
            SongMatch.Unknown => $"Which of {disc} {tracks} songs is this? Pick it with ▾ beside its title.",
            SongMatch.ByLength when songs == 1 => "Found on the album by its length: check that it's the right song. ▾ beside its title picks another.",
            SongMatch.ByLength => "Found on the album by their lengths: check the names. ▾ beside a title picks another song, and the ones after it follow on.",
            SongMatch.InOrder when songs != tracks => $"That release has {tracks} songs and the recording {songs}: check the names and the splits. ▾ beside a title picks another song, and the ones after it follow on.",
            _ => "The names are from MusicBrainz: check them.",
        };
    }

    /// <summary>The album's songs, to pick the one this row is (#563).</summary>
    private void OnPickSong(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CdSong song } button || SongMenu(song) is not { } menu)
            return;
        SongGrid.SelectedItem = song;
        menu.ShowAt(button);
    }

    internal MenuFlyout? SongMenu(CdSong song)
    {
        if (_album is not { Match: { } match } album || _ripping)
            return null;
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var track in match.Tracks)
        {
            string artist = track.Artist.Length > 0 && track.Artist != match.Release.Artist ? $" · {track.Artist}" : "";
            string length = track.Length is { } l ? $" · {(int)l.TotalMinutes}:{l.Seconds:00}" : "";
            var item = new MenuItem
            {
                // A TextBlock: a _ in a title isn't a shortcut key
                Header = new TextBlock { Text = $"{track.Number}. {track.Title}{artist}{length}" },
                FontWeight = track == song.OnAlbum ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal,
            };
            item.Click += (_, _) =>
            {
                album.Pick(song, track);
                ShowMatches();
            };
            menu.Items.Add(item);
        }
        return menu;
    }

    private void ShowMatches()
    {
        if (_album is not { } album)
            return;
        var matches = album.Matches ?? [];
        _showing = true;
        MatchBox.ItemsSource = matches;
        MatchBox.IsVisible = matches.Count > 0;
        MatchBox.SelectedItem = album.Match;
        MatchBox.PlaceholderText = "Pick one to use its names";
        _showing = false;
        string own = album.Contents.Text is not null ? "The names are from the CD itself." : "Type in the names, or search for the album.";
        LookupText.Text = album.Matches is null ? own
            : matches.Count == 0 ? $"MusicBrainz doesn't know this CD. {own}"
            : album.Match is null ? $"MusicBrainz knows {(matches.Count == 1 ? "a CD" : $"{matches.Count} CDs")} {(matches[0].IsExact ? "like this one." : "with songs about as long.")} {own}"
            : album.IsRecording ? SaidOfSongs(album, album.Match)
            : album.Match.IsExact ? (matches.Count(m => m.IsExact) > 1 ? "Found on MusicBrainz, as more than one release: pick yours." : "Found on MusicBrainz.")
            : "MusicBrainz isn't sure of this one: check the names.";
    }

    private void ShowCover()
    {
        Bitmap? picture = null;
        if (_album?.Cover is { } data)
        {
            try
            {
                using var stream = new MemoryStream(data);
                picture = Bitmap.DecodeToWidth(stream, 440);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or IOException)
            {
                _album.Cover = null;   // not a picture: nothing to put in the songs
                return;
            }
        }
        CoverImage.Source = picture;
        CoverNone.IsVisible = picture is null;
        CoverNone.Text = "None";
        CoverCheck.IsVisible = picture is not null;
        ShowPlan();
    }

    // ───────────── Where the songs go ─────────────

    private RipFormat Format => Formats[Math.Max(0, FormatBox.SelectedIndex)].Format;

    private void Chosen()
    {
        if (_showing || _album is null)
            return;
        Keep();
        ShowPlan();
    }

    private void Keep()
    {
        Settings = new RipSettings
        {
            Folder = FolderBox.Text?.Trim() ?? "",
            Pattern = PatternBox.Text ?? "",
            Format = Format,
            Eject = EjectCheck.IsChecked == true,
            SongYears = SongYearsCheck.IsChecked == true,
        };
    }

    private async Task ChooseFolderAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
            return;
        string now = FolderBox.Text?.Trim() ?? "";
        var picked = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = IsRecording ? "The folder to save into" : "The folder to rip into",
            SuggestedStartLocation = Directory.Exists(now) ? await storage.TryGetFolderFromPathAsync(now) : null,
        });
        if (picked is [var folder, ..] && folder.TryGetLocalPath() is { } path)
            FolderBox.Text = path;
    }

    /// <summary>Works out each song's file, and whether Rip can.</summary>
    internal void ShowPlan()
    {
        if (_album is not { } album || _showing || _ripping)
            return;
        string folder = FolderBox.Text?.Trim() ?? "", pattern = PatternBox.Text ?? "";
        string save = IsRecording ? "save" : "rip";
        string? problem = folder.Length == 0 ? $"Choose the folder to {save} into."
            : !Path.IsPathFullyQualified(folder) || !Directory.Exists(folder) ? $"The folder to {save} into isn't there."
            : FileNamePattern.Problem(pattern);
        _plan = problem is null ? CdRip.Plan(album.Songs.Where(s => s.Rip).Select(s => (s.Track, album.TagsOf(s))).ToList(), Path.GetFullPath(folder), pattern, Format) : [];
        foreach (var song in album.Songs)
        {
            var step = _plan.FirstOrDefault(p => p.Track == song.Track);
            song.WillBe = step?.To is { } to ? Path.GetRelativePath(folder, to) : "";
            song.State = step is null ? "" : step.Why is { } why ? char.ToUpperInvariant(why[0]) + why[1..] : step.IsThere ? "There already" : "";
            song.IsProblem = step?.Why is not null;
            if (song is { Rip: true, IsUnknown: true })
            {
                (song.State, song.IsProblem) = ("Which song is it?", true);
                problem ??= "Pick which song it is with ▾ beside its title, or type its title and number.";
            }
            string? year = song.Rip ? SongTools.Problem(SongFields.Year, song.Year) : null;
            if (year is not null)
            {
                (song.State, song.IsProblem) = ("Not a year", true);
                problem ??= $"{year} (track {song.NumberText}).";
            }
            if (song.Rip && SongTools.Problem(SongFields.Track, song.NumberText) is { } number)
            {
                (song.State, song.IsProblem) = ("Not a number", true);
                problem ??= $"{number}.";
            }
        }
        int rips = _plan.Count(p => p.Rips), there = _plan.Count(p => p.IsThere);
        var cannot = _plan.Where(p => p.To is null).ToList();
        if (problem is null && cannot.Count > 0)
            problem = $"{(cannot.Count == 1 ? "1 song" : $"{cannot.Count} songs")} can't be named ({Previews.Reasons(cannot.Select(c => c.Why!))}): type it in, or untick {(cannot.Count == 1 ? "it" : "them")}.";
        problem ??= WhyNot();
        RipText.Text = problem ?? (rips == 0
            ? there > 0 ? "Every song ticked is there already." : $"Tick the songs to {save}."
            : there > 0 ? $"{(there == 1 ? "1 song is" : $"{there} songs are")} there already, and {(there == 1 ? "stays" : "stay")} as {(there == 1 ? "it is" : "they are")}."
            : !Roots.Any(r => IsIn(folder, r.Path)) ? "This folder isn't in your music folders, so GZJam won't show the songs." : "");
        ShowRipText();
        string verb = IsRecording ? "Save" : "Rip";
        RipButton.Content = rips == 1 ? $"{verb} 1 song" : $"{verb} {rips} songs";
        RipButton.IsEnabled = problem is null && rips > 0;
        ShowHave(album);
        if (_all is not null)
        {
            _showing = true;
            _all.IsChecked = album.Songs.All(s => s.Rip) ? true : album.Songs.Any(s => s.Rip) ? null : false;
            _showing = false;
        }
    }

    private static bool IsIn(string folder, string root)
    {
        string full = Path.GetFullPath(folder);
        return LibraryScanner.IsInside(full, root)
            || string.Equals(Path.TrimEndingDirectorySeparator(full), Path.TrimEndingDirectorySeparator(root),
                OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Says when the album seems to be in the collection already: worth a look before minutes of ripping.</summary>
    private void ShowHave(CdAlbum album)
    {
        string key = SongTools.TitleKey(album.Name);
        var have = key.Length == 0 ? null : Albums().FirstOrDefault(a => !a.IsMixed && SongTools.TitleKey(a.Name) == key
            && (album.Artist.Trim().Length == 0 || a.Artist.Length == 0 || SongTools.TitleKey(a.Artist) == SongTools.TitleKey(album.Artist)));
        HaveText.IsVisible = have is not null;
        HaveText.Text = have is null ? "" : $"You may have this album already: {have.FullFolder} ({(have.Songs.Count == 1 ? "1 song" : $"{have.Songs.Count} songs")}).";
    }

    // ───────────── Ripping ─────────────

    internal void Rip()
    {
        ShowPlan();   // the drive as it is now
        if (_album is not { } album || !RipButton.IsEnabled || _ripping)
            return;
        Keep();
        Settings.Save(_file);
        var match = album.Match;
        RipAsked?.Invoke(new RipOrder(album, _plan, Format,
            new RipAlbum(CoverCheck.IsChecked == true ? album.Cover : null, match?.Disc ?? 0, match?.Discs ?? 0), Settings.Eject, Path.GetFullPath(Settings.Folder)));
    }

    /// <summary>The window started ripping, or is done: nothing here changes meanwhile.</summary>
    internal void SetRipping(bool ripping)
    {
        _ripping = ripping;
        AlbumFields.IsEnabled = Choices.IsEnabled = !ripping;
        SongGrid.Classes.Set("ripping", ripping);   // still scrolls, to watch it
        if (ripping)
        {
            RipButton.IsEnabled = false;
            RipButton.Content = IsRecording ? "Saving…" : "Ripping…";
            RipText.Text = "";
            ShowRipText();
            foreach (var step in _plan.Where(p => p.Rips))
                SongOf(step.Track.Number)!.State = "Waiting";
        }
    }

    internal void ShowProgress(RipProgress progress)
    {
        if (_ripping && SongOf(progress.Track) is { } song)
            song.State = progress.Done >= 1 ? "Done" : $"{(int)(progress.Done * 100)}%";
    }

    /// <summary>What came of it, on each song's row: over the plan's own words until something changes.</summary>
    internal void ShowResult(CdRip rip)
    {
        SetRipping(false);
        ShowPlan();
        foreach (var (track, why) in rip.Troubled.Concat(rip.Failed))
        {
            if (SongOf(track) is { } song)
                (song.State, song.IsProblem) = (char.ToUpperInvariant(why[0]) + why[1..], true);
        }
    }

    private CdSong? SongOf(int track) => _album?.Songs.FirstOrDefault(s => s.Number == track);
}
