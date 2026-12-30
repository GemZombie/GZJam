using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using GZJam.Library;

namespace GZCrate.App.Look;

/// <summary>
/// The search box over the songs (#546): GZJam's search words, with its suggestions as the DJ
/// types. They never take the keyboard from the box: ↓ and ↑ choose, Enter or Tab uses the chosen
/// one, Escape closes them, and typing on carries on.
/// </summary>
public partial class SearchField : UserControl
{
    private readonly Dictionary<string, IReadOnlyList<ValueCount>> _values = new(StringComparer.OrdinalIgnoreCase);
    private SearchSuggestionList? _suggestions;
    private int _chosen = -1;

    public SearchField()
    {
        InitializeComponent();
        Box.TextChanged += (_, _) => Suggest();
        Box.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.CaretIndexProperty)
                Suggest();
            if (e.Property != TextBox.TextProperty)
                return;
            ClearButton.IsVisible = Text.Length > 0;
            TextChanged?.Invoke();   // at once: the box's own TextChanged comes later, after the list may have changed
        };
        Box.LostFocus += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (!Box.IsFocused)
                CloseSuggestions();
        });
        Box.AddHandler(KeyDownEvent, (_, e) => e.Handled = OnKey(e), RoutingStrategies.Tunnel);
        ClearButton.Click += (_, _) =>
        {
            Text = "";
            Box.Focus();
        };
    }

    public event Action? TextChanged;

    /// <summary>Where the suggestions come from.</summary>
    internal LibraryDatabase? Library { get; set; }

    internal string Text
    {
        get => Box.Text ?? "";
        set => Box.Text = value;
    }

    internal string? Placeholder
    {
        get => Box.PlaceholderText;
        set => Box.PlaceholderText = value;
    }

    /// <summary>The suggestions showing now, for tests.</summary>
    internal IReadOnlyList<SearchSuggestion> Shown => Suggestions.IsOpen ? _suggestions?.Items ?? [] : [];

    internal void Start()
    {
        Box.Focus();
        Box.SelectAll();
    }

    /// <summary>The library's songs changed: what's suggested is read again.</summary>
    internal void Forget() => _values.Clear();

    private IReadOnlyList<ValueCount> Values(string field)
    {
        if (Library is not { } library)
            return [];
        if (_values.TryGetValue(field, out var kept))
            return kept;
        string key = field.ToLowerInvariant();
        return _values[field] = key == "label" ? library.GetLabels().Select(l => new ValueCount(l.Name, l.Count)).ToList()
            : LibraryDatabase.SuggestedFields.Contains(field) ? library.GetFieldValues(field)
            : library.GetTagNames().Any(t => t.Key == key) ? library.GetTagValues(key)
            : [];
    }

    private void Suggest()
    {
        var list = Box.IsFocused && Library is { } library ? SearchSuggestions.For(Text, Box.CaretIndex, Values, library.GetTagNames()) : null;
        if (list is null)
        {
            CloseSuggestions();
            return;
        }
        bool same = _suggestions is not null && Suggestions.IsOpen && _suggestions.Items.SequenceEqual(list.Items);
        _suggestions = list;
        if (same)
            return;   // the caret moved on, the list didn't change: keep the choice
        _chosen = -1;
        ShowRows(list);
        Suggestions.MinWidth = Box.Bounds.Width;
        Suggestions.IsOpen = true;
    }

    private void CloseSuggestions()
    {
        Suggestions.IsOpen = false;
        _suggestions = null;
        _chosen = -1;
    }

    private void ShowRows(SearchSuggestionList list)
    {
        SuggestionRows.Children.Clear();
        foreach (var item in list.Items)
        {
            bool filter = item.Text.EndsWith(':');
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12 };
            Add(line, 0, item.Text, item.Insert is null ? "muted" : filter ? "filter" : "name").MinWidth = filter ? 76 : 0;
            if (item.Detail is { } detail)
                Add(line, 1, detail, "muted");
            if (item.Count is { } count)
                Add(line, 2, count.ToString("N0"), "muted");
            var row = new Border { Classes = { "suggestion" }, Child = line };
            if (item.Insert is null)
                row.Classes.Add("hint");
            else
                row.PointerPressed += (_, e) =>   // as it's pressed, before the box would lose the focus
                {
                    e.Handled = true;
                    Use(item);
                };
            SuggestionRows.Children.Add(row);
        }

        static TextBlock Add(Grid line, int column, string text, string look)
        {
            var block = new TextBlock { Text = text, Classes = { look }, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(block, column);
            line.Children.Add(block);
            return block;
        }
    }

    private void Use(SearchSuggestion item)
    {
        if (_suggestions is not { } list || item.Insert is null)
            return;
        var (text, caret) = SearchSuggestions.Apply(Text, list, item);
        CloseSuggestions();
        Box.Focus();
        Box.Text = text;
        Box.CaretIndex = caret;
        Suggest();   // after artist: come the artists
    }

    /// <summary>The keys that work the suggestions while they show, and Escape, which empties the box. True: the key was theirs.</summary>
    private bool OnKey(KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None)
            return false;
        if (!Suggestions.IsOpen || _suggestions is not { } list)
        {
            if (e.Key != Key.Escape || Text.Length == 0)
                return false;
            Text = "";
            return true;
        }
        switch (e.Key)
        {
            case Key.Down: Choose(list, +1); return true;
            case Key.Up: Choose(list, -1); return true;
            case Key.Enter or Key.Tab when _chosen >= 0 && _chosen < list.Items.Count:
                Use(list.Items[_chosen]);
                return true;
            case Key.Escape:
                CloseSuggestions();
                return true;
            default:
                return false;
        }
    }

    /// <summary>The next one up or down, skipping hints; none above the first.</summary>
    private void Choose(SearchSuggestionList list, int step)
    {
        int next = _chosen + step;
        while (next >= 0 && next < list.Items.Count && list.Items[next].Insert is null)
            next += step;
        _chosen = next < 0 ? -1 : next < list.Items.Count ? next : _chosen;
        for (int i = 0; i < SuggestionRows.Children.Count; i++)
            SuggestionRows.Children[i].Classes.Set("chosen", i == _chosen);
    }
}
