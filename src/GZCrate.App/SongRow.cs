using System.ComponentModel;
using GZJam.Library;
using GZJam.UI;

namespace GZCrate.App;

/// <summary>
/// One song in GZCrate's table: its tags as the library has them, with any changes not saved yet
/// over them (shown in the changed color until Save writes them into the file). In Files (#547) it
/// may be a song GZJam doesn't have: then its tags are the file's, and only the file changes.
/// </summary>
internal sealed class SongRow(Track track, bool inLibrary = true) : INotifyPropertyChanged
{
    /// <summary>The tags GZCrate edits, in the order the tag panel and the table show them.</summary>
    public static IReadOnlyList<string> Fields { get; } =
    [
        SongFields.Title, SongFields.Artist, SongFields.Album, SongFields.AlbumArtist,
        SongFields.Year, SongFields.Track, SongFields.Genre, SongFields.Comment,
    ];

    private readonly Dictionary<string, string?> _pending = new(StringComparer.Ordinal);

    private bool _inLibrary = inLibrary;
    private bool _waits;

    public Track Track { get; private set; } = track;

    /// <summary>GZJam's library has the song, and follows its file.</summary>
    public bool InLibrary
    {
        get => _inLibrary;
        set
        {
            if (_inLibrary == value)
                return;
            _inLibrary = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(InLibrary)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Mark)));
        }
    }

    /// <summary>On an album by many artists (<see cref="Collections.Tell"/>): with no album artist, names from its tags say Various Artists.</summary>
    public bool InCollection { get; set; }

    /// <summary>Its changes wait for GZJam to close (#549).</summary>
    public bool Waits
    {
        get => _waits;
        set
        {
            if (_waits == value)
                return;
            _waits = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Waits)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(WaitsText)));
        }
    }

    /// <summary>It's the song in the player (#593).</summary>
    public bool IsHeard
    {
        get;
        set
        {
            if (field == value)
                return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsHeard)));
        }
    }

    public string WaitsText => Waits ? "Waits" : "";

    /// <summary>♪ on a song GZJam's library has.</summary>
    public string Mark => InLibrary ? "♪" : "";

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

    /// <summary>GZJam's own for the song. What the DJ gives it is changed beside the songs (#594), and isn't a tag to save.</summary>
    public Rating Rating => Track.Rating;
    public Energy Energy => Track.Energy;
    public IReadOnlyList<string> Labels => Track.Labels;
    public string LabelsSort => string.Join(", ", Track.Labels);
    public string Played => When.Ago(Track.LastPlayedUtc);
    public DateTime? PlayedSort => Track.LastPlayedUtc;

    /// <summary>When its file arrived on the drive, as GZJam's Files says it: read only while its column is shown.</summary>
    public DateTime? AddedUtc
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Added)));
        }
    }

    public string Added => When.Added(AddedUtc);

    /// <summary>Where it is in the playlist that's open (#596), from 1; the first place of a song that's in it twice.</summary>
    public int? Place { get; private set; }

    /// <summary>"3", or "3, 9" for a song that's in the playlist twice.</summary>
    public string Places { get; private set; } = "";

    public void SetPlaces(IReadOnlyList<int>? places)
    {
        (Place, Places) = (places is [var first, ..] ? first : null, string.Join(", ", places ?? []));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Places)));
    }

    /// <summary>Its heart, energy, labels, BPM or versions are others now (#594, #597): its changes not saved stay.</summary>
    public void MarksChanged()
    {
        foreach (string property in new[] { nameof(Rating), nameof(Energy), nameof(Labels), nameof(Bpm), nameof(Versions) })
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }

    /// <summary>How many versions of it the library has (#597); nothing for a song with only one.</summary>
    public string Versions => InLibrary && Track.VersionCount > 1 ? Track.VersionCount.ToString("N0") : "";

    /// <summary>Sorts the songs with versions first, each song's together.</summary>
    public string VersionsSort => Versions.Length > 0 ? "0" + Track.VersionKey : "1";

    public string? Bpm => Track.Bpm?.ToString("0");
    public string? Time => Track.Duration <= TimeSpan.Zero ? null : Track.Duration.ToString(Track.Duration.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");

    // Numbers sort as numbers: 2 before 10.
    public int? TrackSort => SongFields.ParseWhole(TrackNumber);
    public int? YearSort => SongFields.ParseWhole(Year);
    public double? BpmSort => Track.Bpm;
    public TimeSpan TimeSort => Track.Duration;

    /// <summary>Changed and not saved yet: its tags, its cover or both.</summary>
    public bool IsChanged => _pending.Count > 0 || Cover is not null;

    /// <summary>Its new cover, not saved yet (#568); null: it keeps the one it has.</summary>
    public NewCover? Cover { get; private set; }

    /// <summary>Gives the song a new cover for Save to put into its file, or takes that back (null).</summary>
    public void SetCover(NewCover? cover)
    {
        if (Cover == cover)
            return;
        Cover = cover;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Cover)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChanged)));
    }

    /// <summary>The changes not saved yet: field and new value (null takes the tag off).</summary>
    public IReadOnlyDictionary<string, string?> Pending => _pending;

    /// <summary>The fields changed, as "Album|Genre": the table colors those alone.</summary>
    public string ChangedFields => string.Join('|', _pending.Keys);

    /// <summary>A field as it'll be: the change if there is one, else the library's.</summary>
    public string? Value(string field) =>
        _pending.TryGetValue(field, out var value) ? value : Saved(field);

    /// <summary>A field as it's saved, whatever was changed since.</summary>
    public string? Saved(string field) => Normal(SongFields.ValueOf(Track, field));

    /// <summary>Changes a field; back to what the library has, it's no longer a change.</summary>
    public void Set(string field, string? value)
    {
        value = Normal(value);
        if (value == Saved(field))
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
        var copy = new SongRow(Track, InLibrary) { InCollection = InCollection };
        foreach (var (field, value) in _pending)
            copy._pending[field] = value;
        return copy;
    }

    /// <summary>
    /// Forgets every change (Revert), or takes the song as the library has it now (after Save or
    /// Undo). With <paramref name="keepCover"/>, a new cover that wasn't saved still waits.
    /// </summary>
    public void Reset(Track? now = null, bool keepCover = false)
    {
        _pending.Clear();
        if (!keepCover)
            Cover = null;
        if (now is not null)
            Track = now;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    /// <summary>Its file is somewhere else now (#564): the same song, with its changes not saved.</summary>
    public void MovedTo(Track now, bool inLibrary)
    {
        Track = now;
        InLibrary = inLibrary;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    /// <summary>The song as the library has it now, before the table shows it; a row with changes keeps what they were made to.</summary>
    public void Take(Track now)
    {
        if (IsChanged)
            return;
        bool written = now.FileSize != Track.FileSize || now.ModifiedUtc != Track.ModifiedUtc;
        Track = now;
        if (written)
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));   // it may be on screen as it was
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
