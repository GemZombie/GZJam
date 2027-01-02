using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Platform.Storage;
using GZJam.App.ViewModels;
using GZJam.Library;
using GZJam.UI.Controls;

namespace GZJam.App.Views;

/// <summary>Decks, headphone preview and settings: loading tracks onto decks (drag or menu), with deck protection.</summary>
public partial class MainWindow
{
    private void InitializeDecks()
    {
        FlyoutMenus.FillAsItOpens(TrackMenu, _ => OnTrackMenuOpening());
        FlyoutMenus.FillAsItOpens(QueueMenu, _ => OnQueueMenuOpening());
        SettingsPanel.CloseRequested += (_, _) => CloseSettings();
        SettingsPanel.QuitRequested += (_, _) =>
        {
            CloseSettings();
            Close();   // asks first while the room hears a deck
        };
        DeckGrip.PointerPressed += OnDeckGripPressed;
        DeckGrip.PointerMoved += OnDeckGripMoved;
        DeckGrip.PointerReleased += OnDeckGripReleased;
        SettingsPanel.MixxxImportRequested += (_, _) => ImportFromMixxx();
        SettingsPanel.PlaylistImportRequested += (_, _) => ImportPlaylists();
        SettingsPanel.PlaylistFolderImportRequested += (_, _) => ImportPlaylistFolder();
        SettingsPanel.FileRatingsRequested += (_, _) => ImportFileRatings();
        // Touch mode's sizes are app-wide; take them away with the window (tests open many windows).
        Closed += (_, _) => GZJam.App.Styles.TouchStyles.Apply(false);

        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainWindowViewModel vm)
                return;
            vm.ConfirmAsync = (heading, message, confirm) => new ConfirmDialog(heading, message, confirm).ShowDialog<bool>(this);
            vm.ChooseAsync = (heading, message, answers) => new ChoiceDialog(heading, message, answers).ShowDialog<int?>(this);
            vm.Servers.ChooseFolderAsync = ChooseFolderAsync;
            vm.ConfirmCloseAsync = playing => new ConfirmDialog("Stop the music and close GZJam?", playing, "Close GZJam",
                cancelText: "Keep playing", cancelIsDefault: true).ShowDialog<bool>(this);
            vm.ConfirmImportAsync = (heading, message, confirm) =>
            {
                var dialog = new ConfirmDialog(heading, message, confirm);
                dialog.ConfirmIsHarmless();
                return dialog.ShowDialog<bool>(this);
            };
            vm.PromptAsync = (heading, message, ok, initial) => new PromptDialog(heading, message, ok, initial).ShowDialog<string?>(this);
            vm.ChooseAddPlaceAsync = model => new AddToMyMusicDialog(model).ShowDialog<AddPlace?>(this);
            vm.CopyTextAsync = async text =>
            {
                if (Clipboard is { } clipboard)
                    await clipboard.SetTextAsync(text);
            };
            vm.AskAsync = (heading, message, yes, no) =>
            {
                var dialog = new ConfirmDialog(heading, message, yes, cancelText: no);
                dialog.ConfirmIsHarmless();
                return dialog.ShowDialog<bool>(this);
            };
            vm.PickFolderAsync = async title =>
            {
                var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
                return folders is [var folder] ? folder.TryGetLocalPath() : null;
            };
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(MainWindowViewModel.FourDecks) or nameof(MainWindowViewModel.CompactDecks)
                    or nameof(MainWindowViewModel.DecksHidden) or nameof(MainWindowViewModel.SingleDeck))
                    ApplyDeckLayout();
            };
            vm.Settings.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SettingsViewModel.TouchMode))
                {
                    ApplyTouchMode();
                    ApplyDeckLayout();   // the compact mixer's crossfader is finger-sized too
                }
                else if (e.PropertyName == nameof(SettingsViewModel.NowPlayingScreen))
                {
                    ApplyNowPlaying();
                    if (vm.Settings.NowPlayingScreen && _nowPlaying is null)
                        vm.ShowNotice("The now-playing screen shows on a second screen: plug one in.", 6);
                }
            };
            if (vm.AirLine is { } airLine)
            {
                airLine.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(AirLineViewModel.Now))
                    {
                        ColorAirLine(airLine.Now);
                        ShowSingleDeck();
                    }
                    else if (e.PropertyName == nameof(AirLineViewModel.IsPlayedOpen) && airLine.Played.Count > 0)
                    {
                        // One deck's played songs, opened: the latest (next to NEXT) in view, as folded.
                        Dispatcher.UIThread.Post(() => PlayedList.ScrollIntoView(airLine.Played.Count - 1), DispatcherPriority.Loaded);
                    }
                };
                ColorAirLine(airLine.Now);
            }
            if (vm.Microphone is { } microphone)
                microphone.PropertyChanged += (_, e) =>
                {
                    if (string.IsNullOrEmpty(e.PropertyName))
                        ShowMicrophoneKeys();
                };
            ApplyDeckLayout();
            ApplyTouchMode();
        };
    }

    /// <summary>The hidden decks' line (#164) in the colors of the deck it shows, as the deck itself is.</summary>
    private void ColorAirLine(DeckViewModel? deck)
    {
        // Bound to the color, not set, so it follows a change between light and dark (#616)
        var accent = this.GetResourceObservable(deck is not null ? $"Deck{deck.AccentLabel}Brush" : "MutedBrush");
        AirDeckName.Bind(TextBlock.ForegroundProperty, accent);
        AirTimeLeft.Bind(TextBlock.ForegroundProperty, accent);
        AirPlayButton.Bind(ForegroundProperty, accent);
        AirPlayButton.Bind(BorderBrushProperty, accent);
    }

    private DeckView[] DeckViews => [Deck1View, Deck2View, Deck3View, Deck4View];

    /// <summary>Finger-sized controls everywhere, or the usual sizes (Settings › Touch mode).</summary>
    private void ApplyTouchMode()
    {
        bool on = Vm.Settings.TouchMode;
        GZJam.App.Styles.TouchStyles.Apply(on);
        foreach (DeckView view in DeckViews)
            view.IsTouch = on;
    }

    /// <summary>
    /// Two full-height decks, or four at half height in the same space. Four share it equally,
    /// so the upper and lower decks line up whatever the mixer beside them needs.
    /// Compact decks (#128): two decks at half height, or four without their waveforms, and the
    /// mixer beside them no taller: its faders shorten, PHONES MIX goes (it still applies), and the
    /// side keys move either side of the crossfader.
    /// </summary>
    private void ApplyDeckLayout()
    {
        bool four = Vm.FourDecks, compact = Vm.CompactDecks, single = Vm.SingleDeck;
        foreach (DeckView view in DeckViews)
        {
            view.IsCompact = four || compact;
            view.IsMini = four && compact;
            view.IsSingle = single;
        }
        ApplySingleDeck(single);
        Deck3View.IsVisible = Deck4View.IsVisible = four;
        DecksRow.IsVisible = !Vm.DecksHidden;   // the air line stands in (#164)
        ShowMicrophoneKeys();
        foreach (Grid side in new[] { LeftDecks, RightDecks })
        {
            side.RowDefinitions[1].Height = four ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
            side.RowSpacing = four ? DeckView.CompactGap : 0;
        }

        MixerPanel.MaxHeight = compact ? DeckView.CompactHeight : double.PositiveInfinity;
        if (compact)
        {
            // No taller than the decks need (four without waveforms, or touch mode's bigger keys,
            // need more than a compact deck's height): known once they've been measured.
            Dispatcher.UIThread.Post(() =>
            {
                if (Vm.CompactDecks && !Vm.DecksHidden)
                {
                    MixerPanel.MaxHeight = Math.Max(LeftDecks.DesiredSize.Height, RightDecks.DesiredSize.Height);
                }
            }, DispatcherPriority.Loaded);
        }
        MixerPanel.Padding = compact ? new Thickness(12, 8) : new Thickness(14, 12);
        PhonesMixRow.IsVisible = !compact;
        // Beside compact decks, MAIN and PHONES lie down (#441), and the room EQ key (#272) moves
        // from between 1 and 2, where the crossfader goes, to the end of PHONES.
        UprightFaders.IsVisible = !compact;
        CompactFaders.IsVisible = compact;
        RoomEqKey.IsVisible = !compact && Vm.RoomEq is not null;
        RoomEqCompactKey.IsVisible = compact && Vm.RoomEq is not null;
        Grid.SetRow(Crossfader, compact ? 1 : 0);
        Grid.SetColumn(Crossfader, compact ? 1 : 0);
        Grid.SetColumnSpan(Crossfader, compact ? 1 : 3);
        Crossfader.Margin = compact ? new Thickness(6, 0) : default;
        CrossfaderRows.RowSpacing = compact ? 0 : 6;
        CrossfaderRows.Classes.Set("compact", compact);
        if (compact)
            MixerPanel.Resources["CrossfaderHeight"] = Vm.Settings.TouchMode ? 40.0 : 30.0;
        else
            MixerPanel.Resources.Remove("CrossfaderHeight");
    }

    /// <summary>
    /// The MIC key is always in reach (#121): on the mixer, or in the top bar while that's hidden
    /// with the decks. Beside compact decks it's at the end of MAIN, where the limit light was, and
    /// its level is left to the full size and Settings.
    /// </summary>
    private void ShowMicrophoneKeys()
    {
        bool chosen = Vm.Microphone is { IsChosen: true };
        MicrophoneTopKey.IsVisible = chosen && Vm.DecksHidden;
        MicrophoneRow.IsVisible = chosen && !Vm.CompactDecks;
        MicrophoneCompactKey.IsVisible = chosen && Vm.CompactDecks;
        Grid.SetRow(CompactLimitLed, chosen ? 1 : 0);
    }

    /// <summary>
    /// One deck (#462): the deck, as in most players, with the mixer on its right and no
    /// crossfader or side keys (playing the next song puts it in the room). Both players' views
    /// share the deck's place; the one the room hears shows. The next song is atop the queue.
    /// </summary>
    private void ApplySingleDeck(bool single)
    {
        DecksRow.ColumnDefinitions = ColumnDefinitions.Parse(single ? "*,212" : "*,212,*");
        Grid.SetColumn(RightDecks, single ? 0 : 2);
        Deck2View.Classes.Set("meter-left", !single);   // its meter on the right, as Deck 1's
        Deck2View.Bind(DeckView.AccentProperty, this.GetResourceObservable(single ? "Deck1Brush" : "Deck2Brush"));
        Crossfader.IsVisible = LeftSideButton.IsVisible = RightSideButton.IsVisible = !single;
        Grid.SetColumn(RoomEqKey, single ? 0 : 1);
        Grid.SetColumnSpan(RoomEqKey, single ? 3 : 1);
        RoomEqKey.Margin = single ? default : new Thickness(6, 0);
        ShowSingleDeck();
    }

    /// <summary>With one deck, the player the room hears (or last heard) is the one on screen.</summary>
    private void ShowSingleDeck()
    {
        bool single = Vm.SingleDeck;
        bool second = single && Vm.AirLine?.Now is { } now && now == Vm.Deck2;
        LeftDecks.IsVisible = !single || !second;
        RightDecks.IsVisible = !single || second;
    }

    // ───────────── The grip under the decks ─────────────

    /// <summary>How far the grip must be dragged to switch; less, and letting go counts as a tap.</summary>
    private const double DeckGripSwitchDistance = 16;

    /// <summary>How far for a second step in the same drag: full to hidden, or hidden to full (#171).</summary>
    private const double DeckGripSecondStep = 76;

    private double _deckGripFrom;
    private int _deckSizeFrom, _deckGripSize;
    private bool _deckGripMoved;

    private void OnDeckGripPressed(object? sender, PointerPressedEventArgs e)
    {
        _deckGripFrom = e.GetPosition(this).Y;
        _deckSizeFrom = _deckGripSize = DeckSize;
        _deckGripMoved = false;
        e.Pointer.Capture(DeckGrip);
        e.Handled = true;
    }

    /// <summary>
    /// The size follows the finger from where the grip was pressed (full, compact, hidden; #164,
    /// #171): up past the switching distance, one step smaller, and further up a second; down the
    /// same for bigger; back again, as it was.
    /// </summary>
    private void OnDeckGripMoved(object? sender, PointerEventArgs e)
    {
        if (e.Pointer.Captured != DeckGrip)
            return;
        double moved = e.GetPosition(this).Y - _deckGripFrom;
        if (Math.Abs(moved) > 4)
            _deckGripMoved = true;
        double distance = Math.Abs(moved);
        int steps = distance >= DeckGripSecondStep ? 2 : distance >= DeckGripSwitchDistance ? 1 : 0;
        int step = moved < 0 ? steps : -steps;
        int size = Math.Clamp(_deckSizeFrom + step, 0, 2);
        if (size == _deckGripSize)
            return;
        _deckGripSize = size;
        if (size == 2)
            Vm.DecksHidden = true;
        else if (_deckSizeFrom == 2 && size == 1)
            Vm.DecksHidden = false;   // one step down: back as they were, compact or not
        else
        {
            Vm.DecksHidden = false;
            Vm.CompactDecks = size == 1;
        }
    }

    /// <summary>The decks' size as a step: 0 full, 1 compact, 2 hidden.</summary>
    private int DeckSize => Vm.DecksHidden ? 2 : Vm.CompactDecks ? 1 : 0;

    private void OnDeckGripReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer.Captured != DeckGrip)
            return;
        e.Pointer.Capture(null);
        if (!_deckGripMoved)
            Vm.ToggleCompactDecksCommand.Execute(null);   // a tap: hidden decks come back
        e.Handled = true;
    }

    private DeckViewModel? DeckAt(int index) => Vm.Decks.ElementAtOrDefault(index);

    // ───────────── Import from Mixxx ─────────────

    private async void ImportFromMixxx()
    {
        var result = await new MixxxImportDialog(Vm.CreateMixxxImport()).ShowDialog<GZJam.Library.MixxxImportResult?>(this);
        if (result is not null)
            Vm.ShowNotice(MixxxImportViewModel.Summary(result));
    }

    // ───────────── Import from other players ─────────────

    private async void ImportPlaylists()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import playlists",
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Playlists") { Patterns = PlaylistFile.Patterns }],
        });
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        await Vm.ImportPlaylistsAsync(paths);
    }

    /// <summary>A folder of playlist files, its folders kept as folders of playlists (#354).</summary>
    private async void ImportPlaylistFolder()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Import a folder of playlists" });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is { } folder)
            await Vm.ImportPlaylistFolderAsync(folder);
    }

    private async void ImportFileRatings()
    {
        if (await new FileRatingsDialog(Vm.CreateFileRatingsImport()).ShowDialog<int?>(this) is int rated)
            Vm.ShowNotice(FileRatingsImportViewModel.Summary(rated));
    }

    // ───────────── Menus ─────────────

    /// <summary>Grays out "Load to Deck X" when protection would refuse it, and says why.</summary>
    private void OnTrackMenuOpening()
    {
        UpdateLoadMenuItems([TrackLoad1, TrackLoad2, TrackLoad3, TrackLoad4], SelectedTracks().Count == 1);
        var tracks = SelectedTracks();
        // Songs still on a server (#290): heard, downloaded, or loaded (which downloads first); not yet marked or changed.
        bool remote = tracks.Any(t => t.IsOnServerOnly);
        foreach (Control item in (Control[])[TrackEqItem, TrackInfoItem, TrackShowInTreeItem, RevealMenuItem,
                     TrackRatingMenu, TrackLabelsMenu, TrackEnergyMenu, TrackBpmMenu])
            item.IsVisible = !remote;
        TrackDownloadItem.IsVisible = remote;
        TrackRemoveFromLaptopItem.IsVisible = Vm.Servers.HasServers && Vm.Servers.DownloadsFor(tracks).Count > 0;
        ShowKeepItem(tracks);
        ShowDeleteItem(tracks);
        TrackDownloadAlbumItem.IsVisible = remote && tracks.Any(t => t.OnServer?.Song.AlbumId is not null);
        TrackEqItem.IsEnabled = tracks.Count == 1;
        TrackInfoItem.IsEnabled = tracks.Count > 0;
        TrackShowInTreeItem.IsEnabled = tracks.FirstOrDefault() is { IsOutsideLibrary: false };   // one outside the music folders isn't in the tree
        MarksMenu.FillRating(TrackRatingMenu, Vm, tracks);
        MarksMenu.FillEnergy(TrackEnergyMenu, Vm, tracks);
        LabelsMenu.Fill(TrackLabelsMenu, Vm, tracks);
        BpmMenu.Fill(TrackBpmMenu, Vm, tracks);
        FillVersionsMenu(tracks);
        FillPlaylistItems(tracks);
    }

    /// <summary>Versions ›: play this one first (one song with versions), not a version (any that have them), versions of one song (two or more).</summary>
    private void FillVersionsMenu(IReadOnlyList<Track> tracks)
    {
        TrackVersionsMenu.IsVisible = MainWindowViewModel.CanHaveVersions(tracks);
        TrackVersionFirstItem.IsEnabled = tracks is [{ VersionCount: > 1 }];
        TrackVersionFirstItem.IsChecked = tracks is [{ IsFirstVersion: true }];
        TrackNotVersionItem.IsEnabled = tracks.Any(t => t.VersionCount > 1);
        TrackJoinVersionsItem.IsEnabled = MainWindowViewModel.CanJoinVersions(tracks);
    }

    private async void OnVersionFirstClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedTracks() is [var track])
            await Vm.PlayVersionFirstAsync(track, first: !track.IsFirstVersion);
    }

    private async void OnNotAVersionClick(object? sender, RoutedEventArgs e) => await Vm.NotAVersionAsync(SelectedTracks());

    private async void OnJoinVersionsClick(object? sender, RoutedEventArgs e) => await Vm.JoinVersionsAsync(SelectedTracks());

    private void OnQueueMenuOpening()
    {
        UpdateLoadMenuItems([QueueLoad1, QueueLoad2, QueueLoad3, QueueLoad4], SelectedQueueItems().Count == 1);
        var tracks = SelectedQueueItems().Select(i => i.Track).ToList();
        // A row still downloading (#290): its marks, EQ and info come once it's here, kept by its file.
        bool waiting = tracks.Any(t => t.IsOnServerOnly);
        foreach (Control item in (Control[])[QueueEqItem, QueueInfoItem, QueueRatingMenu, QueueLabelsMenu, QueueEnergyMenu, QueueBpmMenu])
            item.IsVisible = !waiting;
        QueueEqItem.IsEnabled = tracks.Count == 1;
        QueueInfoItem.IsEnabled = tracks.Count > 0;
        QueueShuffleItem.IsEnabled = Vm.Queue.Items.Count > 1;
        MarksMenu.FillRating(QueueRatingMenu, Vm, tracks);
        MarksMenu.FillEnergy(QueueEnergyMenu, Vm, tracks);
        LabelsMenu.Fill(QueueLabelsMenu, Vm, tracks);
        BpmMenu.Fill(QueueBpmMenu, Vm, tracks);
        PlaylistsMenu.Fill(QueuePlaylistsMenu, Vm, tracks);
        QueueToFolderItem.Header = Vm.ToFolderMenuText(tracks);
        QueueToFolderItem.IsEnabled = Vm.CanSendToFolder(tracks);
        FillQueueColumnsMenu();
    }

    private void UpdateLoadMenuItems(MenuItem[] items, bool oneTrackSelected)
    {
        for (int index = 0; index < items.Length; index++)
        {
            MenuItem item = items[index];
            DeckViewModel? deck = DeckAt(index);
            item.IsVisible = index < Vm.ActiveDecks.Count;
            bool canLoad = deck is not null && Vm.CanLoad(deck);
            item.IsEnabled = oneTrackSelected && canLoad;
            item.Header = deck is not null && !canLoad
                ? $"Load to Deck {deck.Label}  (on air)"
                : $"Load to Deck {index + 1}";
        }
    }

    private async void OnLoadSelectedToDeckClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedTracks() is [var track] && DeckAt(int.Parse((string)((MenuItem)sender!).Tag!)) is { } deck)
            await Vm.LoadToDeckAsync(deck, track);
    }

    private async void OnLoadQueueToDeckClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedQueueItems() is [var item] && DeckAt(int.Parse((string)((MenuItem)sender!).Tag!)) is { } deck
            && await Vm.LoadToDeckAsync(deck, item.Track))
            Vm.Queue.Loaded([item]);   // loaded: it's no longer waiting in the queue (with Repeat, it goes to the end)
    }

    // ───────────── Headphone preview ─────────────

    private void OnPreviewTrackClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is Track track)
            Vm.Preview?.Toggle(track);
    }

    private async void OnDownloadTracksClick(object? sender, RoutedEventArgs e) =>
        await Vm.Servers.DownloadAsync(SelectedTracks());

    private async void OnDownloadAlbumClick(object? sender, RoutedEventArgs e) =>
        await Vm.Servers.DownloadAlbumsAsync(SelectedTracks());

    private void OnServerSettingsClick(object? sender, RoutedEventArgs e) => OpenSettings(SettingsSection.Servers);

    /// <summary>A queued song whose download failed: Try again.</summary>
    private void OnQueueRetryClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is QueueItem item)
            Vm.Servers.FetchForQueue(item);
    }

    /// <summary>A folder of the DJ's, chosen in the system's folder picker; null if none was.</summary>
    private async Task<string?> ChooseFolderAsync(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders is [var folder] ? folder.TryGetLocalPath() : null;
    }

    private async void OnKeepWholeClick(object? sender, RoutedEventArgs e)
    {
        if (ServerOf(sender) is { } server)
            await Vm.Servers.KeepWholeServerAsync(server.Server.Id);
    }

    private void OnPauseKeepWholeClick(object? sender, RoutedEventArgs e)
    {
        if (ServerOf(sender) is { } server)
            Vm.Servers.PauseKeepWhole(server.Server.Id);
    }

    private void OnResumeKeepWholeClick(object? sender, RoutedEventArgs e)
    {
        if (ServerOf(sender) is { } server)
            Vm.Servers.ResumeKeepWhole(server.Server.Id);
    }

    private async void OnStopKeepWholeClick(object? sender, RoutedEventArgs e)
    {
        if (ServerOf(sender) is { } server)
            await Vm.Servers.StopKeepWholeAsync(server.Server.Id);
    }

    /// <summary>Songs of a folder in Files (#318), not yet in the library: Add to my music copies them in.</summary>
    private bool FilesShowing(IReadOnlyList<Track> tracks) =>
        Vm.Library is { Source: LibrarySource.Files, IsPlaylistOpen: false } && tracks.Any(t => t.IsOutsideLibrary);

    private object? _serverKeepTip;

    /// <summary>
    /// Add to my music, on songs: a server's (copied in, laid out as there), or Files' (#318), always
    /// there in Files, grayed out for songs in the library already, so it says why there's nothing to add.
    /// </summary>
    private void ShowKeepItem(IReadOnlyList<Track> tracks)
    {
        _serverKeepTip ??= ToolTip.GetTip(TrackKeepItem);
        if (Vm.Library is { Source: LibrarySource.Files, IsPlaylistOpen: false } && tracks.Count > 0)
        {
            bool any = FilesShowing(tracks);
            TrackKeepItem.IsVisible = true;
            TrackKeepItem.IsEnabled = any;
            TrackKeepItem.Header = any ? "Add to my music…"
                : tracks.All(t => Vm.SourceOf(t).Source == Controls.SongSource.MyMusic) ? "Already in My music" : "Already in your library";
            ToolTip.SetTip(TrackKeepItem, any
                ? "Copy these songs into My music, under Added and their folder's name: yours from then on, never removed by GZJam. The originals stay where they are"
                : null);
            return;
        }
        TrackKeepItem.IsVisible = Vm.Servers.HasServers && Vm.Servers.CanKeepCopy(tracks);
        TrackKeepItem.IsEnabled = true;
        TrackKeepItem.Header = "Add to my music…";
        ToolTip.SetTip(TrackKeepItem, _serverKeepTip);
    }

    /// <summary>
    /// Delete…, in Files only (#385): songs that didn't make the cut, to the Recycle Bin. Grayed,
    /// saying why, for songs it won't delete: in My music, on a USB stick, or in use.
    /// </summary>
    private void ShowDeleteItem(IReadOnlyList<Track> tracks)
    {
        TrackDeleteItem.IsVisible = Vm.Library.IsFilesShowing && tracks.Count > 0;
        if (!TrackDeleteItem.IsVisible)
            return;
        bool any = Vm.Files.CanDeleteAny(tracks);
        TrackDeleteItem.IsEnabled = any;
        ToolTip.SetTip(TrackDeleteItem, any
            ? $"Delete from the drive: to the {GZJam.Library.RecycleBin.Name}, after asking. Songs in use, on a deck, in the queue or in a playlist, stay"
            : tracks is [var one] ? $"Not this one: {Vm.Files.CantDelete(one)}" : "Not these: they're in use, in My music or on a USB stick");
    }

    private void OnDeleteFilesClick(object? sender, RoutedEventArgs e) => _ = Vm.Files.DeleteAsync(SelectedTracks());

    private OrganizeView? _organize;

    /// <summary>
    /// Organize music (#325): in place of the library, songs and queue, under the decks; opened on a
    /// folder if one was right-clicked. One for the whole run, so a move can still be undone after
    /// going back to the library for a moment.
    /// </summary>
    internal OrganizeView ShowOrganize(string? folder = null)
    {
        if (_organize is null)
        {
            _organize = new OrganizeView(Vm.Organize);
            _organize.Done += CloseOrganize;
            OrganizeHost.Content = _organize;
        }
        _ = Vm.Organize.StartAsync(folder);
        Vm.Organize.TellWhenDone = false;
        Vm.IsOrganizeOpen = true;
        _organize.FocusList();
        return _organize;
    }

    /// <summary>Back to the library and the queue. Songs still on their way carry on, and a notice says when they've arrived.</summary>
    internal void CloseOrganize()
    {
        if (!Vm.IsOrganizeOpen)
            return;
        Vm.IsOrganizeOpen = false;
        if (Vm.Organize.IsBusy)
        {
            Vm.Organize.TellWhenDone = true;
            Vm.ShowNotice("Your songs are still on their way. Organize shows how far along, and can stop them.", 6);
        }
        TrackGrid.Focus();
    }

    private void OnOrganizeClick(object? sender, RoutedEventArgs e) => ShowOrganize();

    private void OnOrganizeFolderClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is FolderNodeViewModel folder)
            ShowOrganize(folder.Node.FullPath);
    }

    /// <summary>A right-click menu in a list's rows (the folder tree, the playlists): the right size, however the row's last one was.</summary>
    private void OnRowMenuOpened(object? sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu)
            FlyoutMenus.RefitIfWrongSize(menu);
    }

    private async void OnKeepTracksClick(object? sender, RoutedEventArgs e)
    {
        var tracks = SelectedTracks();
        if (FilesShowing(tracks))
            await Vm.Files.AddTracksToMyMusicAsync(tracks, Vm.Library.SelectedFolder);
        else
            await Vm.Servers.KeepTracksAsync(tracks);
    }

    /// <summary>Add to my music, on a folder in Files or a USB stick (#318): every song in it, laid out as there.</summary>
    private async void OnAddFilesFolderClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is FolderNodeViewModel { CanAddFilesFolder: true } folder)
            await Vm.Files.AddFolderToMyMusicAsync(folder);
    }

    /// <summary>Keep a copy in my library, on a server's folder or playlist in the tree (#285).</summary>
    private async void OnKeepCopyClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not FolderNodeViewModel { Node.ServerId: long id } folder)
            return;
        if (folder.Node.ServerPlaylistId is { } playlist)
            await Vm.Servers.KeepPlaylistCopyAsync(id, playlist);
        else
            await Vm.Servers.KeepFolderCopyAsync(id, folder.Node.RelativePath, folder.Name);
    }

    private async void OnRemoveTracksFromLaptopClick(object? sender, RoutedEventArgs e) =>
        await Vm.Servers.RemoveFromLaptopAsync(Vm.Servers.DownloadsFor(SelectedTracks()));

    private async void OnDownloadServerFolderClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is FolderNodeViewModel { Node.ServerId: long id } folder)
            await Vm.Servers.DownloadFolderAsync(id, folder.Node.RelativePath, folder.Name);
    }

    private void OnBackgroundStopClick(object? sender, RoutedEventArgs e) => Vm.Servers.StopInBackground();

    private async void OnRemoveFolderFromLaptopClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is FolderNodeViewModel { Node.ServerId: long id } folder)
            await Vm.Servers.RemoveFromLaptopAsync(Vm.Servers.DownloadsInFolder(id, folder.Node.RelativePath));
    }

    private ServerItemViewModel? ServerOf(object? sender) =>
        (sender as Control)?.DataContext is FolderNodeViewModel { Node.ServerId: long id } ? Vm.Servers.Item(id) : null;

    private async void OnSyncServerClick(object? sender, RoutedEventArgs e)
    {
        if (ServerOf(sender) is not { } server)
            return;
        if (server.CanSync)
            await Vm.Servers.SyncAsync(server);
        else if (server.CanChoose)
            await new ServerChoicesDialog(Vm.Servers, server).ShowDialog<bool>(this);   // nothing chosen yet: choose first
        else
            Vm.ShowNotice($"{server.Name} doesn't let this account download songs: they can be heard in the headphones only.", seconds: 8);
    }

    private void OnStopSyncClick(object? sender, RoutedEventArgs e)
    {
        if (ServerOf(sender) is { } server)
            Vm.Servers.StopSync(server);
    }

    private async void OnChooseServerClick(object? sender, RoutedEventArgs e)
    {
        if (ServerOf(sender) is { } server)
            await new ServerChoicesDialog(Vm.Servers, server).ShowDialog<bool>(this);
    }

    private async void OnFreeUpSpaceClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is FolderNodeViewModel { Node.ServerId: long id } server)
            await new FreeSpaceDialog(Vm.Servers, Vm.Servers.OfferToFreeUp(id), server.Name).ShowDialog<bool>(this);
    }

    private async void OnReadServerCatalogClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is FolderNodeViewModel { Node.ServerId: long id })
            await Vm.Servers.ReadCatalogAgainAsync(id);   // only if the server has read its music since (#395)
    }

    private void OnRatingCellClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is Track { IsOnServerOnly: false } track)
            Vm.CycleRating(track);
    }

    private void OnEnergyCellClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is Track { IsOnServerOnly: false } track)
            Vm.CycleEnergy(track);
    }

    /// <summary>A queued song's versions chip: the one picked takes its place (#9).</summary>
    private void OnQueueVersionsClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: QueueItem item } chip)
            VersionsMenu.Show(chip, Vm, item.Track, version => Vm.SwapVersion(item, version));
        e.Handled = true;
    }

    private void OnPreviewQueueItemClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is QueueItem item)
            Vm.Preview?.Toggle(item.Track);
    }

    private void OnPreviewSelectedClick(object? sender, RoutedEventArgs e) => PreviewSelected();

    private void OnPreviewQueueSelectedClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedQueueItems().FirstOrDefault() is { } item)
            Vm.Preview?.Toggle(item.Track);
    }

    private void PreviewSelected()
    {
        if (SelectedTracks().FirstOrDefault() is { } track)
            Vm.Preview?.Toggle(track);
    }

    // ───────────── Settings ─────────────

    /// <summary>Settings is open over the main screen.</summary>
    public bool IsSettingsOpen => SettingsOverlay.IsVisible;

    /// <summary>
    /// Opens Settings over the dimmed main screen, on <paramref name="section"/> or where it was
    /// last. The device list is read again, in case something was plugged in.
    /// </summary>
    public void OpenSettings(SettingsSection? section = null)
    {
        Vm.Settings.RefreshDevices();
        if (section is { } wanted)
            SettingsPanel.Section = wanted;
        SettingsOverlay.IsVisible = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(SettingsPanel.FocusDone, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    public void CloseSettings()
    {
        SettingsOverlay.IsVisible = false;
        SettingsPanel.Closed();
        SettingsButton.Focus();
    }

    private void OnSettingsClick(object? sender, RoutedEventArgs e) => OpenSettings();

    /// <summary>The new version's release page: what's new, and the downloads.</summary>
    private async void OnNewVersionClick(object? sender, RoutedEventArgs e)
    {
        if (Vm.NewVersion is { } release)
            await Launcher.LaunchUriAsync(new Uri(release.Url));
    }

    private void OnNewVersionDismissClick(object? sender, RoutedEventArgs e) => Vm.DismissNewVersion();

    private void OnNoticeUndoClick(object? sender, RoutedEventArgs e) => Vm.UndoNotice();

    /// <summary>MAIN, CUE and BOOTH at the top open Settings on that output, its list of devices open.</summary>
    private void OnOutputChipClick(object? sender, RoutedEventArgs e)
    {
        OpenSettings(SettingsSection.Sound);
        if (sender is Control { Tag: SettingsOutput output })
            Avalonia.Threading.Dispatcher.UIThread.Post(() => SettingsPanel.ShowOutput(output), Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void OnSettingsDimmerPressed(object? sender, PointerPressedEventArgs e)
    {
        CloseSettings();
        e.Handled = true;
    }
}
