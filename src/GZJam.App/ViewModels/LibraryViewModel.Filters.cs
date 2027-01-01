using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GZJam.Library;

namespace GZJam.App.ViewModels;

/// <summary>
/// The Filter button and the suggestions under the search box (#241): both only ever write into
/// the search text, so the box always shows the whole search.
/// </summary>
public sealed partial class LibraryViewModel
{
    private readonly Dictionary<string, IReadOnlyList<ValueCount>> _suggestionValues = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What the library holds for a field, for the suggestions: the labels with their counts, or
    /// an artist, album, genre or Grouping's values. Kept until a scan or a label change.
    /// </summary>
    public IReadOnlyList<ValueCount> SuggestionValues(string field)
    {
        if (_suggestionValues.TryGetValue(field, out var cached))
            return cached;
        IReadOnlyList<ValueCount> values = field.Equals("label", StringComparison.OrdinalIgnoreCase)
            ? _database.GetLabels().Select(l => new ValueCount(l.Name, l.Count)).ToList()
            : LibraryDatabase.SuggestedFields.Contains(field) ? _database.GetFieldValues(field)
            : TagNames().Any(t => t.Key == field.ToLowerInvariant()) ? _database.GetTagValues(field.ToLowerInvariant())
            : [];
        return _suggestionValues[field] = values;
    }

    /// <summary>
    /// The other tags the library's songs have (#119), most songs first: for the column menu and
    /// the suggestions. Kept by the library until the songs change.
    /// </summary>
    public IReadOnlyList<TagName> TagNames() => _database.GetTagNames();

    /// <summary>The decades the library's songs come from, for Filter › Year.</summary>
    public IReadOnlyList<ValueCount> Decades() => _database.GetDecades();

    private void ForgetSuggestionValues()
    {
        _suggestionValues.Clear();
        _searchWords = null;
    }

    // ───────────── Did you mean...? (#242) ─────────────

    private volatile IReadOnlyList<SearchWord>? _searchWords;

    /// <summary>When a search finds nothing because of a typo: the search with it corrected ("duke ellington"), else null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDidYouMean))]
    public partial string? DidYouMean { get; private set; }

    /// <summary>What the empty list offers: "Did you mean duke ellington?  12 songs".</summary>
    [ObservableProperty]
    public partial string? DidYouMeanText { get; private set; }

    public bool HasDidYouMean => DidYouMean is not null;

    [RelayCommand]
    private void UseDidYouMean()
    {
        if (DidYouMean is { } better)
            SearchText = better;
    }

    /// <summary>
    /// On the search's own thread, once it found nothing: the search with its misspelled words
    /// corrected, and how many songs that finds, where it was searched. Null if no word was
    /// misspelled, or the corrected search finds nothing either.
    /// </summary>
    private (string Text, int Count)? DidYouMeanFor(string text, FolderScope? scope, CancellationToken cancel, double near, long? playlist,
        IReadOnlyCollection<long>? notInRoots, bool onlyITunes = false, string? venue = null)
    {
        if (!SearchFilters.HasWords(text))
            return null;
        var words = _searchWords ??= _database.GetSearchWords();
        cancel.ThrowIfCancellationRequested();
        if (SearchSpelling.Suggest(text, words) is not { } better)
            return null;
        int count = _database.Search(better, scope, cancel, near, playlist, notInRoots, onlyITunes, venue).Count;
        return count > 0 ? (better, count) : null;
    }

    /// <summary>The Filter button lights up while one of its filters (energy, hearts, played, year, a field) is in the search.</summary>
    public bool HasMoreFilters => SearchFilters.HasGroupOrField(SearchText);

    /// <summary>Puts a filter on <paramref name="field"/> in place of any already there (null: removes it).</summary>
    public void SetFieldFilter(string field, string? filter) => SearchText = SearchFilters.SetField(SearchText, field, filter);
}
