using System.ComponentModel;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Media;
using GZJam.Library;

namespace GZCrate.App;

internal enum FilesItemKind { Heading, Music, Place, Drive, Stick, Folder }

/// <summary>A line in Files (#547): a music folder, a place or drive of the computer's, a USB stick, or a folder in one.</summary>
internal sealed class FilesItem(FilesItemKind kind, string name, string path = "", FilesItem? parent = null) : INotifyPropertyChanged
{
    private bool _isExpanded, _hasFolders = true;
    private int? _count;

    public FilesItemKind Kind { get; } = kind;
    public string Name { get; } = name;
    public string Path { get; } = path;
    public FilesItem? Parent { get; } = parent;
    public int Depth { get; } = parent is null ? 0 : parent.Depth + 1;

    /// <summary>"MUSIC FOLDERS" or "THIS COMPUTER": it names what's under it, and can't be chosen.</summary>
    public bool IsHeading => Kind == FilesItemKind.Heading;
    public bool IsFolder => !IsHeading;

    public string? Tip => IsHeading ? null : Path;

    // Deep folders don't push their own names off the panel.
    public Thickness Indent { get; } = new(Math.Min(parent is null ? 0 : parent.Depth + 1, 9) * 14, 0, 0, 0);

    /// <summary>A music folder shows its whole path, and of a long one the end.</summary>
    public TextTrimming Trimming => Kind == FilesItemKind.Music ? TextTrimming.PrefixCharacterEllipsis : TextTrimming.CharacterEllipsis;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            _isExpanded = value;
            Changed(nameof(IsExpanded));
        }
    }

    /// <summary>There are folders in it to show; taken for so until it's looked at.</summary>
    public bool HasFolders
    {
        get => _hasFolders;
        set
        {
            if (_hasFolders == value)
                return;
            _hasFolders = value;
            Changed(nameof(CanOpen));
        }
    }

    public bool CanOpen => IsFolder && HasFolders;

    /// <summary>The songs in it, while it's the one listed.</summary>
    public int? Count
    {
        get => _count;
        set
        {
            _count = value;
            Changed(nameof(CountText));
        }
    }

    public string CountText => Count?.ToString("N0") ?? "";

    public Geometry? Icon => Kind switch
    {
        FilesItemKind.Heading => null,
        FilesItemKind.Music => LibraryItem.IconOf("M9 17.5V5.5L19.5 3.5V15.5 M6.5 15A2.5 2.5 0 1 1 6.5 20A2.5 2.5 0 1 1 6.5 15Z M17 13A2.5 2.5 0 1 1 17 18A2.5 2.5 0 1 1 17 13Z"),
        FilesItemKind.Drive => LibraryItem.IconOf("M3.5 8.5A1.5 1.5 0 0 1 5 7H19A1.5 1.5 0 0 1 20.5 8.5V15.5A1.5 1.5 0 0 1 19 17H5A1.5 1.5 0 0 1 3.5 15.5Z M16 12H17.5"),
        FilesItemKind.Stick => LibraryItem.IconOf("M8 9.5H16V19A1.5 1.5 0 0 1 14.5 20.5H9.5A1.5 1.5 0 0 1 8 19Z M9.5 9.5V3.5H14.5V9.5"),
        _ => LibraryItem.IconOf("M3.5 6A1.5 1.5 0 0 1 5 4.5H9L11.5 7H19A1.5 1.5 0 0 1 20.5 8.5V18A1.5 1.5 0 0 1 19 19.5H5A1.5 1.5 0 0 1 3.5 18Z"),
    };

    /// <summary>The same line, read again.</summary>
    public bool Is(FilesItem other) => Kind == other.Kind && Name == other.Name && Path == other.Path;

    private void Changed(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// The folders in Files (#547), as the lines of a list: the music folders first, then the computer's
/// places, drives and USB sticks. What's in a folder is read when it's opened, off the window's thread,
/// and never searched. Used on the window's thread.
/// </summary>
internal sealed class FilesTree
{
    private readonly List<string> _music = [];
    private readonly List<FilePlace> _others = [];   // opened from elsewhere: a network folder, say
    private IReadOnlyList<FilePlace> _places = [], _sticks = [];
    private bool _looking;

    /// <summary>The lines shown, in their order.</summary>
    public AvaloniaList<FilesItem> Items { get; } = [];

    /// <summary>The computer's own places and drives (tests have their own).</summary>
    public Func<IReadOnlyList<FilePlace>> Places { get; set; } = ThisComputer;

    /// <summary>The USB sticks plugged in now (tests have their own).</summary>
    public Func<IReadOnlyList<FilePlace>> Sticks { get; set; } = FileSources.Sticks;

    /// <summary>Done when the arrows of the folders last shown are right (tests wait on it).</summary>
    public Task Looked { get; private set; } = Task.CompletedTask;

    /// <summary>Desktop, Downloads and Music, then the drives; a Mac and Linux have the home folder in their place.</summary>
    private static IReadOnlyList<FilePlace> ThisComputer()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return [.. FileSources.Places(), .. OperatingSystem.IsWindows() ? FileSources.Drives() : [new FilePlace("Home", home, FilesKind.Place)]];
    }

    /// <summary>The top of the tree as it is now; what was open stays open.</summary>
    public async Task LoadAsync(IReadOnlyList<string> music)
    {
        var (places, sticks) = await Task.Run(() => (Places(), Sticks()));
        _music.Clear();
        _music.AddRange(music);
        (_places, _sticks) = (places, sticks);
        ShowTop();
    }

    private void ShowTop()
    {
        List<FilesItem> top = [];
        if (_music.Count > 0)
            top.Add(new FilesItem(FilesItemKind.Heading, "MUSIC FOLDERS"));
        top.AddRange(_music.Select(m => new FilesItem(FilesItemKind.Music, System.IO.Path.TrimEndingDirectorySeparator(m), m)));
        var others = _places.Concat(_others).Concat(_sticks).ToList();
        if (others.Count > 0 || _music.Count == 0)
            top.Add(new FilesItem(FilesItemKind.Heading, "THIS COMPUTER"));
        foreach (var place in others)
        {
            if (!_music.Any(m => Folders.Same(m, place.Path)))   // it's at the top already
                top.Add(new FilesItem(KindOf(place.Kind), place.Name, place.Path));
        }
        Merge(null, top);
    }

    private static FilesItemKind KindOf(FilesKind kind) => kind switch
    {
        FilesKind.Drive => FilesItemKind.Drive,
        FilesKind.Stick => FilesItemKind.Stick,
        _ => FilesItemKind.Place,
    };

    /// <summary>A stick put in shows, and one pulled out goes. The folders that came or went.</summary>
    public async Task<IReadOnlyList<string>> CheckSticksAsync()
    {
        if (_looking)
            return [];
        _looking = true;
        try
        {
            var now = await Task.Run(Sticks);
            var changed = now.Except(_sticks).Concat(_sticks.Except(now)).Select(s => s.Path).ToList();
            if (changed.Count > 0)
            {
                _sticks = now;
                ShowTop();
            }
            return changed;
        }
        finally
        {
            _looking = false;
        }
    }

    /// <summary>Shows the folders in one, as they are now.</summary>
    public async Task OpenAsync(FilesItem item)
    {
        if (item.IsHeading)
            return;
        item.IsExpanded = true;
        var folders = await Task.Run(() => FileSources.Folders(item.Path));
        if (!item.IsExpanded || !Items.Contains(item))
            return;   // closed again, or gone, meanwhile
        Merge(item, folders.Select(f => new FilesItem(FilesItemKind.Folder, f.Name, f.Path, item)).ToList());
        item.HasFolders = folders.Count > 0;
        if (folders.Count == 0)
            item.IsExpanded = false;
        Looked = LookAsync(ChildrenOf(item));
    }

    public void Close(FilesItem item)
    {
        item.IsExpanded = false;
        int at = Items.IndexOf(item), below = SizeAt(at) - 1;
        if (at >= 0 && below > 0)
            Items.RemoveRange(at + 1, below);
    }

    /// <summary>The folders open are read again: one was made, renamed or taken away.</summary>
    public async Task RefreshAsync()
    {
        foreach (var item in Items.Where(i => i.IsExpanded).ToList())
        {
            if (Items.Contains(item))
                await OpenAsync(item);
        }
    }

    /// <summary>
    /// The line of any folder, with those above it opened: in the music folder it's in, else in the
    /// nearest place. One in none of them (on a network, say) gets a line of its own.
    /// </summary>
    public async Task<FilesItem> ShowAsync(string path)
    {
        path = Path.TrimEndingDirectorySeparator(path);
        FilesItem? Top() => Items.Where(i => i is { Depth: 0, IsHeading: false } && FileSources.IsIn(path, i.Path))
            .OrderByDescending(i => i.Kind == FilesItemKind.Music).ThenByDescending(i => Path.TrimEndingDirectorySeparator(i.Path).Length).FirstOrDefault();
        if (Top() is not { } item)
        {
            _others.Add(new FilePlace(Path.GetFileName(path) is { Length: > 0 } name ? name : path, path, FilesKind.Place));
            ShowTop();
            item = Top()!;
        }
        while (!Folders.Same(item.Path, path))
        {
            await OpenAsync(item);
            if (ChildrenOf(item).FirstOrDefault(c => FileSources.IsIn(path, c.Path)) is not { } next)
            {
                // A hidden folder isn't listed, but this one was asked for.
                string part = Path.GetRelativePath(item.Path, path).Split(Path.DirectorySeparatorChar)[0];
                next = new FilesItem(FilesItemKind.Folder, part, Path.Combine(item.Path, part), item);
                (item.IsExpanded, item.HasFolders) = (true, true);
                int at = Items.IndexOf(item);
                if (at < 0)
                    return item;   // the stick was pulled out
                Items.Insert(at + 1, next);
            }
            item = next;
        }
        return item;
    }

    /// <summary>The line above, or the first one below; for the arrow keys.</summary>
    public FilesItem? FirstIn(FilesItem item) => Items.ElementAtOrDefault(Items.IndexOf(item) + 1) is { } next && next.Parent == item ? next : null;

    private List<FilesItem> ChildrenOf(FilesItem? parent) => Items.Where(i => i.Parent == parent).ToList();

    /// <summary>How many lines a folder takes, with those under it.</summary>
    private int SizeAt(int at)
    {
        if (at < 0)
            return 0;
        int end = at + 1;
        while (end < Items.Count && Items[end].Depth > Items[at].Depth)
            end++;
        return end - at;
    }

    /// <summary>What's under a line made to be <paramref name="wanted"/>; the lines that stay keep what's open in them.</summary>
    private void Merge(FilesItem? parent, IReadOnlyList<FilesItem> wanted)
    {
        var keep = wanted.Select(w => (w.Kind, w.Name, w.Path)).ToHashSet();
        foreach (var gone in ChildrenOf(parent).Where(c => !keep.Contains((c.Kind, c.Name, c.Path))))
            Remove(gone);
        int at = parent is null ? 0 : Items.IndexOf(parent) + 1;
        if (ChildrenOf(parent).Count == 0)
        {
            Items.InsertRange(at, wanted);   // in one go: a folder may have thousands
            return;
        }
        foreach (var want in wanted)
        {
            if (at < Items.Count && Items[at].Parent == parent && Items[at].Is(want))
            {
                at += SizeAt(at);
                continue;
            }
            foreach (var elsewhere in Items.Skip(at).Where(i => i.Parent == parent && i.Is(want)).ToList())
                Remove(elsewhere);
            Items.Insert(at++, want);
        }

        void Remove(FilesItem item)
        {
            int from = Items.IndexOf(item);
            Items.RemoveRange(from, SizeAt(from));
        }
    }

    /// <summary>Takes the arrow off the folders with none in them.</summary>
    private static async Task LookAsync(IReadOnlyList<FilesItem> items)
    {
        var none = await Task.Run(() => items.Where(i => !i.IsExpanded && !HasAny(i.Path)).ToList());
        foreach (var item in items)
            item.HasFolders = item.IsExpanded || !none.Contains(item);
    }

    private static bool HasAny(string folder)
    {
        try
        {
            var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
            return Directory.EnumerateDirectories(folder, "*", options).Any(d => !Path.GetFileName(d).StartsWith('.'));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
