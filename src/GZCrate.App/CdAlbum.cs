using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>A song on the CD as GZCrate shows it before ripping (#41): its tags, to look over and change, and whether to rip it.</summary>
internal sealed class CdSong(CdTrack track) : INotifyPropertyChanged
{
    private string _title = "", _artist = "", _year = "", _willBe = "", _state = "";
    private bool _rip = true, _isProblem;

    public CdTrack Track { get; private set; } = track;
    public int Number => Track.Number;

    /// <summary>Its number in the table: none for a piece of a recording left out.</summary>
    public string NumberText => Number > 0 ? Number.ToString(CultureInfo.InvariantCulture) : "";

    public string Length => Track.Length.ToString(Track.Length.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);

    public bool Rip { get => _rip; set => Set(ref _rip, value); }
    public string Title { get => _title; set => Set(ref _title, value ?? ""); }
    public string Artist { get => _artist; set => Set(ref _artist, value ?? ""); }

    public string Year
    {
        get => _year;
        set
        {
            if (_year == (value ?? ""))
                return;
            YearTyped = true;
            Set(ref _year, value ?? "");
        }
    }

    /// <summary>The DJ typed this song's year: the album's no longer changes it.</summary>
    public bool YearTyped { get; private set; }

    /// <summary>When its recording first came out, where MusicBrainz knows.</summary>
    public int? OwnYear { get; private set; }

    /// <summary>Where its file goes, under the folder chosen, or why it can't.</summary>
    public string WillBe { get => _willBe; set => Set(ref _willBe, value); }

    /// <summary>How its ripping goes: "42%", "Done", "0.4 seconds couldn't be read…".</summary>
    public string State { get => _state; set => Set(ref _state, value); }

    /// <summary>What <see cref="WillBe"/> or <see cref="State"/> says needs a look.</summary>
    public bool IsProblem { get => _isProblem; set => Set(ref _isProblem, value); }

    /// <summary>Its names from a look-up or the disc: the year the album's until set.</summary>
    public void Take(string title, string artist, int? ownYear)
    {
        Title = title;
        Artist = artist;
        OwnYear = ownYear;
        YearTyped = false;
    }

    /// <summary>A recording's song (#523), after a split was moved: its place, length and number, its names as they were.</summary>
    public void Take(CdTrack track)
    {
        if (Track == track)
            return;
        Track = track;
        foreach (string name in (string[])[nameof(Number), nameof(NumberText), nameof(Length)])
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public void SetYear(string year) => Set(ref _year, year, nameof(Year));

    private void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// The CD in a drive (#41), as the album it'll be: its names from MusicBrainz, else from the disc
/// itself (CD-Text), else typed in. Kept while the disc is in, so looking at another album and
/// coming back loses nothing. A recording (#523) is one too, with songs that change as it's split.
/// </summary>
internal sealed class CdAlbum : INotifyPropertyChanged
{
    private string _name = "", _artist = "", _year = "", _genre = "";
    private bool _songYears = true, _taking;
    private byte[]? _cover;

    private readonly ObservableCollection<CdSong> _songs;

    public CdAlbum(ICdDrive drive, CdContents contents)
    {
        Drive = drive;
        Contents = contents;
        _songs = new(contents.Songs.Select(NewSong));
        if (contents.Text is { } text)
            Take(text);
    }

    public ICdDrive Drive { get; }
    public CdContents Contents { get; private set; }
    public IReadOnlyList<CdSong> Songs => _songs;

    /// <summary>It's a recording, not a CD: nothing to look up by, and its songs can change.</summary>
    public bool IsRecording => Drive is RecordingDrive;

    /// <summary>What every song's comment says: a recording's, what it was recorded from.</summary>
    public string? Note { get; init; }

    private CdSong NewSong(CdTrack track)
    {
        var song = new CdSong(track);
        song.PropertyChanged += (_, e) =>
        {
            if (!_songs.Contains(song))
                return;   // joined to another since
            if (e.PropertyName is nameof(CdSong.Title) or nameof(CdSong.Artist) or nameof(CdSong.Year))
                Changed(null);
            else if (e.PropertyName is nameof(CdSong.Rip))
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CdSong.Rip)));
        };
        return song;
    }

    /// <summary>
    /// A recording's songs after its splits changed: one more at <paramref name="added"/>, the one
    /// at <paramref name="removed"/> joined to the one before it, the same ones moved, or more or
    /// fewer at the end. The names stay.
    /// </summary>
    public void TakeSongs(CdContents contents, int? added = null, int? removed = null)
    {
        Contents = contents;
        if (removed is { } gone)
            _songs.RemoveAt(gone);
        if (added is { } place)
        {
            var song = NewSong(contents.Tracks[place]);
            song.SetYear(Year.Trim());
            _songs.Insert(place, song);
        }
        while (_songs.Count > contents.Tracks.Count)
            _songs.RemoveAt(_songs.Count - 1);
        while (_songs.Count < contents.Tracks.Count)
        {
            var song = NewSong(contents.Tracks[_songs.Count]);
            song.SetYear(Year.Trim());
            _songs.Add(song);
        }
        for (int i = 0; i < _songs.Count; i++)
            _songs[i].Take(contents.Tracks[i]);
        Tell(null);
        Tell(nameof(Contents));
    }

    public string Name { get => _name; set => Set(ref _name, value); }
    public string Artist { get => _artist; set => Set(ref _artist, value); }
    public string Genre { get => _genre; set => Set(ref _genre, value); }

    public string Year
    {
        get => _year;
        set
        {
            if (_year == (value ?? ""))
                return;
            _year = value ?? "";
            bool taking = _taking;
            _taking = true;   // the songs' years follow: one change, not one for each
            ShowYears();
            _taking = taking;
            Changed(nameof(Year));
        }
    }

    /// <summary>Each song's own year where it came out before the album.</summary>
    public bool SongYears
    {
        get => _songYears;
        set
        {
            _songYears = value;
            bool typed = Typed;
            ShowYears();
            Typed = typed;
        }
    }

    public byte[]? Cover
    {
        get => _cover;
        set
        {
            _cover = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Cover)));
        }
    }

    /// <summary>The releases it may be, from MusicBrainz; null until looked up.</summary>
    public IReadOnlyList<DiscMatch>? Matches { get; set; }

    /// <summary>The release its names are from, for its cover.</summary>
    public DiscMatch? Match { get; private set; }

    /// <summary>The DJ changed a name since they were last filled in: a look-up doesn't put its own over them unasked.</summary>
    public bool Typed { get; private set; }

    /// <summary>Its line in the list: "Songs I Like", or the drive's name until it has one.</summary>
    public string ListName => Name.Trim().Length > 0 ? Name.Trim() : Drive.Name;

    public string ListSummary => $"{(Name.Trim().Length > 0 ? Drive.Name + " · " : "")}{(Songs.Count == 1 ? "1 song" : $"{Songs.Count} songs")} · {Math.Max(1, (int)Math.Round(Contents.Length.TotalMinutes))} min";

    /// <summary>Takes a release's names: its disc's songs by their number. A set of several discs says which this is, so each has a folder of its own.</summary>
    public void Take(DiscMatch match)
    {
        _taking = true;
        Match = match;
        Name = match.Discs > 1 ? $"{match.Release.Title} (Disc {match.Disc})" : match.Release.Title;
        Artist = match.Release.Artist;
        for (int i = 0; i < Songs.Count; i++)
        {
            var song = Songs[i];
            var track = match.Tracks.FirstOrDefault(t => t.Number == song.Number);
            song.Take(track?.Title ?? "", track?.Artist ?? "", track?.Year);
        }
        _year = match.Release.Year?.ToString(CultureInfo.InvariantCulture) ?? "";
        ShowYears();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Year)));
        _taking = false;
        Typed = false;
        Tell(null);
    }

    private void Take(CdText text)
    {
        _taking = true;
        Name = text.Album ?? "";
        Artist = text.Artist ?? "";
        foreach (var song in Songs)
            song.Take(text.Titles.GetValueOrDefault(song.Number, ""), text.Artists.GetValueOrDefault(song.Number, text.Artist ?? ""), null);
        _taking = false;
    }

    private void ShowYears()
    {
        int? year = SongFields.ParseWhole(Year);
        foreach (var song in Songs.Where(s => !s.YearTyped))
            song.SetYear(SongYears && song.OwnYear is { } own && (year is null || own < year) ? own.ToString(CultureInfo.InvariantCulture) : Year.Trim());
    }

    /// <summary>The tags a song's file gets.</summary>
    public IReadOnlyDictionary<string, string?> TagsOf(CdSong song)
    {
        string? Or(string value) => value.Trim() is { Length: > 0 } v ? v : null;
        return new Dictionary<string, string?>
        {
            [SongFields.Title] = Or(song.Title),
            [SongFields.Artist] = Or(song.Artist) ?? Or(Artist),
            [SongFields.Album] = Or(Name),
            [SongFields.AlbumArtist] = Or(Artist),
            [SongFields.Year] = Or(song.Year),
            [SongFields.Track] = song.Number.ToString(CultureInfo.InvariantCulture),
            [SongFields.Genre] = Or(Genre),
            [SongFields.Comment] = Note,
        }.Where(t => t.Value is not null).ToDictionary();
    }

    private void Set(ref string field, string? value, [CallerMemberName] string name = "")
    {
        if (field == (value ?? ""))
            return;
        field = value ?? "";
        Changed(name);
    }

    private void Changed(string? name)
    {
        if (!_taking)
            Typed = true;
        Tell(name);
    }

    /// <summary>Null: anything may have changed.</summary>
    private void Tell(string? name)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        if (name is not null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ListName)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ListSummary)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
