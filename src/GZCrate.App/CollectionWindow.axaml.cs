using System.ComponentModel;
using Avalonia.Controls;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>An album offered in <see cref="CollectionWindow"/>, ticked or not.</summary>
internal sealed class CollectionChoice(Album album) : INotifyPropertyChanged
{
    private bool _isChosen = true;

    public Album Album { get; } = album;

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
/// Mark as a collection (#573): the albums whose files will say Various Artists and carry the
/// compilation tag, each with its artists and a tick, before anything is written. Closes with the
/// albums ticked, or null for Cancel.
/// </summary>
public partial class CollectionWindow : Window
{
    private bool _ticking;

    public CollectionWindow() => InitializeComponent();

    internal CollectionWindow(IReadOnlyList<Album> albums) : this()
    {
        Title = albums.Count == 1 ? "Mark as a collection" : "Mark as collections";
        Choices = albums.Select(a => new CollectionChoice(a)).ToList();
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

    /// <summary>The albums offered (tests tick them).</summary>
    internal IReadOnlyList<CollectionChoice> Choices { get; } = [];

    /// <summary>The albums the window closed with; null until Mark.</summary>
    internal IReadOnlyList<Album>? Result { get; private set; }

    private IReadOnlyList<Album> Chosen => Choices.Where(c => c.IsChosen).Select(c => c.Album).ToList();

    private void ShowSummary()
    {
        if (_ticking)
            return;
        var chosen = Chosen;
        _ticking = true;
        AllBox.IsChecked = chosen.Count == Choices.Count ? true : chosen.Count == 0 ? false : null;
        _ticking = false;
        int songs = chosen.Sum(a => a.Songs.Count);
        SummaryText.Text = chosen.Count == 0 ? "Tick the albums to mark." : songs == 1 ? "1 file will change" : $"{songs:N0} files will change";
        MarkButton.IsEnabled = chosen.Count > 0;
        MarkButton.Content = chosen.Count == 1 ? "Mark 1 album" : chosen.Count == 0 ? "Mark" : $"Mark {chosen.Count:N0} albums";
    }

    internal void Use()
    {
        if (Chosen is not { Count: > 0 } chosen)
            return;
        Result = chosen;
        Close(chosen);
    }
}
