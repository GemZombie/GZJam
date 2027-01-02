using System.Text.Json;
using System.Text.Json.Serialization;
using GZJam.Audio;

namespace GZJam.App;

/// <summary>What happens when a track is loaded onto the deck the room hears (ON AIR).</summary>
public enum PlayingDeckLoad
{
    /// <summary>Refuse; the deck must be paused, or crossfaded out of the room, first. The safe default.</summary>
    Block,
    /// <summary>Ask for confirmation.</summary>
    Ask,
    /// <summary>Load anyway.</summary>
    Allow,
}

/// <summary>How the play and FADE OUT keys stop a deck the room is hearing.</summary>
public enum OnAirPause
{
    /// <summary>A tap pauses or fades, like any other deck.</summary>
    Tap,
    /// <summary>
    /// Tap twice (or press and hold), so a stray touch can't stop the music. Works with trackpad
    /// tap-to-click, where holding is awkward. The default since 0.9.1: the first tap says "Tap
    /// again to pause" (or "to fade out") and lights the key red, so nobody is left wondering why
    /// the music didn't stop (what made hold-to-pause a poor default, 2026-10-20).
    /// </summary>
    TapTwice,
}

/// <summary>How long songs downloaded from a server stay on the computer by themselves (#286).</summary>
public enum KeepDownloads
{
    /// <summary>Until the DJ removes them: nothing disappears unless asked. The default.</summary>
    UntilRemoved,
    /// <summary>For 4 weeks after they were last played (or came, if never played).</summary>
    FourWeeks,
    /// <summary>Songs downloaded on the spot go the next time GZJam starts.</summary>
    NightOnly,
}

/// <summary>GZJam's colors (#616): dark, light (day mode) or as the computer is set.</summary>
public enum Appearance
{
    /// <summary>Dark, for dim rooms. The default, as GZJam has always been.</summary>
    Dark,
    /// <summary>Dark text on a light background: day mode, for daylight and bright rooms.</summary>
    Light,
    /// <summary>Light or dark as the computer is, changing with it.</summary>
    FollowComputer,
}

/// <summary>What a deck's big readout shows; tapping it cycles through these.</summary>
public enum DeckReadout
{
    Remaining,
    Elapsed,
    Bpm,
}

/// <summary>Everything GZJam remembers between sessions. Saved as JSON; unknown or bad files fall back to defaults.</summary>
public sealed class AppSettings
{
    public WindowPlacement? Window { get; set; }

    /// <summary>The folder selected in the library tree, as root path + relative folder.</summary>
    public string? SelectedRootPath { get; set; }
    public string? SelectedFolder { get; set; }

    /// <summary>The playlist open in the song list, if one was (instead of a folder).</summary>
    public long? OpenPlaylist { get; set; }

    /// <summary>The library's source shown last (#318): "MyMusic" or "Servers"; null for the first time.</summary>
    public string? LibrarySource { get; set; }

    /// <summary>Speakers. Matched by name and driver ID, since device numbers change between sessions.</summary>
    public AudioDevicePreference? MainDevice { get; set; }

    /// <summary>Headphones.</summary>
    public AudioDevicePreference? CueDevice { get; set; }

    /// <summary>
    /// A monitor speaker at the DJ table: what the room hears, at its own volume. None by default.
    /// Like the headphones, it never falls back to another output.
    /// </summary>
    public AudioDevicePreference? BoothDevice { get; set; }

    /// <summary>
    /// A microphone or line input for announcements (#121), for a laptop plugged straight into a
    /// PA. None by default. Whether it's on isn't kept: it's off when GZJam starts.
    /// </summary>
    public AudioDevicePreference? MicrophoneDevice { get; set; }

    /// <summary>The microphone's level, 0-100; 50 is as it comes in.</summary>
    public double MicrophoneLevel { get; set; } = 50;

    /// <summary>How much the music dips while the microphone is on, in dB.</summary>
    public int MicrophoneDip { get; set; } = GZJam.Audio.Microphone.DefaultDip;

    /// <summary>
    /// Speakers, booth and headphones play mono, so the whole floor hears instruments recorded on
    /// one side, and the DJ hears what the room hears, with either ear. On by default.
    /// </summary>
    public bool Mono { get; set; } = true;

    /// <summary>
    /// Windows: the speakers' sound card is GZJam's alone while it's open, so no other program's
    /// sound (a notification, a browser) can reach the room. Only for an output chosen by name,
    /// not "Default"; the headphones stay shared. Off for new installs since 0.9.8 (#209): on a
    /// DJ's everyday computer it stopped their other music software (an editor, a player), with
    /// nothing there to say why. Settings files already hold a choice, which stays. For a laptop
    /// kept for gigs, the guide recommends it.
    /// </summary>
    public bool ExclusiveSpeakers { get; set; }

    /// <summary>
    /// Protection against crackles (#347): how much sound every output holds ready. Higher rides
    /// out a computer that's busy for a moment; play and the crossfader are heard a little later.
    /// </summary>
    public SoundBuffer SoundBuffer { get; set; } = SoundBuffer.Normal;

    /// <summary>
    /// Before 1.7 it was a switch, "extra protection against crackles": on is High now, and off
    /// the new default, Normal. Read once by <see cref="Migrate"/>, then not saved again.
    /// </summary>
    [JsonInclude, JsonPropertyName("ExtraBuffering"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal bool? ExtraBufferingBefore17 { get; set; }

    /// <summary>
    /// How many decks are on screen: 1 (the song the room hears, with what's next atop the queue: two
    /// players underneath, #462), 2, or 4 (half height, 1 and 3 on the left of the mixer, 2 and 4
    /// on the right).
    /// </summary>
    public int DeckCount { get; set; } = 2;

    /// <summary>
    /// Finger-sized keys, rows, menus and crossfader, for a touchscreen. Off by default; touch
    /// gestures (dragging, long-press for the menu) work either way.
    /// </summary>
    public bool TouchMode { get; set; }

    /// <summary>Dark, light or as the computer is (#616). Dark by default, so nights look as they always have.</summary>
    public Appearance Appearance { get; set; } = Appearance.Dark;

    /// <summary>
    /// The now-playing screen (#464): what the room hears, large, full screen on a second monitor
    /// (the one GZJam's window isn't on) whenever one's plugged in. Off by default.
    /// </summary>
    public bool NowPlayingScreen { get; set; }

    /// <summary>The now-playing screen shows what's next too. Off by default: it can spoil a surprise.</summary>
    public bool NowPlayingShowsNext { get; set; }

    /// <summary>
    /// Sharing the night with another DJ on their own laptop (#482): a few seconds after GZJam's
    /// music stops, the now-playing screen shows only GZJam's logo, not the last song, till
    /// GZJam plays to the room again. Off by default: alone, it says LAST PLAYED.
    /// </summary>
    public bool NowPlayingStepsBack { get; set; }

    /// <summary>
    /// Smaller decks, so the library and queue show more songs (a laptop's screen). Switched from
    /// the top bar, with Ctrl/Cmd+D, or the grip under the decks; DJs flip it back and forth.
    /// </summary>
    public bool CompactDecks { get; set; }

    /// <summary>
    /// The decks and mixer hidden, with one line under the top bar for what the room hears and
    /// what's next (#164): one step past <see cref="CompactDecks"/>, which they come back as.
    /// </summary>
    public bool DecksHidden { get; set; }


    /// <summary>The folders of playlists left open in the Playlists panel (#354), by their ids in the library.</summary>
    public List<long> OpenPlaylistFolders { get; set; } = [];

    /// <summary>The servers whose playlists are folded away in the Playlists panel (#355), by their ids.</summary>
    public List<long> FoldedServerPlaylists { get; set; } = [];

    /// <summary>The folders in servers' playlist names left open in the Playlists panel (#355).</summary>
    public List<string> OpenServerPlaylistFolders { get; set; } = [];


    /// <summary>The library and queue panels' widths, as their dividers were last dragged; null: as they start.</summary>
    public double? LibraryPanelWidth { get; set; }
    public double? QueuePanelWidth { get; set; }

    /// <summary>
    /// The library or queue panel folded into a slim strip at its side, opened again by a tap on
    /// the strip: easier by touch than finding a divider at the screen's edge.
    /// </summary>
    public bool LibraryPanelFolded { get; set; }
    public bool QueuePanelFolded { get; set; }

    /// <summary>
    /// The queue given the room in the middle, the song list narrowed beside it (#178): for nights
    /// spent reordering a long queue. The same key swaps back.
    /// </summary>
    public bool QueueWide { get; set; }

    /// <summary>The song list's width while the queue is wide, as last dragged; null: as it starts.</summary>
    public double? WideSongListWidth { get; set; }

    /// <summary>
    /// Turn each track up or down toward the same loudness (measured when it's analyzed), so a
    /// quiet 1938 transfer and a loud remaster play at about the same level. On by default.
    /// </summary>
    public bool MatchLoudness { get; set; } = true;

    /// <summary>
    /// What loudness matching aims at, in LUFS: one of <see cref="LoudnessMatch.Targets"/>. Lower
    /// leaves more headroom, for a venue's mixer or PA that clips easily (#122).
    /// </summary>
    public double LoudnessTarget { get; set; } = LoudnessMatch.TargetLufs;

    /// <summary>
    /// The venues a DJ plays, each with its room EQ for the speakers (#272), and the one loaded
    /// (its name; none: the speakers get the music flat). Not the volume or the outputs: loading a
    /// venue must never make the room louder, or move the music to another output.
    /// </summary>
    public List<Venue> Venues { get; set; } = [];
    public string? Venue { get; set; }

    /// <summary>Who's playing (#458): the name each song goes into History with. Null: nobody's said.</summary>
    public string? Dj { get; set; }

    /// <summary>The venue loaded (<see cref="Venue"/>), if any.</summary>
    [JsonIgnore]
    public Venue? LoadedVenue => Venue is { } name
        ? Venues.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.CurrentCultureIgnoreCase))
        : null;

    /// <summary>
    /// Mono now (#440): the venue loaded's own, if it has one (set in its room EQ panel);
    /// otherwise <see cref="Mono"/>, the default, set in Settings.
    /// </summary>
    [JsonIgnore]
    public bool MonoNow => LoadedVenue?.Mono ?? Mono;

    /// <summary>The loudness target now, as <see cref="MonoNow"/> (#440).</summary>
    [JsonIgnore]
    public double LoudnessTargetNow => LoadedVenue?.LoudnessTarget ?? LoudnessTarget;

    /// <summary>The room EQ panel is rolled down under the decks.</summary>
    public bool RoomEqShown { get; set; }

    /// <summary>Speaker, headphone and booth volume, 0-100.</summary>
    public double MainVolume { get; set; } = 100;
    public double CueVolume { get; set; } = 100;
    public double BoothVolume { get; set; } = 100;

    /// <summary>What the headphones hear: 0 = what's cued, 1 = what the room hears, between = both.</summary>
    public double PhonesMix { get; set; }

    /// <summary>How many seconds of the song the decks' close-up waveforms show.</summary>
    public double CloseUpSeconds { get; set; } = 8;

    public PlayingDeckLoad LoadOntoPlayingDeck { get; set; } = PlayingDeckLoad.Block;
    public OnAirPause OnAirPause { get; set; } = OnAirPause.TapTwice;
    public double FadeOutSeconds { get; set; } = 5;

    /// <summary>How far <c>~bpm:</c> searches reach either side, in percent (the tempo slider's ±8% to start with).</summary>
    public double NearBpmPercent { get; set; } = 8;

    /// <summary>Seconds of silence auto-play leaves between songs.</summary>
    public double GapSeconds { get; set; } = 3;

    /// <summary>
    /// Auto-play fades each song out after this many seconds of it, for practice nights and
    /// classes (#98); 0 = off, songs play to their end.
    /// </summary>
    public double AutoFadeAfterSeconds { get; set; }

    /// <summary>
    /// Library columns the DJ has hidden, by header. Genre starts hidden: the folder tree already
    /// sorts music by genre and style, and a laptop can't fit every column. Art too: an album's
    /// songs all share one picture, so in a long list it doesn't tell them apart. Grouping and
    /// Comment too: only some DJs fill them in (#161).
    /// </summary>
    public List<string> HiddenColumns { get; set; } = ["Genre", "Art", "Grouping", "Comment"];

    /// <summary>
    /// The song list's sort for each list (#376), by <see cref="ViewModels.LibraryViewModel.SortKey"/>:
    /// "MyMusic", "Servers", "Files", or "playlist:12". A list that isn't here is in its own order.
    /// </summary>
    public Dictionary<string, ListSort> ListSorts { get; set; } = [];

    /// <summary>A sort: the column (its sort path, or "tag:" and a tag's key) and its direction.</summary>
    public sealed record ListSort(string Column, bool Descending);

    /// <summary>
    /// What the queue doesn't show of each song, chosen from its menu (#131), by
    /// <see cref="Views.MainWindow.QueueColumns"/> name. Album, genre, year and when it was last
    /// played start hidden: they're for a wide queue (#178).
    /// </summary>
    public List<string> HiddenQueueColumns { get; set; } = ["Album", "Genre", "Year", "Played", "Starts"];

    /// <summary>
    /// The song files' other tags shown as library columns (#119), by <see cref="Library.SongTag.Key"/>,
    /// in the order the DJ chose them. None at first: which tags a library has depends on who tagged it.
    /// </summary>
    public List<string> TagColumns { get; set; } = [];

    /// <summary>
    /// Widths the DJ gave the song list's columns by dragging (#390), by column name, or
    /// <c>tag:</c> and the tag's key for a tag column: pixels ("120"), or a share of the room
    /// left for Title, Artist and Album ("2.66*"). A column not here has its default width.
    /// </summary>
    public Dictionary<string, string> SongColumnWidths { get; set; } = [];

    /// <summary>A song's info also shows the tags only other programs use (#129): MusicBrainz IDs, ReplayGain, the encoder.</summary>
    public bool ShowAllTags { get; set; }

    /// <summary>
    /// Tag edits in a song's info (#129) are written into the song files too, so other players see
    /// them. Off at first: GZJam keeps them in its library only, and the files aren't changed.
    /// </summary>
    public bool WriteTagsToFiles { get; set; }

    /// <summary>
    /// The iTunes or Music library file read as a source (#97): <c>iTunes Library.xml</c>, or the
    /// Music app's shared <c>Library.xml</c>. Null: off.
    /// </summary>
    public string? ITunesLibraryFile { get; set; }

    /// <summary>
    /// Where songs from music servers are downloaded to (#283); null: a folder in the computer's
    /// Music folder (<see cref="ViewModels.ServersViewModel.DefaultDownloadsFolder"/>).
    /// </summary>
    public string? ServerDownloadsFolder { get; set; }

    /// <summary>
    /// Where Keep a copy in my library (#285) puts a server's songs: one of the DJ's music
    /// folders, laid out as the server has it. Null: asked the first time.
    /// </summary>
    public string? ServerKeepFolder { get; set; }

    /// <summary>Whether the DJ's been told, the first time they moved files in Organize, that other apps lose track of them (#325).</summary>
    public bool OrganizeMoveWarned { get; set; }

    /// <summary>Where each side of Organize was, for the next time it opens: its source and folder.</summary>
    public string? OrganizeLeftSource { get; set; }

    public string? OrganizeLeftFolder { get; set; }

    public string? OrganizeRightSource { get; set; }

    public string? OrganizeRightFolder { get; set; }

    /// <summary>The folder last chosen in Add to my music (#324); null: the usual place.</summary>
    public string? AddToMyMusicLastFolder { get; set; }

    /// <summary>Whether songs from Files were last moved into My music, rather than copied (#384).</summary>
    public bool AddToMyMusicMove { get; set; }

    /// <summary>Whether songs last brought their folders into the folder chosen.</summary>
    public bool AddToMyMusicKeepFolders { get; set; }

    /// <summary>The servers being kept whole in the DJ's library, in the background (#285), by their ID.</summary>
    public List<long> ServerKeepWhole { get; set; } = [];

    /// <summary>Of those, the ones paused by the DJ (or by a drive filling up): they wait until resumed.</summary>
    public List<long> ServerKeepWholePaused { get; set; } = [];

    /// <summary>The fastest a whole server comes, in MB a second; null: as fast as the network goes.</summary>
    public double? ServerKeepSpeedMBps { get; set; }

    /// <summary>Keeping a whole server goes on while the room hears music; off at first: it waits for a quiet moment.</summary>
    public bool ServerKeepWhilePlaying { get; set; }

    /// <summary>Room the songs downloaded from servers may take, in GB; null: as much as the disk has (leaving some free).</summary>
    public double? ServerDownloadsLimitGb { get; set; }

    /// <summary>
    /// Songs downloaded from servers that no list kept on the computer needs go by themselves
    /// (#286): never, 4 weeks after they were last played, or the night after.
    /// </summary>
    public KeepDownloads ServerKeepDownloads { get; set; } = KeepDownloads.UntilRemoved;

    /// <summary>The servers the DJ's hearts aren't sent to (#286), by ID: by default, a ♥ stars the song there.</summary>
    public List<long> ServerHeartsNotSent { get; set; } = [];

    /// <summary>Sync each server when GZJam starts, if it answers (#283). Never while the room hears music.</summary>
    public bool SyncServersAtStartup { get; set; } = true;

    /// <summary>The queue's parts in the order the DJ dragged them into (#188), by name; null: as they come.</summary>
    public List<string>? QueueColumnOrder { get; set; }

    /// <summary>Widths the DJ gave the queue's text parts by dragging (#188), by name.</summary>
    public Dictionary<string, double> QueueColumnWidths { get; set; } = [];

    /// <summary>The column names over the queue (#188), from its menu › Show.</summary>
    public bool ShowQueueColumnNames { get; set; } = true;

    /// <summary>
    /// Columns added since the column chooser that start hidden, which these settings have seen
    /// (so <see cref="HiddenColumns"/> already says whether the DJ wants them). Null: settings
    /// new this session, which started with them hidden, or saved before this was kept.
    /// </summary>
    public List<string>? SeenColumns { get; set; }

    /// <summary>Columns added later that start hidden; settings saved before one was added get it hidden.</summary>
    private static readonly string[] NewHiddenColumns = ["Art", "Grouping", "Comment"];

    /// <summary>
    /// At startup, ask GitHub whether there's a newer GZJam, and say so (see <see cref="UpdateCheck"/>).
    /// On by default; off, GZJam never contacts the internet by itself.
    /// </summary>
    public bool CheckForNewVersion { get; set; } = true;

    /// <summary>The newer version the DJ dismissed ("0.8.0"); not mentioned again, only a later one.</summary>
    public string? DismissedVersion { get; set; }

    /// <summary>When the DJ last backed up the library (Settings › Library), for saying so there.</summary>
    public DateTime? LastBackupUtc { get; set; }

    /// <summary>
    /// When the DJ means to start the queue (its date and time), for the queue's forecast of when each
    /// song plays and when it ends. Used only while the music hasn't started; a plan from long ago
    /// is dropped.
    /// </summary>
    public DateTime? PlannedStart { get; set; }

    /// <summary>Each deck's readout mode, by deck number ("1", "2").</summary>
    public Dictionary<string, DeckReadout> DeckReadouts { get; set; } = [];

    /// <summary>
    /// The keys the DJ chose (#135), by action ("AutoPlay", "Deck1.PlayPause"), each a list of keys
    /// ("Cmd+Shift+D1"; none: no key). Only actions changed from GZJam's own (see <see cref="KeyMap"/>).
    /// </summary>
    public Dictionary<string, List<string>> Keys { get; set; } = [];

    public sealed class WindowPlacement
    {
        public int X { get; set; }
        public int Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool Maximized { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return Migrate(JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions) ?? new());
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"Ignoring unreadable settings: {ex.Message}");
        }
        return new();
    }

    /// <summary>Upgrades settings saved by older versions.</summary>
    internal static AppSettings Migrate(AppSettings settings)
    {
        // Decks were named A/B before they became 1/2.
        foreach (var (old, renamed) in new[] { ("A", "1"), ("B", "2") })
        {
            if (settings.DeckReadouts.Remove(old, out DeckReadout readout))
                settings.DeckReadouts.TryAdd(renamed, readout);
        }
        if (settings.ExtraBufferingBefore17 == true)
            settings.SoundBuffer = SoundBuffer.High;
        settings.ExtraBufferingBefore17 = null;
        // A hand-edited target that isn't one of the choices: the nearest one.
        settings.LoudnessTarget = LoudnessMatch.Targets.MinBy(t => Math.Abs(t - settings.LoudnessTarget));
        foreach (Venue venue in settings.Venues.Where(v => v.LoudnessTarget is not null))
            venue.LoudnessTarget = LoudnessMatch.Targets.MinBy(t => Math.Abs(t - venue.LoudnessTarget!.Value));
        settings.SeenColumns ??= [];
        foreach (string column in NewHiddenColumns.Except(settings.SeenColumns).ToList())
        {
            if (!settings.HiddenColumns.Contains(column))
                settings.HiddenColumns.Add(column);
            settings.SeenColumns.Add(column);
        }
        return settings;
    }

    /// <summary>These settings as they'd be saved, for a backup.</summary>
    public string ToJson()
    {
        SeenColumns ??= [.. NewHiddenColumns];
        return JsonSerializer.Serialize(this, JsonOptions);
    }

    public void Save(string path)
    {
        try
        {
            SeenColumns ??= [.. NewHiddenColumns];   // new settings: they started hidden
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Write then swap, so a crash mid-save never leaves a truncated file.
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"Could not save settings: {ex.Message}");
        }
    }
}

/// <summary>
/// A place a DJ plays: its room EQ (#272), and the rest of its sound system's settings (#440),
/// mono and the loudness target, set in its room EQ panel (null: as in Settings).
/// </summary>
public sealed class Venue
{
    public string Name { get; set; } = "";
    public GZJam.Audio.RoomEq Eq { get; set; } = GZJam.Audio.RoomEq.Flat;
    public bool? Mono { get; set; }
    public double? LoudnessTarget { get; set; }
}
