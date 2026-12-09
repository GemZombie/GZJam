using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GZJam.Library;

namespace GZJam.App.Views;

/// <summary>The sections down the side of Settings.</summary>
public enum SettingsSection
{
    Sound,
    Decks,
    Screen,
    Keys,
    Library,
    Import,
    Servers,
    About,
}

/// <summary>One of the outputs on Settings › Sound, as the chips in the top bar name them.</summary>
public enum SettingsOutput
{
    Main,
    Cue,
    Booth,
}

/// <summary>
/// Settings, shown over the dimmed main screen (see <see cref="MainWindow.OpenSettings"/>). Music
/// keeps playing while it's open.
/// </summary>
public partial class SettingsPanel : UserControl
{
    private bool _aboutFilled;

    public SettingsPanel()
    {
        InitializeComponent();
        NavVersionText.Text = $"GZJam {About.Version}";
        foreach ((RadioButton nav, _) in Sections)
            nav.IsCheckedChanged += (_, _) => ShowCheckedSection();
        KeysIntroText.Text = "Click a key, then press the new one.";
        KeysHint.Child = new TextBlock { Text = "?" };
        ToolTip.SetTip(KeysHint, $"A key with {Shortcuts.Command}, or a function key (F1 to F12), works everywhere; a key on its own, "
            + "or with Shift, works when you're not typing in a box (Escape leaves the search box). Enter, Space, Delete and the arrows "
            + "in the lists, and Escape, stay as they are.");
        // Ahead of the key itself, which Enter would press.
        KeysPage.AddHandler(KeyDownEvent, OnKeysPageKeyDown, RoutingStrategies.Tunnel);
        KeysPage.AddHandler(KeyUpEvent, OnKeysPageKeyUp, RoutingStrategies.Tunnel);
    }

    /// <summary>Settings closed: a key left waiting for its new one keeps the one it had.</summary>
    public void Closed() => KeysVm?.Closed();

    private ViewModels.KeysViewModel? KeysVm => (DataContext as ViewModels.SettingsViewModel)?.Keys;

    /// <summary>A row on Settings › Keys is waiting for its new key: no key should do anything else.</summary>
    public bool IsChoosingKey => KeysVm?.IsChoosing == true;

    /// <summary>The key just taken, whose release would otherwise press the button the keyboard is on (Space).</summary>
    private Key? _takenKey;

    private void OnKeysPageKeyDown(object? sender, KeyEventArgs e)
    {
        _takenKey = null;
        if (KeysVm is { } keys && keys.Press(e.Key, e.KeyModifiers))
        {
            e.Handled = true;
            if (!keys.IsChoosing)
                _takenKey = e.Key;
        }
    }

    private void OnKeysPageKeyUp(object? sender, KeyEventArgs e)
    {
        if (IsChoosingKey || e.Key == _takenKey)
        {
            e.Handled = true;
            if (e.Key == _takenKey)
                _takenKey = null;
        }
    }

    /// <summary>Clicked away from a key waiting for its new one: it keeps the one it had.</summary>
    private void OnKeyChoiceLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ViewModels.KeyRowViewModel { IsChoosing: true } })
            KeysVm?.Cancel();
    }

    /// <summary>DONE was pressed.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>QUIT GZJAM was pressed.</summary>
    public event EventHandler? QuitRequested;

    /// <summary>Library › IMPORT… was pressed.</summary>
    public event EventHandler? MixxxImportRequested;

    /// <summary>Library › Import playlists was pressed.</summary>
    public event EventHandler? PlaylistImportRequested;

    /// <summary>Library › Import playlists › FOLDER… was pressed (#354).</summary>
    public event EventHandler? PlaylistFolderImportRequested;

    /// <summary>Library › Ratings in the song files was pressed.</summary>
    public event EventHandler? FileRatingsRequested;

    private (RadioButton Nav, Control Page)[] Sections =>
        [(NavSound, SoundPage), (NavDecks, DecksPage), (NavScreen, ScreenPage), (NavKeys, KeysPage), (NavLibrary, LibraryPage), (NavImport, ImportPage), (NavServers, ServersPage),
         (NavAbout, AboutPage)];

    /// <summary>The section showing.</summary>
    public SettingsSection Section
    {
        get => (SettingsSection)Math.Max(0, Array.FindIndex(Sections, s => s.Nav.IsChecked == true));
        set => Sections[(int)value].Nav.IsChecked = true;
    }

    /// <summary>
    /// An output, as clicked in the top bar: scrolled to, lit for a moment, and its list of devices
    /// open (a split output's cue has none). The first one on the page was the one changed by mistake.
    /// </summary>
    public void ShowOutput(SettingsOutput output)
    {
        (Grid row, ComboBox box) = output switch
        {
            SettingsOutput.Cue => (CueOutputRow, CueDeviceBox),
            SettingsOutput.Booth => (BoothOutputRow, BoothDeviceBox),
            _ => (MainOutputRow, MainDeviceBox),
        };
        row.BringIntoView();
        row.Classes.Add("found");
        Avalonia.Threading.DispatcherTimer.RunOnce(() => row.Classes.Remove("found"), TimeSpan.FromSeconds(2));
        if (box.IsEffectivelyVisible && box.IsEffectivelyEnabled)
        {
            box.Focus();
            box.IsDropDownOpen = true;
        }
    }

    /// <summary>Puts the keyboard on DONE, so keys don't reach the decks or the library behind.</summary>
    public void FocusDone() => DoneButton.Focus();

    private void ShowCheckedSection()
    {
        foreach ((RadioButton nav, Control page) in Sections)
            page.IsVisible = nav.IsChecked == true;
        if (!KeysPage.IsVisible)
            KeysVm?.Cancel();
        if (AboutPage.IsVisible)
            FillAbout();
        if (ServersPage.IsVisible && DataContext is ViewModels.SettingsViewModel vm)
        {
            vm.Servers.Shown();
            vm.Servers.RefreshDownloads();
        }
    }

    /// <summary>The About section reads the license notices, so only when it's first shown.</summary>
    private void FillAbout()
    {
        if (_aboutFilled)
            return;
        _aboutFilled = true;
        VersionText.Text = About.Version;
        MakerText.Text = $"A simple DJ app for social dance nights, made by {About.Maker}.";
        BuiltWithText.Text = About.BuiltWith();
        NoticesButton.IsVisible = File.Exists(About.NoticesPath);
    }

    private void OnDoneClick(object? sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

    private void OnQuitClick(object? sender, RoutedEventArgs e) => QuitRequested?.Invoke(this, EventArgs.Empty);

    private void OnMixxxImportClick(object? sender, RoutedEventArgs e) => MixxxImportRequested?.Invoke(this, EventArgs.Empty);

    private void OnPlaylistImportClick(object? sender, RoutedEventArgs e) => PlaylistImportRequested?.Invoke(this, EventArgs.Empty);

    private void OnPlaylistFolderImportClick(object? sender, RoutedEventArgs e) => PlaylistFolderImportRequested?.Invoke(this, EventArgs.Empty);

    private void OnFileRatingsClick(object? sender, RoutedEventArgs e) => FileRatingsRequested?.Invoke(this, EventArgs.Empty);

    // ───────────── iTunes or Music (#97) ─────────────

    private static readonly FilePickerFileType ITunesFiles = new("iTunes or Music library") { Patterns = ["*.xml"] };

    /// <summary>On: the library file found where iTunes and Music keep it, or asked for. Off: its playlists and plays go.</summary>
    private async void OnITunesSwitchClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.SettingsViewModel vm)
            return;
        if (vm.ITunes.IsOn)
            await vm.ITunes.TurnOffAsync();
        else if (MusicApp.IsAvailable)
            await vm.ITunes.TurnOnAsync(ViewModels.ITunesViewModel.MusicAppSource);   // the Mac: Music's library itself
        else if (ITunesLibrary.FindFiles() is [var found, ..])
            await vm.ITunes.TurnOnAsync(found);
        else if (await PickITunesFileAsync() is { } picked)
            await vm.ITunes.TurnOnAsync(picked);
        ITunesSwitch.SetCurrentValue(ToggleButton.IsCheckedProperty, vm.ITunes.IsOn);
    }

    /// <summary>Another library file: turns it on with that one.</summary>
    private async void OnITunesFileClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.SettingsViewModel vm && await PickITunesFileAsync() is { } picked)
            await vm.ITunes.TurnOnAsync(picked);
    }

    private async void OnITunesAddFoldersClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.SettingsViewModel vm)
            await vm.ITunes.AddOutsideFoldersAsync();
    }

    private async Task<string?> PickITunesFileAsync()
    {
        var files = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Your iTunes Library.xml, or a library exported from Music",
            AllowMultiple = false,
            FileTypeFilter = [ITunesFiles],
        });
        return files is [var file] ? file.TryGetLocalPath() : null;
    }

    // ───────────── Servers ─────────────

    private static ViewModels.ServerItemViewModel? ServerOf(object? sender) =>
        (sender as Control)?.DataContext as ViewModels.ServerItemViewModel;

    private async void OnAddServerClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.SettingsViewModel vm && TopLevel.GetTopLevel(this) is Window window)
            await new ServerDialog(vm.Servers, null).ShowDialog<bool>(window);
    }

    private async void OnEditServerClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.SettingsViewModel vm && ServerOf(sender) is { } server && TopLevel.GetTopLevel(this) is Window window)
            await new ServerDialog(vm.Servers, server).ShowDialog<bool>(window);
    }

    private async void OnDownloadsFolderClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.SettingsViewModel vm)
            return;
        var folders = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Where to put songs downloaded from servers",
            AllowMultiple = false,
        });
        if (folders is [var folder] && folder.TryGetLocalPath() is { } path)
            await vm.Servers.ChangeDownloadsFolderAsync(path);
    }

    private async void OnKeepFolderClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.SettingsViewModel vm)
            return;
        var folders = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Where to keep songs from your servers (one of your music folders)",
            AllowMultiple = false,
        });
        if (folders is [var folder] && folder.TryGetLocalPath() is { } path)
            vm.Servers.SetKeepFolder(path);
    }

    private async void OnTestServerClick(object? sender, RoutedEventArgs e)
    {
        if (ServerOf(sender) is { } server)
            await server.TestAsync();
    }

    private async void OnRemoveServerClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.SettingsViewModel vm && ServerOf(sender) is { } server)
            await vm.Servers.RemoveAsync(server);
    }

    private async void OnGuideClick(object? sender, RoutedEventArgs e) =>
        await TopLevel.GetTopLevel(this)!.Launcher.LaunchUriAsync(new Uri(About.GuideUrl));

    private async void OnProjectClick(object? sender, RoutedEventArgs e) =>
        await TopLevel.GetTopLevel(this)!.Launcher.LaunchUriAsync(new Uri(About.ProjectUrl));

    private static readonly FilePickerFileType BackupFiles = new("GZJam backup") { Patterns = ["*" + LibraryBackup.Extension] };

    /// <summary>Backs up the library to a file the DJ picks.</summary>
    private async void OnBackUpClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.SettingsViewModel vm)
            return;
        var file = await TopLevel.GetTopLevel(this)!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Back up my library",
            SuggestedFileName = ViewModels.SettingsViewModel.SuggestedBackupName,
            DefaultExtension = LibraryBackup.Extension.TrimStart('.'),
            ShowOverwritePrompt = true,
            FileTypeChoices = [BackupFiles],
        });
        if (file?.TryGetLocalPath() is { } path)
            await vm.BackUpAsync(path);
    }

    /// <summary>Restores a backup the DJ picks, after asking.</summary>
    private async void OnRestoreClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.SettingsViewModel vm)
            return;
        var files = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Restore a backup",
            AllowMultiple = false,
            FileTypeFilter = [BackupFiles],
        });
        if (files.Count == 1 && files[0].TryGetLocalPath() is { } path)
            await vm.RestoreAsync(path);
    }

    /// <summary>The release Check now found: what's new, and the downloads.</summary>
    private async void OnFoundReleaseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.SettingsViewModel { FoundRelease: { } release })
            await TopLevel.GetTopLevel(this)!.Launcher.LaunchUriAsync(new Uri(release.Url));
    }

    /// <summary>Opens the notices in the computer's own text viewer: they're long.</summary>
    private async void OnNoticesClick(object? sender, RoutedEventArgs e) =>
        await TopLevel.GetTopLevel(this)!.Launcher.LaunchFileInfoAsync(new FileInfo(About.NoticesPath));
}
