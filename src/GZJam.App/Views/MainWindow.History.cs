using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using GZJam.App.ViewModels;
using GZJam.Library;

namespace GZJam.App.Views;

/// <summary>The Queue / History tabs and the History list: preview, re-queue, load to a deck, drag out; name, export or delete a session.</summary>
public partial class MainWindow
{
    private DragStarter? _historyDrag, _playedDrag;

    /// <summary>
    /// The list of plays the menu and keys act on: History, or one deck's played songs above the
    /// queue (#462), whichever was pressed last.
    /// </summary>
    private ListBox _playsList = null!;

    private void InitializeHistory()
    {
        _playsList = HistoryList;
        HistoryList.AddHandler(PointerPressedEvent, OnHistoryPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        _historyDrag = new DragStarter(this, HistoryList, item => DragFromHistory((PlayItem)item), HistoryMenu);
        FlyoutMenus.FillAsItOpens(HistoryMenu, _ =>
        {
            UpdateLoadMenuItems([HistoryLoad1, HistoryLoad2, HistoryLoad3, HistoryLoad4], SelectedPlays().Count == 1);
            HistoryEqItem.IsEnabled = SelectedPlays().Count == 1;
            HistoryInfoItem.IsEnabled = SelectedPlays().Count > 0;
            FillPlayedBy(HistoryDjItem, SelectedPlays());
        });
        PlayedList.AddHandler(PointerPressedEvent, OnHistoryPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        _playedDrag = new DragStarter(this, PlayedList, item => DragFromHistory((PlayItem)item), PlayedMenu);
        FlyoutMenus.FillAsItOpens(PlayedMenu, _ =>
        {
            PlayedEqItem.IsEnabled = SelectedPlays().Count == 1;
            PlayedInfoItem.IsEnabled = SelectedPlays().Count > 0;
        });
        PlayedList.GotFocus += (_, _) => _playsList = PlayedList;
        HistoryList.GotFocus += (_, _) => _playsList = HistoryList;
        FlyoutMenus.FillBeforeOpening(SessionMenuButton, (MenuFlyout)SessionMenuButton.Flyout!, FillSessionMenu);
        var djMenu = (MenuFlyout)DjButton.Flyout!;
        FlyoutMenus.FillBeforeOpening(DjButton, djMenu, () => FillDjs(djMenu.Items, Vm.History.Dj, Vm.History.SetDj));
        NameSessionFlyout.Opened += (_, _) =>
        {
            SessionNameBox.Text = Vm.History.SelectedName ?? "";
            SessionNameBox.Focus();
            SessionNameBox.SelectAll();
        };
    }

    /// <summary>
    /// The session's venue, and whose songs they are: who's playing now for tonight's (from the next
    /// song on), who played it all for a past one. Then one venue's nights alone, or all.
    /// </summary>
    private void FillSessionMenu()
    {
        var history = Vm.History;
        SessionVenueItem.Items.Clear();
        var venues = history.Venues;
        SessionVenueItem.Items.Add(NameChoice("No venue", history.SelectedVenue is null, () => history.SetSelectedVenue(null)));
        foreach (string venue in venues)
            SessionVenueItem.Items.Add(NameChoice(venue, venue.Equals(history.SelectedVenue, StringComparison.CurrentCultureIgnoreCase),
                () => history.SetSelectedVenue(venue)));
        if (venues.Count == 0)
            SessionVenueItem.Items.Add(new MenuItem { Header = "Make your venues in the room EQ", IsEnabled = false });

        if (history.IsShowingTonight)
        {
            SessionDjItem.Header = "Who's playing now";
            FillDjs(SessionDjItem.Items, history.Dj, history.SetDj);
        }
        else
        {
            FillPlayedBy(SessionDjItem, [.. history.Plays]);
        }

        OnlyVenueItem.Items.Clear();
        var withNights = history.VenuesWithNights;
        OnlyVenueItem.IsEnabled = withNights.Count > 0;
        foreach (string venue in withNights)
            OnlyVenueItem.Items.Add(NameChoice(venue, venue.Equals(history.OnlyVenue, StringComparison.OrdinalIgnoreCase), () => history.OnlyVenue = venue));
        OnlyVenueItem.Items.Add(new Separator());
        OnlyVenueItem.Items.Add(NameChoice("All nights", history.OnlyVenue is null, () => history.OnlyVenue = null));
    }

    /// <summary>"Played by": who played these songs, to put a name right or on a past night.</summary>
    private void FillPlayedBy(MenuItem menu, IReadOnlyList<PlayItem> plays)
    {
        menu.Header = "Played by";
        menu.IsEnabled = plays.Count > 0;
        var names = plays.Select(p => p.Record.Dj).Distinct().ToList();
        FillDjs(menu.Items, names.Count == 1 ? names[0] : null, name => Vm.History.SetPlayedBy(plays, name), mixed: names.Count > 1);
    }

    /// <summary>The names used before, no name, and a new one.</summary>
    private void FillDjs(ItemCollection items, string? current, Action<string?> choose, bool mixed = false)
    {
        items.Clear();
        foreach (string dj in Vm.History.Djs)
            items.Add(NameChoice(dj, !mixed && dj.Equals(current, StringComparison.CurrentCultureIgnoreCase), () => choose(dj)));
        items.Add(NameChoice("No name", !mixed && current is null, () => choose(null)));
        items.Add(new Separator());
        var other = new MenuItem { Header = "New name…" };
        other.Click += async (_, _) =>
        {
            string? name = await new PromptDialog("DJ's name", "As it should read in History and on set lists.", "Save").ShowDialog<string?>(this);
            if (!string.IsNullOrWhiteSpace(name))
                choose(name);
        };
        items.Add(other);
    }

    private static MenuItem NameChoice(string name, bool isChecked, Action choose)
    {
        // As text, not an access key: a name's underscore shows.
        var item = new MenuItem { Header = new TextBlock { Text = name }, ToggleType = MenuItemToggleType.Radio, IsChecked = isChecked };
        item.Click += (_, _) => choose();
        return item;
    }

    private void OnAllNightsClick(object? sender, RoutedEventArgs e) => Vm.History.OnlyVenue = null;

    private void SaveSessionName(string? name)
    {
        Vm.History.RenameSelected(name);
        NameSessionFlyout.Hide();
    }

    private FlyoutBase NameSessionFlyout => FlyoutBase.GetAttachedFlyout(SessionMenuButton)!;

    private void OnNameSessionClick(object? sender, RoutedEventArgs e) => FlyoutBase.ShowAttachedFlyout(SessionMenuButton);

    /// <summary>Saves the session's set list where the DJ picks: a readable .txt, or .csv for a spreadsheet.</summary>
    private async void OnExportSetListClick(object? sender, RoutedEventArgs e)
    {
        if (Vm.History.SetListForSelected() is not { } setList)
            return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export set list",
            SuggestedFileName = setList.FileName,
            DefaultExtension = "txt",
            ShowOverwritePrompt = true,
            FileTypeChoices =
            [
                new FilePickerFileType("Set list (text)") { Patterns = ["*.txt"] },
                new FilePickerFileType("Spreadsheet (CSV)") { Patterns = ["*.csv"] },
            ],
        });
        if (file is null)
            return;
        bool csv = file.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);
        try
        {
            await using var stream = await file.OpenWriteAsync();
            // CSV with a byte-order mark, so Excel reads accented names correctly.
            await using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: csv));
            await writer.WriteAsync(csv ? setList.Csv : setList.Text);
            Log.Info($"History: exported the set list to {file.Path}");
            Vm.ShowNotice($"Set list saved: {file.Name}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Couldn't export the set list to {file.Path}", ex);
            Vm.ShowNotice($"Couldn't save the set list: {ex.Message}");
        }
    }

    private async void OnDeleteSessionClick(object? sender, RoutedEventArgs e)
    {
        if (Vm.History.SelectedSession is not { Session: { } session } choice || Vm.ConfirmAsync is null)
            return;
        string songs = session.PlayCount == 1 ? "its song" : $"its {session.PlayCount} songs";
        if (await Vm.ConfirmAsync($"Delete \"{choice.Label}\"?",
                $"The session and {songs} leave History, and the Played column forgets them. Your music files aren't touched.",
                "Delete"))
            Vm.History.DeleteSelected();
    }

    private void OnSessionNameSaveClick(object? sender, RoutedEventArgs e) => SaveSessionName(SessionNameBox.Text);

    private void OnSessionNameClearClick(object? sender, RoutedEventArgs e) => SaveSessionName(null);

    private void OnSessionNameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            SaveSessionName(SessionNameBox.Text);
            e.Handled = true;
        }
    }

    private List<PlayItem> SelectedPlays() => _playsList.SelectedItems?.OfType<PlayItem>().ToList() ?? [];

    private void OnQueueTabClick(object? sender, RoutedEventArgs e) => Vm.ShowHistory = false;

    private void OnHistoryTabClick(object? sender, RoutedEventArgs e) => Vm.ShowHistory = true;

    // Dragging a history entry works like a library track: onto a deck or into the queue (copy).

    private void OnHistoryPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ListBox list || (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { DataContext: PlayItem item })
            return;
        _playsList = list;
        var point = e.GetCurrentPoint(list);
        if (point.Properties.IsRightButtonPressed)
        {
            if (list.SelectedItems?.Contains(item) != true)
                list.SelectedItem = item;
        }
        else if (point.Properties.IsLeftButtonPressed)
        {
            (list == PlayedList ? _playedDrag : _historyDrag)?.Pressed(e, item);
        }
    }

    /// <summary>Dragging a history row drags the selection if the row is in it, else that row alone.</summary>
    private TrackDrag DragFromHistory(PlayItem pressed)
    {
        var plays = SelectedPlays();
        if (!plays.Contains(pressed))
        {
            _playsList.SelectedItems?.Clear();
            _playsList.SelectedItem = pressed;
            plays = [pressed];
        }
        return new TrackDrag(plays.Select(p => p.Track).ToList(), null);
    }

    private void OnPreviewHistoryItemClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is PlayItem item)
            Vm.Preview?.Toggle(item.Track);
    }

    private void OnHistoryPreviewClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedPlays().FirstOrDefault() is { } item)
            Vm.Preview?.Toggle(item.Track);
    }

    private void OnHistoryAddToQueueClick(object? sender, RoutedEventArgs e) =>
        Vm.AddToQueue(SelectedPlays().Select(p => p.Track).ToList());

    private async void OnHistoryLoadToDeckClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedPlays() is [var item] && DeckAt(int.Parse((string)((MenuItem)sender!).Tag!)) is { } deck)
            await Vm.LoadToDeckAsync(deck, item.Track);
    }

    private void OnHistoryShowInTreeClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedPlays().FirstOrDefault() is not { } item)
            return;
        if (item.Track.Id == 0)
        {
            Vm.ShowNotice($"\"{item.Title}\" is no longer in the library.");
            return;
        }
        Vm.Library.RevealTrack(item.Track);
    }
}
