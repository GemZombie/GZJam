using System.ComponentModel;
using Avalonia.Controls;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>An album in <see cref="CollectionWindow"/>: ticked if it's to be marked as a collection.</summary>
internal sealed class CollectionChoice(Album album, bool isMarked) : INotifyPropertyChanged
{
    private bool _isChosen = isMarked;

    private readonly bool _wasChosen = isMarked;

    public Album Album { get; } = album;

    /// <summary>The tick isn't what its files say now.</summary>
    public bool Changes => _isChosen != _wasChosen;

    public string Name => Album.Name;
    public string Folder => Album.FullFolder;
    public string FirstSong => Album.FirstSong;

    /// <summary>"20 artists · 24 songs", and the album artist that Various Artists takes the place of.</summary>
    public string Counts { get; } = string.Join(" · ", new[]
    {
        ArtistsOf(album) is { Count: var artists } && artists == 1 ? "1 artist" : $"{ArtistsOf(album).Count} artists",
        album.Songs.Count == 1 ? "1 song" : $"{album.Songs.Count} songs",
        album.Songs.Select(s => s.AlbumArtist).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a) && !Collections.IsVarious(a)) is { } now ? $"album artist now: {now}" : "",
    }.Where(part => part.Length > 0));

    /// <summary>Its artists, so a band's album with guests shows for what it is.</summary>
    public string Artists { get; } = string.Join(", ", ArtistsOf(album).Take(12));

    public bool IsChosen
    {
        get => _isChosen;
        set
        {
            if (_isChosen == value)
                return;
            _isChosen = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChosen)));
        }
    }

    private static IReadOnlyList<string> ArtistsOf(Album album) =>
        album.Songs.Select(s => s.Artist?.Trim()).OfType<string>().Where(a => a.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Mark collections (#573, #578): the albums by many artists, each with its artists, and ticked if
/// it's marked now. Ticking one marks it, unticking takes the mark off, and nothing is written before
/// the key is pressed. Closes with the albums to change, or null for Cancel.
/// </summary>
public partial class CollectionWindow : Window
{
    private bool _ticking;

    public CollectionWindow() => InitializeComponent();

    /// <param name="albums">Each album, and whether it's marked now.</param>
    internal CollectionWindow(IReadOnlyList<(Album Album, bool IsMarked)> albums) : this()
    {
        Choices = albums.Select(a => new CollectionChoice(a.Album, a.IsMarked)).ToList();
        foreach (var choice in Choices)
            choice.PropertyChanged += (_, _) => ShowSummary();
        AlbumBoxes.ItemsSource = Choices;
        AllBox.IsVisible = albums.Count > 1;
        AllBox.Content = $"All {albums.Count:N0} albums";
        AllBox.IsCheckedChanged += (_, _) =>
        {
            if (_ticking)
                return;
            _ticking = true;
            foreach (var choice in Choices)
                choice.IsChosen = AllBox.IsChecked == true;
            _ticking = false;
            ShowSummary();
        };
        CancelButton.Click += (_, _) => Close(null);
        MarkButton.Click += (_, _) => Use();
        ShowSummary();
    }

    /// <summary>The albums listed (tests tick them).</summary>
    internal IReadOnlyList<CollectionChoice> Choices { get; } = [];

    /// <summary>The albums the window closed with, to mark or not; null until then.</summary>
    internal IReadOnlyList<CollectionChoice>? Result { get; private set; }

    private IReadOnlyList<CollectionChoice> Changed => Choices.Where(c => c.Changes).ToList();

    private void ShowSummary()
    {
        if (_ticking)
            return;
        int ticked = Choices.Count(c => c.IsChosen);
        _ticking = true;
        AllBox.IsChecked = ticked == Choices.Count ? true : ticked == 0 ? false : null;
        _ticking = false;
        var changed = Changed;
        int mark = changed.Count(c => c.IsChosen), unmark = changed.Count - mark, songs = changed.Sum(c => c.Album.Songs.Count);
        SummaryText.Text = changed.Count == 0 ? $"{(ticked == 0 ? "None" : ticked == Choices.Count ? "All" : $"{ticked:N0} of {Choices.Count:N0}")} marked now"
            : songs == 1 ? "1 file will change" : $"{songs:N0} files will change";
        MarkButton.IsEnabled = changed.Count > 0;
        MarkButton.Content = changed.Count == 0 ? "Mark"
            : mark > 0 && unmark > 0 ? $"Mark {mark:N0}, unmark {unmark:N0}"
            : $"{(mark > 0 ? "Mark" : "Unmark")} {(changed.Count == 1 ? "1 album" : $"{changed.Count:N0} albums")}";
    }

    internal void Use()
    {
        if (Changed is not { Count: > 0 } changed)
            return;
        Result = changed;
        Close(changed);
    }
}
