using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using GZJam.Library;
using GZJam.UI.Controls;
using Path = System.IO.Path;

namespace GZCrate.App;

/// <summary>
/// Quick sort, the number keys (#595, #608): 1 to 9 under the player, each set by the DJ to a label, a playlist or a
/// folder. One press files the song that's heard there. For a label or a playlist a second press takes
/// it out again, and the key is lit while the song has it. A folder key moves the file.
/// </summary>
public partial class MainWindow
{
    private List<NumberKey> _keys = [];
    private readonly Dictionary<int, ToggleButton> _keyButtons = [];
    private string _keysFile = "";
    private IReadOnlySet<long> _heardIn = new HashSet<long>();   // the playlists the song heard is in

    internal IReadOnlyList<NumberKey> NumberKeys => _keys;

    /// <summary>Where the keys are kept (tests use their own); set, they're read.</summary>
    internal string KeysFile
    {
        get => _keysFile;
        set
        {
            _keysFile = value;
            _keys = KeptSettings.Load<NumberKeySettings>(value).Keys.Where(k => k.Number is >= 1 and <= NumberKey.Most).DistinctBy(k => k.Number).OrderBy(k => k.Number).ToList();
            ShowKeyButtons();
        }
    }

    private void SetUpKeys()
    {
        FillAsWanted(AddKey, items => FillKeyMenu(items, Enumerable.Range(1, NumberKey.Most).First(n => _keys.All(k => k.Number != n))));
        ShowKeyButtons();
    }

    // ───────────── Setting them ─────────────

    /// <summary>Sets a key, or takes it away (<paramref name="to"/> null).</summary>
    internal void SetKey(int number, NumberKey? to)
    {
        _keys = _keys.Where(k => k.Number != number).Concat(to is null ? [] : [to]).OrderBy(k => k.Number).ToList();
        if (_keysFile.Length > 0)
            KeptSettings.Save(new NumberKeySettings { Keys = _keys }, _keysFile);
        ShowKeyButtons();
        StatusText.Text = to is null ? $"Key {number} is free." : $"Key {number}: {KeyDoes(to)}.";
    }

    /// <summary>What a key can be set to.</summary>
    private void FillKeyMenu(ItemCollection into, int number)
    {
        into.Clear();
        var now = _keys.FirstOrDefault(k => k.Number == number);
        // What it's for, in sight: a tooltip is never seen by finger.
        into.Add(new MenuItem { Header = $"Press {number} to file the song you hear:", IsEnabled = false });
        var labels = new MenuItem { Header = $"_Label for key {number}" };
        foreach (var label in Read(l => l.GetLabels(), []))
            labels.Items.Add(Chosen(label.Name, now is { Kind: NumberKeyKind.Label } && now.Name == label.Name, () => SetKey(number, new NumberKey(number, NumberKeyKind.Label, label.Name))));
        if (labels.Items.Count > 0)
            labels.Items.Add(new Separator());
        var newLabel = new MenuItem { Header = "_New label…" };
        newLabel.Click += async (_, _) =>
        {
            if (await AskName(MoveDialogs.Words("New label", $"For key {number}. It's made when you first give it to a song.", "", "Set")) is { } name)
                SetKey(number, new NumberKey(number, NumberKeyKind.Label, name));
        };
        labels.Items.Add(newLabel);
        into.Add(labels);

        var playlists = new MenuItem { Header = $"_Playlist for key {number}" };
        AddPlaylists(playlists.Items, p => Chosen(p.Name, now is { Kind: NumberKeyKind.Playlist } && now.Playlist == p.Id, () => SetKey(number, new NumberKey(number, NumberKeyKind.Playlist, p.Name, p.Id))));
        if (playlists.Items.Count > 0)
            playlists.Items.Add(new Separator());
        var newPlaylist = new MenuItem { Header = "_New playlist…", IsEnabled = !_isGZJamOpen() && _database is not null };
        newPlaylist.Click += async (_, _) =>
        {
            if (await AskName(MoveDialogs.Words("New playlist", $"For key {number}", "", "Make")) is not { } name)
                return;
            PlaylistInfo? made = null;
            Mark(library =>
            {
                var job = MarkJob.NewPlaylist(library, name, null, [], called => $"Made the playlist {called}, for key {number}.");
                made = job.Made;
                return job;
            });
            await Marking;
            if (made is not null)
                SetKey(number, new NumberKey(number, NumberKeyKind.Playlist, made.Name, made.Id));
        };
        playlists.Items.Add(newPlaylist);
        into.Add(playlists);

        var folder = new MenuItem { Header = $"_Folder for key {number}…" };
        folder.Click += async (_, _) =>
        {
            string servers = ServerDownloadsFolder();
            var window = MoveTo($"Key {number} moves the song you hear to", now?.Folder ?? _lastInto, into => FileSources.IsIn(into, servers) ? ServersFolder : null);
            window.Does("Set the key");
            if (await ShowMoveTo(window) is { } chosen)
                SetKey(number, new NumberKey(number, NumberKeyKind.Folder, Path.GetFileName(Path.TrimEndingDirectorySeparator(chosen)) is { Length: > 0 } name ? name : chosen, Folder: Path.TrimEndingDirectorySeparator(chosen)));
        };
        into.Add(folder);
        if (now is null)
            return;
        into.Add(new Separator());
        var gone = new MenuItem { Header = "_Take the key away" };
        gone.Click += (_, _) => SetKey(number, null);
        into.Add(gone);

        static MenuItem Chosen(string name, bool isSet, Action set)
        {
            var item = new MenuItem { Header = new TextBlock { Text = name }, ToggleType = MenuItemToggleType.Radio, IsChecked = isSet };
            item.Click += (_, _) => set();
            return item;
        }
    }

    /// <summary>A folder was moved or renamed: the keys that go there, or into it, go along.</summary>
    private void KeysFollowFolder(string from, string to)
    {
        foreach (var key in _keys.Where(k => k.Folder is { } folder && FileSources.IsIn(folder, from)).ToList())
        {
            string now = Folders.Same(key.Folder!, from) ? to : Path.Combine(to, Path.GetRelativePath(from, key.Folder!));
            SetKey(key.Number, key with { Folder = now, Name = Path.GetFileName(now) });
        }
    }

    /// <summary>A label has another name: its key goes along.</summary>
    private void KeysFollow(string label, string now)
    {
        foreach (var key in _keys.Where(k => k.Kind == NumberKeyKind.Label && string.Equals(k.Name, label, StringComparison.OrdinalIgnoreCase)).ToList())
            SetKey(key.Number, key with { Name = now });
    }

    // ───────────── Pressing them ─────────────

    /// <summary>A number key: the song heard goes where it says, or comes out of there.</summary>
    internal void PressKey(int number)
    {
        if (_keys.FirstOrDefault(k => k.Number == number) is not { } key)
            StatusText.Text = $"Key {number} isn't set yet: choose what it does with + under the player.";
        else if (HeardRow is not { } row)
            StatusText.Text = "Play a song first: Quick sort files the song you hear.";
        else if (key.Kind == NumberKeyKind.Folder)
            MoveByKey(row, key.Folder!);
        else if (WhyNotMark(row.InLibrary ? [row] : []) is { } why)
            StatusText.Text = why;
        else if (key.Kind == NumberKeyKind.Label)
            Mark(library =>
            {
                bool on = !library.GetLabels(row.Path).Contains(key.Name, StringComparer.OrdinalIgnoreCase);
                return MarkJob.Label(library, [row.Path], key.Name, on, $"{Those([row])}: {(on ? "labeled" : "not labeled")} {key.Name}.");
            });
        else if (PlaylistOf(key) is not { } playlist)
            StatusText.Text = $"The playlist {key.Name} is gone. Right-click key {number} to set it to another.";
        else
            Mark(library => library.CountInPlaylists([row.Path]).ContainsKey(playlist.Id)
                ? MarkJob.TakeOut(library, playlist, [row.Path], _ => $"Took {Those([row])} out of {playlist.Name}.")
                : MarkJob.AddTo(library, playlist, [row.Path], _ => $"Added {Those([row])} to {playlist.Name}."));
        ShowListening();   // the key shows what the song has, whatever was pressed
    }

    private void MoveByKey(SongRow row, string folder)
    {
        if (Folders.Same(row.Folder, folder))
            StatusText.Text = $"{Those([row])} is in {FolderNames.Shown(folder, PathsOf(Roots))} already.";
        else if (_busy)
            StatusText.Text = "GZCrate is busy: try again when it's done.";
        else
            Working = MoveAsync();

        async Task MoveAsync()
        {
            // In the music one that's gone is made again: a folder goes when its last song does.
            var roots = Roots;
            if (await Task.Run(() => Directory.Exists(folder) || roots.Any(r => FileSources.IsIn(folder, r.Path) && Directory.Exists(r.Path))))
                await MoveSongsAsync([row], folder, settled: true);
            else
                StatusText.Text = $"The folder {folder} isn't there.";
        }
    }

    private PlaylistInfo? PlaylistOf(NumberKey key) => _playlists.FirstOrDefault(p => p.Id == key.Playlist && p.IsOwnSongs);

    private string KeyDoes(NumberKey key) => key.Kind switch
    {
        NumberKeyKind.Label => $"the label {key.Name}",
        NumberKeyKind.Playlist => $"the playlist {PlaylistOf(key)?.Name ?? key.Name}",
        _ => $"moves the song to {FolderNames.Shown(key.Folder!, PathsOf(Roots))}",
    };

    // ───────────── Showing them ─────────────

    /// <summary>The keys, made again: one was set, or a playlist has another name.</summary>
    private void ShowKeyButtons()
    {
        foreach (var old in _keyButtons.Values)
            MarksRow.Children.Remove(old);
        _keyButtons.Clear();
        int at = MarksRow.Children.IndexOf(AddKey);
        foreach (var key in _keys)
        {
            var words = new StackPanel
            {
                Children =
                {
                    new Border { Classes = { "led" } },
                    new TextBlock { Text = key.Number.ToString(), Classes = { "figures" } },
                },
            };
            if (key.Kind != NumberKeyKind.Label)
                words.Children.Add(new Viewbox { Classes = { "icon" }, Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center, Child = new Avalonia.Controls.Shapes.Path { Data = LibraryItem.IconOf(key.Kind == NumberKeyKind.Folder ? LibraryItem.FolderIcon : LibraryItem.PlaylistIcon) } });
            words.Children.Add(new TextBlock { Text = PlaylistOf(key)?.Name ?? key.Name, MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeight.SemiBold, LetterSpacing = 0 });
            var button = new ToggleButton { Content = words, Padding = new Avalonia.Thickness(9, 0), Tag = key };
            Avalonia.Automation.AutomationProperties.SetName(button, $"Key {key.Number}: {KeyDoes(key)}");
            ToolTip.SetTip(button, (key.Kind switch
            {
                NumberKeyKind.Folder => $"Moves the song you hear to {key.Folder} ({key.Number})",
                NumberKeyKind.Playlist => $"Puts the song you hear in {PlaylistOf(key)?.Name ?? key.Name} ({key.Number}). Again takes it out",
                _ => $"Labels the song you hear {key.Name} ({key.Number}). Again takes the label off",
            }) + ". Right-click to change the key.");
            button.Click += (_, _) => PressKey(key.Number);
            var menu = new ContextMenu();
            FlyoutMenus.FillAsItOpens(menu, _ => FillKeyMenu(menu.Items, key.Number));
            button.ContextMenu = menu;
            _keyButtons[key.Number] = button;
            MarksRow.Children.Insert(at++, button);
        }
        AddKey.Content = _keys.Count == 0 ? "+ Quick sort" : "+";
        AddKey.IsVisible = _keys.Count < NumberKey.Most;
        ShowKeysLit();
    }

    /// <summary>Lit: the song heard has it, or is there.</summary>
    private void ShowKeysLit()
    {
        var row = _heard is { } heard ? _rows.GetValueOrDefault(heard) : null;
        bool closed = WhyNotListen() is null, marks = row is { InLibrary: true } && closed;
        foreach (var button in _keyButtons.Values)
        {
            var key = (NumberKey)button.Tag!;
            button.IsEnabled = key.Kind == NumberKeyKind.Folder ? row is not null && closed : marks;
            button.IsChecked = row is not null && key.Kind switch
            {
                NumberKeyKind.Label => row.Labels.Contains(key.Name, StringComparer.OrdinalIgnoreCase),
                NumberKeyKind.Playlist => _heardIn.Contains(key.Playlist),
                _ => Folders.Same(row.Folder, key.Folder!),
            };
        }
    }

    /// <summary>The playlists the song heard is in, read again.</summary>
    private void ReadHeardIn() =>
        _heardIn = _heard is { } path && _keys.Any(k => k.Kind == NumberKeyKind.Playlist) ? Read(l => l.CountInPlaylists([path]).Keys.ToHashSet(), []) : new HashSet<long>();
}
