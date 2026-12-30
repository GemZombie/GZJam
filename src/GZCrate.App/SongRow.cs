using System.ComponentModel;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// One song in GZCrate's table: its tags as the library has them, with any changes not saved yet
/// over them (shown in the changed color until Save writes them into the file).
/// </summary>
internal sealed class SongRow(Track track) : INotifyPropertyChanged
{
    /// <summary>The tags GZCrate edits, in the order the tag panel and the table show them.</summary>
    public static IReadOnlyList<string> Fields { get; } =
    [
        SongFields.Title, SongFields.Artist, SongFields.Album, SongFields.AlbumArtist,
        SongFields.Year, SongFields.Track, SongFields.Genre, SongFields.Comment,
    ];

    private readonly Dictionary<string, string?> _pending = new(StringComparer.Ordinal);

    public Track Track { get; private set; } = track;

    public string Path => Track.Path;
    public string FileName => Track.FileName;
    public string Folder => System.IO.Path.GetDirectoryName(Track.Path) ?? "";

    public string? Title => Value(SongFields.Title);
    public string? Artist => Value(SongFields.Artist);
    public string? Album => Value(SongFields.Album);
    public string? AlbumArtist => Value(SongFields.AlbumArtist);
    public string? Year => Value(SongFields.Year);
    public string? TrackNumber => Value(SongFields.Track);
    public string? Genre => Value(SongFields.Genre);
    public string? Comment => Value(SongFields.Comment);

    /// <summary>Changed and not saved yet.</summary>
    public bool IsChanged => _pending.Count > 0;

    /// <summary>The changes not saved yet: field and new value (null takes the tag off).</summary>
    public IReadOnlyDictionary<string, string?> Pending => _pending;

    /// <summary>The fields changed, as "Album|Genre": the table colors those alone.</summary>
    public string ChangedFields => string.Join('|', _pending.Keys);

    /// <summary>A field as it'll be: the change if there is one, else the library's.</summary>
    public string? Value(string field) =>
        _pending.TryGetValue(field, out var value) ? value : Normal(SongFields.ValueOf(Track, field));

    /// <summary>Changes a field; back to what the library has, it's no longer a change.</summary>
    public void Set(string field, string? value)
    {
        value = Normal(value);
        if (value == Normal(SongFields.ValueOf(Track, field)))
        {
            if (!_pending.Remove(field))
                return;
        }
        else if (_pending.TryGetValue(field, out var was) && was == value)
            return;
        else
            _pending[field] = value;
        Changed(field);
    }

    /// <summary>A copy with the same changes, to try a recipe's steps on without changing this row.</summary>
    public SongRow Copy()
    {
        var copy = new SongRow(Track);
        foreach (var (field, value) in _pending)
            copy._pending[field] = value;
        return copy;
    }

    /// <summary>Forgets every change (Revert), or takes the song as the library has it now (after Save or Undo).</summary>
    public void Reset(Track? now = null)
    {
        _pending.Clear();
        if (now is not null)
            Track = now;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    private void Changed(string field)
    {
        string name = field switch
        {
            SongFields.Title => nameof(Title),
            SongFields.Artist => nameof(Artist),
            SongFields.Album => nameof(Album),
            SongFields.AlbumArtist => nameof(AlbumArtist),
            SongFields.Year => nameof(Year),
            SongFields.Track => nameof(TrackNumber),
            SongFields.Genre => nameof(Genre),
            _ => nameof(Comment),
        };
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChanged)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ChangedFields)));
    }

    private static string? Normal(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public event PropertyChangedEventHandler? PropertyChanged;
}
