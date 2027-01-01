using System.ComponentModel;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// One field of the tag panel: the selected songs' value, or <see cref="SongTools.Keep"/> where
/// they differ. What's typed goes to every selected song as a change not saved yet; leaving
/// "&lt; keep &gt;" as it is changes nothing.
/// </summary>
internal sealed class TagField(string field, string label) : INotifyPropertyChanged
{
    private IReadOnlyList<SongRow> _rows = [];
    private string _text = "";

    public string Field { get; } = field;
    public string Label { get; } = label;

    /// <summary>Needs little room: the year and the track share a line.</summary>
    public bool IsShort => Field is SongFields.Year or SongFields.Track;

    public string Text
    {
        get => _text;
        set
        {
            value ??= "";
            if (value == _text)
                return;
            _text = value;
            if (value != SongTools.Keep && SongTools.Problem(Field, value) is null)
            {
                foreach (var row in _rows)
                    row.Set(Field, value);
            }
            Raise(nameof(Text), nameof(IsKeep), nameof(IsChanged), nameof(Problem));
        }
    }

    public bool IsKeep => _text == SongTools.Keep;

    /// <summary>Some selected song has a change to this field not saved yet.</summary>
    public bool IsChanged => _rows.Any(r => r.Pending.ContainsKey(Field));

    /// <summary>Some selected song has GZJam's own value for it, kept in its library: the dot, as in GZJam's song info.</summary>
    public bool IsLibraryEdit { get; private set; }

    public bool IsEnabled => _rows.Count > 0;

    /// <summary>The songs don't all have the same, saved or changed: there are values to choose from (#606).</summary>
    public bool HasValues { get; private set; }

    /// <summary>
    /// What the songs have, and how many have it, the most first: as saved, so one chosen can be
    /// swapped for another, then what they were given since. Null: none.
    /// </summary>
    public IReadOnlyList<(string? Value, int Songs)> Values()
    {
        var saved = Count(r => r.Saved(Field));
        return [.. saved, .. Count(r => r.Value(Field)).Where(now => saved.All(was => was.Value != now.Value))];

        List<(string? Value, int Songs)> Count(Func<SongRow, string?> of) =>
            _rows.GroupBy(of).Select(g => (g.Key, g.Count())).OrderByDescending(g => g.Item2).ToList();
    }

    /// <summary>Every song has this now.</summary>
    public bool Is(string? value) => _rows.All(r => r.Value(Field) == value);

    /// <summary>Back to each song's own, as saved.</summary>
    public void KeepEach()
    {
        foreach (var row in _rows)
            row.Set(Field, row.Saved(Field));
        ShowText();
        Raise(nameof(Text), nameof(IsKeep), nameof(IsChanged), nameof(Problem));
    }

    public string? Problem => IsKeep ? null : SongTools.Problem(Field, _text);

    /// <summary>Shows these songs' value (selection changed, or a tool changed them).</summary>
    /// <param name="rows">The songs.</param>
    /// <param name="edited">The tags kept in GZJam's library alone, by song.</param>
    public void Show(IReadOnlyList<SongRow> rows, ILookup<string, string>? edited = null)
    {
        _rows = rows;
        IsLibraryEdit = edited is { Count: > 0 } && rows.Any(r => r.InLibrary && edited[r.Path].Any(f => SongFields.Same(f, Field)));
        HasValues = rows.Count > 1 && (rows.Any(r => r.Saved(Field) != rows[0].Saved(Field)) || rows.Any(r => r.Value(Field) != rows[0].Value(Field)));
        ShowText();
        Raise(nameof(Text), nameof(IsKeep), nameof(IsChanged), nameof(Problem), nameof(IsEnabled), nameof(IsLibraryEdit), nameof(HasValues));
    }

    private void ShowText() => _text = SongTools.Common(_rows, Field);

    public static IReadOnlyList<TagField> All() =>
        SongRow.Fields.Select(f => new TagField(f, SongFields.Describe(f))).ToList();

    private void Raise(params string[] names)
    {
        foreach (string name in names)
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
