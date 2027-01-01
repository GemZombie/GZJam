using Avalonia.Controls;
using GZJam.Library;
using Microsoft.Data.Sqlite;

namespace GZCrate.App;

/// <summary>What a smart playlist is called and searches for.</summary>
internal sealed record SmartSearch(string Name, string Search);

/// <summary>Makes a smart playlist (#596), or changes what one searches for, and says how many songs that finds.</summary>
public partial class SmartPlaylistWindow : Window
{
    private readonly Func<string, CancellationToken, int>? _count;
    private readonly string _was = "";
    private CancellationTokenSource? _counting;

    public SmartPlaylistWindow() => InitializeComponent();

    /// <param name="playlist">The one to change; null makes another.</param>
    /// <param name="search">What it starts with.</param>
    /// <param name="place">Where it looks, by name.</param>
    /// <param name="count">How many songs a search finds; null where that isn't told.</param>
    internal SmartPlaylistWindow(LibraryDatabase library, PlaylistInfo? playlist, string search, string place, Func<string, CancellationToken, int>? count) : this()
    {
        _count = count;
        _was = playlist?.Search ?? "";
        Place = place;
        SearchBox.Library = library;
        SearchBox.Placeholder = "What to search for";
        Title = playlist is null ? "New smart playlist" : "Change its search";
        Heading.Text = playlist is null ? "New smart playlist" : $"What {playlist.Name} searches for";
        NameLabel.IsVisible = NameBox.IsVisible = playlist is null;
        NameBox.Text = playlist?.Name ?? "";
        SaveButton.Content = playlist is null ? "Make" : "Save";
        SearchBox.Text = search;
        SearchBox.TextChanged += ShowFound;
        SaveButton.Click += (_, _) => Use();
        CancelButton.Click += (_, _) => Close(null);
        Opened += (_, _) =>
        {
            if (playlist is null && search.Length > 0)
                NameBox.Focus();   // it's searched already: only a name to give
            else
                SearchBox.Start();
        };
        Closed += (_, _) => _counting?.Cancel();
        ShowFound();
    }

    private string Place { get; } = "";

    /// <summary>Done when it says how many songs there are (tests wait on it).</summary>
    internal Task Counted { get; private set; } = Task.CompletedTask;

    private string Search => LibraryDatabase.TidySearch(SearchBox.Text) ?? "";

    private void ShowFound()
    {
        NameBox.PlaceholderText = Search.Length > 0 ? Search : "Name";
        SaveButton.IsEnabled = Search.Length > 0 && Search != _was;
        _counting?.Cancel();
        if (Search.Length == 0 || _count is null)
        {
            FoundText.Text = $"It looks in {Place}.";
            return;
        }
        Counted = CountAsync(Search, _count, (_counting = new CancellationTokenSource()).Token);
    }

    private async Task CountAsync(string search, Func<string, CancellationToken, int> count, CancellationToken stop)
    {
        try
        {
            await Task.Delay(180, stop);
            int found = await Task.Run(() => count(search, stop), stop);
            if (!stop.IsCancellationRequested)
                FoundText.Text = found == 0 ? $"No songs in {Place} now." : $"{(found == 1 ? "1 song" : $"{found:N0} songs")} in {Place} now.";
        }
        catch (OperationCanceledException)
        {
            // Typed on.
        }
        catch (SqliteException)
        {
            FoundText.Text = "";   // it says so when it's made
        }
    }

    /// <summary>Takes it as typed. With no name, it's called what it searches for.</summary>
    internal void Use()
    {
        if (SaveButton.IsEnabled)
            Close(new SmartSearch(string.IsNullOrWhiteSpace(NameBox.Text) ? Search : NameBox.Text.Trim(), Search));
    }
}
