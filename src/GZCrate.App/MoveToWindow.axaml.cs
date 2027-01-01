using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// The folder to move something into (#564): the music folders as in Files, a box to find one by its
/// name, and <i>New folder</i>. From Files, the rest of the computer is there too. Closes with the folder.
/// </summary>
public partial class MoveToWindow : Window
{
    private readonly FilesTree _tree;
    private readonly IReadOnlyList<string> _music;
    private readonly Func<string, string?> _whyNot;
    private Task<IReadOnlyList<string>>? _all;
    private int _finding;

    /// <summary>For the visual designer.</summary>
    public MoveToWindow() : this("", [], new FilesTree(), null, _ => null)
    {
    }

    /// <param name="what">"Move 3 songs to".</param>
    /// <param name="start">The folder shown first; null: the music folders, closed.</param>
    /// <param name="whyNot">Why they can't go into a folder; null: they can.</param>
    internal MoveToWindow(string what, IReadOnlyList<string> music, FilesTree tree, string? start, Func<string, string?> whyNot)
    {
        InitializeComponent();
        (_music, _tree, _whyNot) = (music, tree, whyNot);
        WhatText.Text = what;
        FolderList.ItemsSource = tree.Items;
        FolderList.ContainerPrepared += (_, e) =>
        {
            bool heading = FolderList.ItemsSource is IReadOnlyList<FilesItem> items && e.Index < items.Count && items[e.Index].IsHeading;
            (e.Container.IsHitTestVisible, e.Container.Focusable) = (!heading, !heading);
        };
        FolderList.SelectionChanged += (_, _) =>
        {
            if (Chosen is { } item)
                FolderList.ScrollIntoView(item);   // it doesn't by itself (#583)
            ShowChosen();
        };
        FolderList.AddHandler(Button.ClickEvent, async (_, e) =>
        {
            if (e.Source is Button { DataContext: FilesItem item })
                await FoldAsync(item, !item.IsExpanded);
        });
        FolderList.DoubleTapped += async (_, e) =>
        {
            if (e.Source is Control { DataContext: FilesItem { CanOpen: true } item } at && at.FindAncestorOfType<Button>(includeSelf: true) is null)
                await FoldAsync(item, !item.IsExpanded);
        };
        FolderList.AddHandler(KeyDownEvent, async (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.None || Chosen is not { } item || e.Key is not (Key.Left or Key.Right))
                return;
            e.Handled = true;
            if (item.IsExpanded != (e.Key == Key.Right) && item.CanOpen)
                await FoldAsync(item, e.Key == Key.Right);
        }, RoutingStrategies.Tunnel);
        FindBox.TextChanged += (_, _) => Working = FindAsync();
        NewButton.Click += async (_, _) => await (Working = NewFolderAsync());
        CancelButton.Click += (_, _) => Close(null);
        MoveButton.Click += (_, _) => Close(Chosen!.Path);
        AskName = window => window.ShowDialog<string?>(this);
        ShowChosen();
        Working = StartAsync(start);
    }

    /// <summary>What choosing a folder is for, if it isn't to move something now (#595): the window's title, and its bright key.</summary>
    internal void Does(string what) => (Title, MoveButton.Content) = (what, what);

    /// <summary>Done when what's listed is there (tests wait on it).</summary>
    internal Task Working { get; private set; }

    /// <summary>Asks for the new folder's name; tests answer it themselves.</summary>
    internal Func<Window, Task<string?>> AskName { get; set; }

    internal FilesTree Tree => _tree;

    private FilesItem? Chosen => FolderList.SelectedItem as FilesItem;

    private async Task StartAsync(string? start)
    {
        await _tree.LoadAsync(_music);
        foreach (var music in _tree.Items.Where(i => i.Kind == FilesItemKind.Music).ToList())
        {
            if (_music.Count <= 3 || start is not null && FileSources.IsIn(start, music.Path))
                await _tree.OpenAsync(music);
        }
        if (start is not null && await Task.Run(() => Directory.Exists(start)))
            Select(await _tree.ShowAsync(start));
    }

    private void Select(FilesItem item)
    {
        FolderList.SelectedItem = item;
        FolderList.ScrollIntoView(item);
    }

    private async Task FoldAsync(FilesItem item, bool open)
    {
        var chosen = Chosen;
        if (open)
            await _tree.OpenAsync(item);
        else
            _tree.Close(item);
        FolderList.SelectedItem = chosen is not null && _tree.Items.Contains(chosen) ? chosen : null;
    }

    private void ShowChosen()
    {
        string? why = Chosen is { } item ? _whyNot(item.Path) : "Choose the folder they go into.";
        MoveButton.IsEnabled = Chosen is not null && why is null;
        NewButton.IsEnabled = Chosen is not null;
        WhyText.Text = why ?? "";
    }

    /// <summary>Folders by their name, wherever they are in the music; with the box empty, the tree again.</summary>
    private async Task FindAsync()
    {
        int finding = ++_finding;
        string text = FindBox.Text?.Trim() ?? "";
        if (text.Length == 0)
        {
            string? was = Chosen?.Path;
            FolderList.ItemsSource = _tree.Items;
            if (was is not null)
                Select(await _tree.ShowAsync(was));
            return;
        }
        var all = await (_all ??= Task.Run(() => AllFolders(_music)));
        if (finding != _finding)
            return;   // typed on
        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // The last word is in the folder's own name, so a folder's insides don't all come up with it.
        var found = all.Select(p => (Path: p, Shown: FolderNames.Shown(p, _music)))
            .Where(f => words.All(w => f.Shown.Contains(w, StringComparison.CurrentCultureIgnoreCase)) && Path.GetFileName(f.Path).Contains(words[^1], StringComparison.CurrentCultureIgnoreCase))
            .Take(200).Select(f => new FilesItem(FilesItemKind.Folder, f.Shown, f.Path) { HasFolders = false }).ToList();
        FolderList.ItemsSource = found;
        FolderList.SelectedItem = found.FirstOrDefault();
        if (found.Count == 0)
            WhyText.Text = "No folder in your music has that name.";
    }

    private static IReadOnlyList<string> AllFolders(IReadOnlyList<string> music)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
        var all = new List<string>();
        foreach (string folder in music.Where(Directory.Exists))
            all.AddRange(Directory.EnumerateDirectories(folder, "*", options));
        return all.Distinct(StringComparer.Ordinal).Order(NaturalComparer.Instance).ToList();
    }

    private async Task NewFolderAsync()
    {
        if (Chosen is not { } into || await FolderNames.NewFolderAsync(into.Path, _music, AskName) is not { } made)
            return;
        if (made.Why is { } why)
        {
            WhyText.Text = why;
            return;
        }
        _all = null;
        FindBox.Text = "";
        FolderList.ItemsSource = _tree.Items;
        if (_tree.Items.FirstOrDefault(i => i.Path == into.Path) is { } above)
            above.HasFolders = true;
        Select(await _tree.ShowAsync(made.Path));
    }
}
