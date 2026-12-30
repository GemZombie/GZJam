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
    private bool _showing;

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
            if (!_showing && value != SongTools.Keep && SongTools.Problem(Field, value) is null)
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

    public bool IsEnabled => _rows.Count > 0;

    public string? Problem => IsKeep ? null : SongTools.Problem(Field, _text);

    /// <summary>Shows these songs' value (selection changed, or a tool changed them).</summary>
    public void Show(IReadOnlyList<SongRow> rows)
    {
        _rows = rows;
        _showing = true;
        try
        {
            _text = SongTools.Common(rows, Field);
        }
        finally
        {
            _showing = false;
        }
        Raise(nameof(Text), nameof(IsKeep), nameof(IsChanged), nameof(Problem), nameof(IsEnabled));
    }

    public static IReadOnlyList<TagField> All() =>
        SongRow.Fields.Select(f => new TagField(f, SongFields.Describe(f))).ToList();

    private void Raise(params string[] names)
    {
        foreach (string name in names)
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
