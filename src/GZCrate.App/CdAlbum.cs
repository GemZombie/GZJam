using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>How a recording's songs were matched to the album's (#563).</summary>
internal enum SongMatch
{
    /// <summary>The first is the album's first, and so on.</summary>
    InOrder,
    ByTitle,
    ByLength,

    /// <summary>One song, and nothing says which it is: the DJ picks it.</summary>
    Unknown,

    /// <summary>The DJ picked one.</summary>
    Picked,
}

/// <summary>A song on the CD as GZCrate shows it before ripping (#41): its tags, to look over and change, and whether to rip it.</summary>
internal sealed class CdSong(CdTrack track) : INotifyPropertyChanged
{
    private string _title = "", _artist = "", _year = "", _willBe = "", _state = "";
    private bool _rip = true, _isProblem, _canPick;
    private string? _number;

    public CdTrack Track { get; private set; } = track;
    public int Number => Track.Number;

    /// <summary>It's from a recording: its number on the album can be another than its place in the recording (#563).</summary>
    public bool IsRecorded { get; init; }

    /// <summary>
    /// Its track number, in the table and its file's tags. A recorded song's is the album's once
    /// that's known, or as typed; until then its place among the songs saved (none when left out).
    /// </summary>
    public string NumberText
    {
        get => _number ?? (Number > 0 ? Number.ToString(CultureInfo.InvariantCulture) : "");
        set
        {
            if (!IsRecorded || NumberText == (value ?? ""))
                return;
            _number = value ?? "";
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NumberText)));
            NumberTyped?.Invoke(this);
        }
    }

    /// <summary>The DJ typed its number.</summary>
    public event Action<CdSong>? NumberTyped;

    /// <summary>The album's song a recorded one is; null: not known.</summary>
    public ReleaseTrack? OnAlbum { get; private set; }

    /// <summary>The DJ said which song it is: the ones before it don't change that.</summary>
    public bool IsPicked { get; set; }

    /// <summary>There's an album's list to pick it from.</summary>
    public bool CanPick { get => _canPick; set => Set(ref _canPick, value); }

    /// <summary>The album is known, but not which of its songs this is.</summary>
    public bool IsUnknown => CanPick && OnAlbum is null && Title.Trim().Length == 0;

    /// <summary>Its title is the DJ's own, not the album's.</summary>
    public bool IsTitled => Title.Trim().Length > 0 && Title != OnAlbum?.Title;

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

    /// <summary>A recorded song's names and number from the album's (#563); null: none of them, so no number either.</summary>
    public void Take(ReleaseTrack? track)
    {
        OnAlbum = track;
        Take(track?.Title ?? "", track?.Artist ?? "", track?.Year);
        string number = track?.Number.ToString(CultureInfo.InvariantCulture) ?? "";
        if (_number == number)
            return;
        _number = number;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NumberText)));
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
        var song = new CdSong(track) { IsRecorded = IsRecording, CanPick = IsRecording && Match is not null };
        song.NumberTyped += OnNumberTyped;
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
    /// fewer at the end. The names stay; more at the end (the other side) go on along the album,
    /// when it's known.
    /// </summary>
    public void TakeSongs(CdContents contents, int? added = null, int? removed = null)
    {
        Contents = contents;
        if (removed is { } gone)
            _songs.RemoveAt(gone);
        if (added is { } place)
        {
            var song = NewSong(contents.Tracks[place]);
            if (song.CanPick)
                song.Take((ReleaseTrack?)null);   // its place in the recording isn't its number on the album
            song.SetYear(Year.Trim());
            _songs.Insert(place, song);
        }
        int before = _songs.Count;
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
        if (_songs.Count > before && IsRecording && Match is not null)
        {
            bool taking = _taking;
            _taking = true;
            Follow(before, _songs.Take(before).LastOrDefault(s => s.Number > 0)?.OnAlbum);
            ShowYears();
            _taking = taking;
        }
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

    /// <summary>How the recording's songs were matched to <see cref="Match"/>'s.</summary>
    public SongMatch Matched { get; private set; }

    /// <summary>Takes a release's names: a CD's songs by their number, a recording's as <see cref="Guess"/> has them. A set of several discs says which this is, so each has a folder of its own.</summary>
    public void Take(DiscMatch match)
    {
        _taking = true;
        var guess = IsRecording ? Guess(match) : default;
        Match = match;
        Name = match.Discs > 1 ? $"{match.Release.Title} (Disc {match.Disc})" : match.Release.Title;
        Artist = match.Release.Artist;
        for (int i = 0; i < Songs.Count; i++)
        {
            var song = Songs[i];
            if (IsRecording)
            {
                song.Take(guess.Tracks.GetValueOrDefault(song));
                song.IsPicked = guess.How == SongMatch.ByTitle && song.OnAlbum is not null;
                song.CanPick = true;
                continue;
            }
            var track = match.Tracks.FirstOrDefault(t => t.Number == song.Number);
            song.Take(track?.Title ?? "", track?.Artist ?? "", track?.Year);
        }
        Matched = guess.How;
        _year = match.Release.Year?.ToString(CultureInfo.InvariantCulture) ?? "";
        ShowYears();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Year)));
        _taking = false;
        Typed = false;
        Tell(null);
    }

    /// <summary>
    /// Which of a release's songs a recording's are (#563): by the titles the DJ typed; else in
    /// order from the first when there are as many, or from where their lengths fit best when
    /// that's plain (side B, or one song). One song that fits nowhere plainly is left for the DJ to
    /// pick, never taken for the first. <c>Off</c>: how many seconds a song the lengths differ.
    /// </summary>
    internal (SongMatch How, IReadOnlyDictionary<CdSong, ReleaseTrack> Tracks, double Off) Guess(DiscMatch match)
    {
        var songs = Songs.Where(s => s.Number > 0).ToList();
        var tracks = match.Tracks;
        var found = new Dictionary<CdSong, ReleaseTrack>();

        foreach (var song in songs.Where(s => s.IsTitled || s.IsPicked))
        {
            string title = SongTools.TitleKey(song.Title);
            if (title.Length > 0 && tracks.FirstOrDefault(t => SongTools.TitleKey(t.Title) == title && !found.ContainsValue(t)) is { } track)
                found[song] = track;
        }
        if (found.Count > 0)
        {
            // The ones between go on from them.
            for (int i = 1; i < songs.Count; i++)
                Beside(i, i - 1, 1);
            for (int i = songs.Count - 2; i >= 0; i--)
                Beside(i, i + 1, -1);
            return (SongMatch.ByTitle, found, 0);
        }

        double off = 0;
        int from = 0;
        var how = SongMatch.InOrder;
        if (songs.Count > 0 && songs.Count < tracks.Count)
        {
            var places = tracks.All(t => t.Length is not null)
                ? Enumerable.Range(0, tracks.Count - songs.Count + 1)
                    .Select(p => (From: p, Offs: songs.Select((s, i) => Math.Abs((s.Track.Length - tracks[p + i].Length!.Value).TotalSeconds)).ToList()))
                    .Select(p => (p.From, Off: p.Offs.Average(), Most: p.Offs.Max()))
                    .OrderBy(p => p.Off).ToList()
                : [];
            if (places is [{ Off: <= 5, Most: <= 10 } best, var next, ..] && next.Off - best.Off >= 4)
                (how, from, off) = (SongMatch.ByLength, best.From, best.Off);
            else if (songs.Count == 1)
                return (SongMatch.Unknown, found, 0);
        }
        for (int i = 0; i < songs.Count && from + i < tracks.Count; i++)
            found[songs[i]] = tracks[from + i];
        return (how, found, off);

        void Beside(int song, int other, int step)
        {
            if (!found.ContainsKey(songs[song]) && found.TryGetValue(songs[other], out var track)
                && tracks.ElementAtOrDefault(IndexOf(tracks, track) + step) is { } beside && !found.ContainsValue(beside))
                found[songs[song]] = beside;
        }
    }

    private static int IndexOf(IReadOnlyList<ReleaseTrack> tracks, ReleaseTrack track) => tracks.TakeWhile(t => t != track).Count();

    /// <summary>The DJ says which of the album's songs a recorded one is: the ones after it follow on (#563).</summary>
    public void Pick(CdSong song, ReleaseTrack track)
    {
        _taking = true;
        song.Take(track);
        song.IsPicked = true;
        Follow(_songs.IndexOf(song) + 1, track);
        Matched = SongMatch.Picked;
        ShowYears();
        _taking = false;
        Typed = true;
        Tell(null);
    }

    /// <summary>The songs from this row go on along the album after <paramref name="last"/>, as far as one the DJ picked or typed the title of.</summary>
    private void Follow(int from, ReleaseTrack? last)
    {
        if (Match is not { } match)
            return;
        int at = last is null ? match.Tracks.Count : IndexOf(match.Tracks, last);
        foreach (var song in _songs.Skip(from).Where(s => s.Number > 0))
        {
            if (song.IsPicked || song.IsTitled)
                return;
            song.Take(match.Tracks.ElementAtOrDefault(++at));
        }
    }

    /// <summary>A number typed: the names are that song's, unless the DJ typed a title.</summary>
    private void OnNumberTyped(CdSong song)
    {
        if (!song.IsTitled && Match?.Tracks.FirstOrDefault(t => t.Number == SongFields.ParseWhole(song.NumberText)) is { } track)
            Pick(song, track);
        else
            Changed(null);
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
            [SongFields.Track] = Or(song.NumberText),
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
