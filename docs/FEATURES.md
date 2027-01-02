# GZJam Feature Spec

Living document. Requirements come from how the DJ actually works; anything not listed here
is out of scope until it earns a place.

## Prior art

- **BPM Studio** (ALCATech): used in the past. Expensive and dated now.
- **Mixxx**: used, but its library support fell short of folder-based browsing and search.
- **DJay Pro**: the look worth keeping; search only works within the selected folder, not recursively.

## Library

### Requirements (from the DJ)

- The music is organized on disk as `genre / style / artist / album / song.mp3`.
  The app must show the library **the same way**, as a folder tree, in at least one view.
- **Search is recursive.** Searching with a folder selected covers everything beneath it,
  not just that folder's own files. Searching at the top covers the whole collection.
  (DJay Pro's non-recursive search forced everything into one giant folder; we must not.)
- Search results are dragged into the queue.
- About 13,000 tracks today, mostly MP3, and growing. Files are rarely reorganized;
  albums and songs are added from time to time.

### Design decisions

- **The file system is the source of truth for organization.** The app never moves or renames
  files unless the DJ asks it to (Organize music, or a song dragged from the queue to a folder and confirmed). Its database is an index over the folders plus data the app owns (BPM overrides,
  trim points, notes, play history).
- **MP3 tags are the source of truth for track data.** Columns (title, artist, album, genre,
  year, BPM, comment) come from tags. Folders drive the tree view and also feed search.
- **One or more root folders** can be added; each appears as a top-level node in the tree.
- **Selected folder = search scope.** Select `Lindy Hop` and type `basie` to get every Basie
  track anywhere under `Lindy Hop`. Select the root (or clear the selection) to search everything.
- **Folder names are searchable** alongside tags, so `balboa` finds tracks in a `Balboa`
  folder even if their tags don't say so. File names too (`file:` for the file name alone).
- **Best matches first** (#240): with words in the search, songs whose title, artist or album
  artist hold them come first, then those with them in other fields, then comment-only matches
  (a comment can mention anyone: "worked with Duke Ellington"). Folder order within each group;
  filter-only searches stay in folder order. Words in quotes are a phrase.
- **Filters without memorizing them** (#241): the search box suggests filter names from two
  letters (one would pop the list up at nearly every word), then the library's values (labels,
  artists, albums, genres, Grouping, with counts) or a filter's choices. Suggestions never take the
  keyboard: nothing is chosen until ↓, so Enter and typing on behave as before. The Filter button
  (energy, hearts, played, decade, *Search only in*) and the **?** cheat sheet only write into the
  search text, like BPM and Label, so the box is always the whole search; no advanced-search dialog
  (it would cover the decks mid-set and could disagree with the box).
- **OR** (#245), in capitals only (a lowercase "or" is a word: "Now or Never"), joins two words or
  filters, binding tighter than the spaces between the rest, as in Gmail. Words alone stay one
  index search (ranked as usual); with a filter among them, an SQL OR. The BPM, Label and Filter
  buttons take a replaced filter's OR with it, so nothing is joined by mistake.
- **"Did you mean...?"** (#242): only when a search finds nothing. Each word (3+ letters, not a
  number, not left out with `-`) that no indexed word starts with is swapped for the nearest
  indexed word (Damerau-Levenshtein, 1 edit up to 4 letters, 2 beyond; a word's start counts, as
  the search matches word starts; ties go to the word more songs have). Offered only if the
  corrected search finds songs, with how many. The index's words come from a temporary fts5vocab
  table (no change to the library file), cached until a scan: ~15 ms each on a 12,700-song library.
- **Built for 100,000+ tracks.** Indexed search (SQLite FTS5) updates as you type.
- **Rescan on start, and watch folders for changes** while running, so new albums added in
  Explorer show up without a manual import. Tracks are keyed by path; since files rarely
  move, a moved file is simply treated as new (no fingerprinting needed for now).

### Status: built (step 1)

- Folder tree, recursive scoped search, drag / right-click / Enter to queue, queue reordering,
  "Show in folder tree", folder watching, remembered window and selected folder.
- One click or tap on a folder opens it as well as choosing it; a click on the chosen folder
  closes it. The arrow's target is the whole space before the name, and opens or closes a folder
  without choosing it.
- Plays MP3, MP2, OGG Vorbis, WAV and AIFF (BASS itself), FLAC, Opus and Apple Lossless (un4seen's
  BASSFLAC, BASSOPUS and BASSALAC add-ons, beside bass), and AAC in `.m4a`/`.aac` through the
  computer's own decoder: Media Foundation on Windows (missing from "N" editions), Core Audio on a
  Mac (which also plays ALAC, so there's no Mac bassalac). **Linux has no AAC:** the add-on for it,
  BASS_AAC, is GPL and third-party, so it isn't included. AAC songs are still listed there, and
  say why when loaded ("it's AAC, which GZJam can't play on Linux").
- **WMA on Windows** (#228), through Media Foundation as AAC is. Listed on a Mac and Linux too,
  saying why when loaded ("it's WMA, which GZJam plays only on Windows"). A WMA that won't open is
  checked for copy protection (an encryption object in its ASF header: DRM 1, DRM 7 and later,
  PlayReady), to say "it's copy-protected (DRM), so only the player it was bought for can play
  it" rather than "can't play" (`SongFile.AsfProtected`). Tests decode a two-second tone
  in each format on all three systems (`tests/Shared/Formats`, made with ffmpeg).
- Skips macOS `._name.mp3` metadata files (24 of them in the real library).
- **Reading tags again** (2026-10-23, issue #26): each song remembers which way of reading tags it
  was read with (`TagReader.Version`, schema upgrade 14); raising it makes the next scan read every
  song again, so a fix in tag reading reaches libraries scanned before it. Right-click a folder ›
  *Read all tags again* does the same by hand, for tags edited by a program that keeps the file's
  date (Mp3tag can). About 3 s for 12,700 songs. The DJ's own data (ratings, labels, EQ, trims,
  History) is kept by path and untouched.

### What the real library looks like (12,686 tracks in `C:\music`)

- First scan 2.6 s, rescan 0.45 s; searches take 0.3-8 ms.
- Tags: title/artist 99%, album 95%, genre 86%, **year 14%**, **BPM essentially none**
  (28 tracks, stored x100, now scaled back). **BPM detection is essential**, not optional.
- Comments (53%) mostly hold artist names; iTunes data frames are filtered out.

## Track prep

### Requirements (from the DJ)

- **Configurable gap between songs.** Some DJs want the next song almost immediately;
  others (including this DJ) want a few seconds of silence. The gap is a setting, and 0 is allowed.
- **The gap should be consistent**, regardless of how much silence is baked into each file.

### Design decisions

- **Automatic silence trimming.** Each track is analyzed once for its *audible start* and
  *audible end*. Playback starts at the audible start; the gap timer starts at the audible end.
  So a 3-second gap is 3 seconds of real silence between songs, every time.
- **Conservative threshold, manual override.** Quiet endings (soft piano tags, long fades) must
  not get clipped, so detection errs toward keeping audio. Trim points can be adjusted per track
  and are saved.
- **One analysis pass per track** computes trim points and BPM (and later, loudness). It runs in
  the background on first import (13,000 tracks will take a while once), then only for new files.
  Results are cached in the database, so the library is usable immediately while analysis runs.
- A BPM already in the tags (ID3 `TBPM`) is used rather than re-detected.

### Status: analysis built (rest of step 3, plus waveforms from step 4), 2026-10-21

- **One decode per track** (`TrackAnalyzer`) gives the overview waveform, the audible start and
  end, and the BPM. About 0.4 s per track per thread; the whole 12,686-track library takes
  roughly 25-40 minutes once, on 1-3 below-normal-priority threads. Results are saved in the
  library database (keyed by path, invalidated when the file's size or date changes).
- **Order:** a track loaded onto a deck is analyzed first, then queued tracks, then the rest of
  the library in folder order. Progress shows in the top bar ("First-time analysis… n / total",
  then roughly the time left; "Updating analysis…" for a new analyzer), with a tooltip saying why and
  that it's done once.
- **Silence:** 50 ms windows; silence is anything 40 dB below the track's loud passages (95th
  percentile) or below -60 dBFS. 50 ms is kept before the first note and 250 ms after the last.
  On the real library the median trim is 0.2 s at the start and 3 s at the end (old transfers
  often carry seconds of hiss). Checked against loudness plots of real endings: fades and final
  chords are kept.
- **Decks use the trims:** a loaded track is cued at its first note; it counts as finished
  (so the gap starts) where the music ends; "time left" counts down to there. The waveform shades
  the trimmed parts.
- **BPM** is our own detector (`TempoDetector`): spectral-flux onsets, autocorrelation across
  1-4 beats, then a swing-aware half/double-time check (a regular pulse midway between the
  slow beats means they're really two beats; a ballad's swung eighths fall at 2/3, not 1/2).
  BASS_FX's detector got 5 of the library's 28 tagged tracks right; ours gets 19 within 4%,
  with no half/double errors, and the rest mostly 5-7% off (the same recording measures
  steadily, so likely tag inaccuracy). Detected BPMs are shown as whole numbers.
- **Fixing a wrong BPM, per track (the DJ's request, from another app they used):** right-click
  the BPM on a deck, or a track in the library or queue › *BPM*: Automatic,
  Slow (60-110), Medium (100-160), Up-tempo (140-220), Fast (200-320). The track is analyzed
  again and the strongest tempo inside the range is chosen (if none is, the detector's choice is
  doubled or halved into it), which fixes 3:2 mistakes as well as half/double time. Each range
  is under double, so there's one answer. Several selected tracks (e.g. a Balboa album) can be
  set at once. The choice is saved per file (it survives re-analysis), and with a range chosen
  the detected BPM is shown even over a tag's BPM; Automatic goes back to the tag.
- A global "my music's tempo range" setting was tried first and dropped: the DJ felt one range
  for the whole library wouldn't fit, and wanted to fix individual songs instead.
- Tags storing BPM x10 ("1320") are now read as 132.0, as well as x100. Libraries scanned before
  that kept the raw value (a rescan skips unchanged files): schema upgrade 13 corrects them once,
  in the library and History (issue #26).
- **Waveform:** 1,000 slices per track; bars show loudness (RMS, solid) with peaks as a faint
  outline, colored by frequency (red bass, green mids, blue highs). The played part is dimmed.
- Not yet: typing or tapping a BPM, per-folder BPM ranges,
  a zoomed scrolling waveform, loudness matching.

## Decks, queue and auto-play

### Requirements (from the DJ)

- **At least 2 decks.** Some DJs want 4, so deck count should be an option later.
- **Drag tracks into the queue.**
- **Auto-play toggle.** On: when the current song ends, wait the gap, then play the next song in
  the queue. Off: the current song keeps playing to its end, but nothing else starts.
- **Manual mode.** Ability to DJ one song at a time on the decks without using the queue.

### Design decisions

- Turning auto-play off mid-song never affects the current song; it only stops the next one
  from starting.
- With auto-play on, the next queued track is preloaded onto the idle deck, so it starts
  instantly and you can see exactly what's coming.
- Tracks can also be dragged straight onto a deck (manual mode).
- Deck count is configurable: 2 by default, or 4 (Settings › *Four decks*); see the four-deck status below.
- **Drag and right-click are redundant by design.** Every track action is available both ways.
  Right-click on a track (library or queue): *Preview in headphones*, *Load to Deck 1/B…*
  (instant), *Add to queue*, *Play next*.
- **Auto-play alternates decks** (A, B, A, B…). The **crossfader fades the room between the
  decks**; auto-play moves it to the new deck when the next song starts.
- **One-button fade-out** per deck, with a configurable length. A fade-out counts as the song
  ending: the gap starts, then auto-play continues.

### Deck protection

- **The deck on air is protected.** By default, loading a track onto a deck the room hears (playing,
  and the crossfader lets it into the room) is blocked, whether by drag, by right-click or by key.
  A paused or stopped deck accepts loads normally, and so does one playing OFF AIR (the crossfader
  has it below about -20 dB): crossfaded over, the DJ loads the next song onto the old deck without
  pausing it (#226, asked for by a DJ). In a blend both decks are on air, so both are protected.
- Blocked loads are visible, not silent: the right-click item is grayed out ("on air"), and
  dragging over the deck shows a "not allowed" outline and cursor. The notice says to pause the
  deck or crossfade away from it.
- **Setting: "Load into playing deck"**: *Block* (default), *Ask to confirm*, or *Allow*. *Ask*
  asks only for a deck on air.

### Deck display

- **The big readout cycles when clicked**: time remaining → time elapsed → BPM (tempo-adjusted)
  → … and back. Each deck remembers its mode between sessions.

### Status: step 2 built

- Two decks with play/pause, seek, tempo (key lock), fade-out, eject and a tap-to-cycle readout
  (time left / elapsed / BPM, remembered per deck).
- Load by dragging onto a deck or right-click › Load to Deck 1/B; deck protection with the
  Block / Ask / Allow setting, shown on the deck outline and in the menu ("(playing)").
- Pause is a single tap by default. Optional "tap twice (or press and hold)" for a deck the room
  is hearing. Seeking is blocked while the room is hearing the deck.
- Crossfader with one-tap A / B switches (a 300 ms glide); shows "BLEND" when the room hears both.
- A daily activity log (`logs/` next to the library database) records plays, pauses, crossfader
  switches, output changes and errors, so problems at a gig can be traced afterward.

### Status: auto-play built (part of step 3)

- The switch works whenever there's something to play (queued tracks or a loaded deck).
- Turning it on with empty decks loads the top of the queue onto the crossfader's deck and
  starts it, and loads the next track onto the other deck. Tracks leave the queue as they load.
- When the song the room is hearing ends or is faded out: wait the gap, start the other deck,
  move the crossfader to it, refill the finished deck from the queue. Stops (with a notice)
  when the queue runs out. Turning it off never touches the current song.
- A song that runs out in the headphones only isn't "used": it rewinds and stays next.
- Gap: − / + in the mixer (0-15 s, 0.5 s steps), remembered. Measured from where the music
  ends (silence trimming), not the end of the file.
- The crossfader's last 4% at each end snaps to the end; a deck counts as "in the room" from
  about -20 dB; tapping a locked position bar says how to unlock it.
- **Fade after** (#98, 0.9.1): in the options (below), *Off* or 1:00-5:00 in 15 s steps
  (`AppSettings.AutoFadeAfterSeconds`). While auto-play is on, each deck in the room gets
  `Deck.AutoFade` = (its music's start + the limit, the fade-out length); the deck fades itself
  when the music plays past that point (not when it's moved past it, by a seek or a jump), so a
  DJ who moves a song on, or turns the limit on mid-song past it, isn't surprised. Since #359 the
  point is a position sync on the song itself, so the fade starts there however busy the app is. `Deck.Remaining` counts to the end of that fade, so the readout, its 30 s blink and
  auto-play all see it; the caption says *0:42 / fade 1:30*. A song shorter than the limit plays
  to its end. Auto-play off clears it from every deck.
- **Options menu** (#100, 0.9.1): a **⋯** key after the gap's + opens a panel flyout with *Fade
  after*, *Wait for me after each song* (a switch) and *Stop at* (Off, or every quarter hour from
  the next one for 8 hours, rebuilt as the flyout opens). The ones set show in a dim line under
  the status (`OptionsText`). Fade after was first its own row under the gap; with two more
  options, a menu kept the queue's room.
- **Wait after each song:** on a song's end, the next deck is loaded as usual but, instead of the
  gap, the crossfader glides over in 1 s and the deck waits (*Deck 2 is ready: press play*). The
  DJ pressing play on it carries on. Turned off while waiting, the song starts.
- **Stop at:** checked when the room's song ends: past the time, auto-play turns off with a
  notice and the stop time clears. Neither is saved in settings: forgotten, either would surprise
  a DJ at the next dance (a silence, or the night cut short).
- **Repeat** (#255, 1.1): a switch in the options, after *Wait for me*. Each song taken from the
  queue for a deck goes back to its end (`QueueViewModel.Repeat`, `Took`, `Loaded`), so the queue
  goes round and a playlist plays over and over, for classes, practice nights and background
  music. By auto-play and by hand alike: dragging, the menus' *Load to Deck* and the load keys.
  A song that won't open still leaves the queue, so a queue of broken files can't go round for
  ever. Going round doesn't bring up the "in the queue already" notice. Not saved, like the two
  above: a queue that loops at next week's dance would be a surprise. Shows as *Repeats the queue*.
- **Repeat one song** (#257, 1.1, after Omar: shuffle, repeat and repeat-one are what anyone
  expects of a player): Repeat became a drop-down, *Off / The queue / This song* (`RepeatMode`),
  rather than a second switch that could contradict the first. *This song*: auto-play loads the
  live deck's song onto the next deck instead of taking from the queue, so the queue is untouched.
  Chosen while a song plays (or before auto-play is turned on), the song already waiting on the
  next deck goes back to the top of the queue, unless it's still in it (with *The queue*, it went
  back to the end); the deck is left alone while it plays, counts down the gap or waits for play.
  Switched back, the copy gives way to the top of the queue, or is ejected when the queue is empty,
  so auto-play stops after the song as it would have. A song that won't open again turns Repeat
  off and carries on with the queue. Shows as *Repeats the song*.

### Changed after the first hardware test (2026-10-20)

- The DJ hit two problems: a deck that seemed impossible to pause (the then-default
  press-and-hold to pause the live deck is awkward with trackpad tap-to-click, and its hint was
  easy to miss), and confusion from the crossfader also driving the headphones.
- **Decision: the crossfader is only a crossfade between the decks for the room.** The
  headphones are chosen per deck with a cue button. Pause protection is off by default.
- Auto-play, the gap, silence trimming, BPM detection and waveforms have since been built (see
  Track prep).

## Songs added twice (2026-10-26, issue #136)

- A song added to the queue (or a playlist) that's in it already is still added: playing a song
  twice in a night can be on purpose. The top bar says so quietly, never with a dialog:
  *"Shiny Stockings" is in the queue already (5th)*, the earlier copy's place; several at once are
  one notice (*2 of these songs are in the queue already*).
- The notice has an **Undo** key, for a few seconds longer than other notices (6 s), that takes out
  only the new copies of the repeated songs, not the rest of what was added.
- Every way of adding goes through it: Enter, Shift+Enter, the menus, dragging, files from the
  file manager, History's *Add to queue*, a playlist added to the queue, and adding to a playlist.
  Restoring the queue after a restart doesn't.
- Notices trim with an ellipsis when the window is narrow (the full text is their tooltip), so the
  Undo key never goes out of sight.

## Queue as a crate

- In manual DJing the queue is a "box" of songs being considered. Tracks can be dragged (or
  right-click loaded) from it onto a deck; once loaded they leave the queue, as with auto-play
  (or, with Repeat, go to its end).
- **Shuffle** (#254, 1.1): rather than a hidden shuffle mode, songs go into the queue shuffled, so
  what's next stays in sight, can be reordered and cued. A playlist's right-click menu and the open
  playlist's ⋯ have *Add to queue shuffled*; the queue's menu has *Shuffle queue* (never the same
  order again, with two or more songs), with **Undo** in the top bar for 6 s. Undo puts the songs
  back in the order they were; any added since stay after them, any taken out stay out.
- **The waiting deck is the front of the queue** (#261, 1.1, a DJ's pain point): with auto-play on,
  a song loaded over one ready on any deck that isn't playing, wherever the crossfader is (#337:
  `AutoPlayViewModel.ReplacedSongGoesBack`), sends that one back to
  the top of the queue, in `LoadToDeckAsync`, so dragging, *Load to Deck N*, the load keys and
  double-click all do it. With *Repeat › The queue* it's at the end already: it moves up rather
  than being queued twice. Notice with Undo. Not with auto-play off (the decks aren't tied to the
  queue then), not with *Repeat › This song* (the deck holds a copy of the song playing), not
  for the same song again. No setting: wanting it gone costs one key, losing it a search mid-dance.
- **Play a playlist** (#259, 1.1, after Omar's "player basics"): *Play* in the open playlist's bar
  and the playlist's right-click menu, *Play shuffled* in the same menus (`PlayPlaylist`). The
  queue is replaced; the decks auto-play starts next take the playlist's first songs
  (`LineUpQueue`: the waiting deck, and with nothing playing to the room the live deck first);
  a deck playing (in the headphones, say) is left alone, as is the song the room hears. Auto-play
  turns on. Undo restores the queue, puts the songs that were ready back on their decks (or, if a
  deck has started since, at the top of the queue), and turns auto-play off if it was off.
  *Repeat › This song* turns off; *The queue* stays.
- **Double-click** (#260, 1.1): a song in the song list, History or the queue
  (`MainWindow.DoubleClick.cs`, not on the row's ♥ key) goes on the deck that plays next
  (`PlaySongAsync`), with the usual protection; a queued song then leaves the queue. Auto-play
  off: `DeckForNextSong`, the deck after the one playing to the room, or with none, the one the
  crossfader has in the room. Auto-play on: `FreeWaitingDeck`, the deck auto-play starts next,
  and the song ready there goes back to the top of the queue (#261), so the double-clicked song
  really is next. First built as "Play next" (the top of the queue), which with auto-play on put
  it second, after the song already waiting on the deck. That deck busy (playing in the
  headphones, say): the song goes first in the queue, and the notice says so.

## History

### Requirements (from the DJ)

- An automatic history of the current session, saved, so any past date can be looked up.

### Design decisions (built)

- **A song counts as played once the room has heard it for 30 seconds**, or if a shorter song
  played to its end in the room. Headphone cueing, previews, seeks and songs faded out early
  don't count. Measured in track time, so pauses don't count either.
- **Sessions are gigs.** A session starts with its first song; restarting GZJam within 3 hours of
  the last song continues it, so a crash or restart doesn't split the night.
- **History tab** next to Queue: a session drop-down ("This session", then past ones by date),
  time on air, title, artist, BPM (tempo-adjusted) and length. Entries can be previewed, dragged
  onto a deck or into the queue, loaded via right-click, or shown in the folder tree.
- Stored in the library database (schema upgrade 2) with its own copy of title/artist/album, so
  old sessions stay readable after files move or leave the library.
- **Session menu** (the ⋯ key beside the session picker, built 2026-10-22):
  - *Name this session…*: "Friday Night, Oct 14" (was the NAME key).
  - *Export set list…*: saves where the DJ picks, as readable text (a heading with the name, date,
    times, song count and length, then a numbered line per song: time, title, artist, BPM as
    the room heard it, length) or CSV for a spreadsheet (date, time, title, artist, album, BPM,
    tempo change, length, deck, file; UTF-8 with a byte-order mark for Excel). Suggested name:
    "Set list - Friday Night, Oct 14 - 2026-10-17".
  - *Delete this session…*: asks first; the session and its songs leave History and the Played
    column forgets them. Deleting tonight's session starts a fresh one with the next song.

## Headphone cue

### Requirements (from the DJ)

- **Preview is essential**, directly from the library file list and from the queue.
- **The crossfader is not part of cue** (revised after hardware testing). It only fades the room
  between the decks.

### Design decisions

- **Each deck has a cue (🎧) button** that sends it to the headphones, whatever the crossfader is
  doing. Off by default; it stays as set when a new track is loaded.
- **A preview player** (headphone icon on every library and queue row) plays a track to the
  cue output without loading a deck, with its own scrub bar.
- **Built on BASSmix**: every deck feeds both a main and a cue mixer through splitters. The
  crossfader sets each deck's main volume (equal-power curve); the cue button switches its cue
  volume. Neither interrupts playback.
- The headphones are never defaulted to the speaker device: with no cue output chosen, preview
  asks you to pick one in Settings rather than playing into the room.
- The preview player (headphone icon on every library and queue row, or Space) has its own seek
  bar; a second tap on the same track stops it.

### Status: GZJam as the player for song files (#336, 1.8.0-beta.2)

- **One GZJam per data folder:** `SingleInstance` (`Program.Main`, before Avalonia).
  - A named mutex, `GZJam-` and a hash of the data folder (`Local\` on Windows; case-insensitive
    on Windows and macOS), so a `GZJAM_DATA_DIR` test copy runs beside the real one.
  - The first copy listens on a named pipe of the same name. A second copy sends its arguments,
    one per line, and exits: 86 ms in a hand-test.
  - If the first copy doesn't answer within 3 s, the second runs anyway.
  - `--after-close` (from `Relaunch`: restoring a backup, starting over) waits up to 30 s for the
    old copy's lock instead of handing over. The lock is released when GZJam closes.
- **Opening:** `App.OpenWith` handles the arguments GZJam started with, anything handed over (a
  copy started with no song brings this one forward), and macOS's `FileActivatedEventArgs` (Finder
  sends an event, not arguments). `MainWindowViewModel.OpenFromFileManagerAsync`:
  - waits for `_nightBack`;
  - checks the file exists and `LibraryScanner.IsAudioFile`;
  - reads it with `TrackForFile` (outside the library: not added);
  - with a deck on air: `Preview.PlayFromStart` (a restart, not `Toggle`), or the headphone-output
    notice, never the speakers;
  - else `LoadForPlayAsync` (the deck #260 picks; `PlaySongAsync` now wraps it) and plays it.
  - It returns `OpenedTo`, so the window comes forward only for a deck. Of several files, the first
    plays, and a notice says the rest were left.
- **Registering:**
  - Windows: the installer's `[Registry]` under `HKA`, per user or everyone as installed. A
    `GZJam.Song` ProgID, `Applications\GZJam.exe` with `SupportedTypes`, and `OpenWithProgids`
    for each of `LibraryScanner.AudioExtensions`, plus `ChangesAssociations`. No default is taken.
  - Linux: `MimeType=` and `Exec=… %F` in `gzjam.desktop`, kept by the three scripts that rewrite
    `Exec`.
  - macOS: `CFBundleDocumentTypes` for audio, `LSHandlerRank` Alternate.
- **Tests:** `OpenWithAppTests`:
  - a quiet room plays on a deck without joining the library;
  - with a song on air, the headphones, no deck touched, and opening it again restarts it;
  - files that can't play, or are gone, and several opened at once;
  - the pipe hand-off, and switches that aren't songs;
  - names per data folder.
  - Hand-tested with two processes on a scratch data folder.

### Status: Playlists as a source (#423, 1.8)

- **The source:** `LibrarySource.Playlists`, last in `LibraryViewModel.Sources`. Chosen, the
  library column's row 1 is `PlaylistsSection` (its header with + New, and `PlaylistList`) in place
  of `FolderTree` (`IsPlaylistsSource`). The column is `Auto,*` now.
  - With nothing open, `RunSearch` takes the default path, so the song list is My music, and it
    sorts as My music (`SortKey`).
  - It's remembered as the other sources are (`AppSettings.LibrarySource`, by name).
- **Switching to it:** opening a playlist of either kind switches `Source` to Playlists
  (`OnSelectedPlaylistChanged`, `SelectedServerPlaylist`); choosing a folder switches it back
  (`SourceOf`).
- **Spring-open:** `MainWindow.PlaylistsSource` follows song and file drags (`UpdatePlaylistDrop`).
  - Held over the Playlists source row for `SpringOpen` (600 ms; a `Task.Delay` posted back, as
    `DragStarter`'s hold is timed), it calls `ShowPlaylistsColumn`.
  - That sets the source without a search, so the dragged-from list stays.
  - The row shows `drop-target` while waiting. `PlaylistItemAt` ignores the list while it's hidden.
- **Gone:** the grip on the playlists' header and its saved height (`PlaylistsHeight`), and folding
  the folders away (`AreFoldersFolded`, `FoldersFolded`, the arrow beside LIBRARY). Both existed
  only to share the column (#163). Old settings files keep the two keys harmlessly; they're ignored.
- **Tests:** `LibraryColumnTests`, rewritten:
  - the source has the whole column, and My music's songs with none open;
  - opening a playlist shows it, and a folder shows the tree again;
  - remembered across a restart;
  - a drag held over it opens it with the folder's songs still showing, and drops onto a playlist.
  - Panel tests open the column first (`PlaylistAppTests.ShowPlaylists`), and the sources lists
    expect Playlists.

### Status: servers' playlists in the Playlists panel (#355, 1.8)

- **The panel:** `LibraryViewModel.PlaylistRows` carries, after the DJ's own rows, each server's
  rows:
  - a `ServerPlaylistsHeading` (name, count, offline), folded state in
    `AppSettings.FoldedServerPlaylists`;
  - its folders from names (`ServerPlaylistFolderRow`, open ones in `OpenServerPlaylistFolders`,
    keyed by server and path);
  - its playlists (`ServerPlaylistRow`: depth, kept-as).
  - The servers come from `ServersViewModel.PlaylistServers`, through a `Func` on the library, and
    the rows are refreshed on `RefreshServers`, on read again (↻), and on going offline or back.
- **Open folders aren't forgotten too early:** they're pruned only after the folders have been
  read. As GZJam starts, a server's playlists can be synced before them, and that pass used to
  forget every open folder.
- **Kept shows once:** a DJ playlist that's a kept copy (`server_choices`) of a listed server's
  playlist is left out of the DJ's rows, and its server row says *kept*. *Stop following the
  server* moves it back.
- **Opening one:** `LibraryViewModel.SelectedServerPlaylist`, one of the three things open with
  `SelectedPlaylist` and `SelectedFolder`. Its search is `RunServerSearchAsync` on
  `FolderNode.ServerPlaylistPath`, as the tree's playlists were opened (latest from the server
  within 4 s, else as last read).
- **Its menu:** Play / Add to queue (shuffled too) use `ServersViewModel.SongsOfAsync` (the
  browse's rows). Play goes through `MainWindowViewModel.PlaySongs`, the DJ's playlists' play step,
  which now fetches songs still on a server in their place. Copy to my playlists makes a playlist
  and adds the rows through `AddToPlaylist`, which fetches.
- **The tree:** `ServersViewModel.TreeNodes` no longer passes playlists to
  `FolderTree.BuildServer`, so the tree has no *Playlists*, and its keep and open menu items are
  gone.
- **Folders in names:** `servers.playlist_separator` (upgrade 35, only adds), set in the server
  dialog (*Playlist folders in names, split on* `/`). `PlaylistNames.Split` matches Feishin's
  `buildPlaylistTree` (read 2026-11-12):
  - split on the separator, empty parts dropped, no trimming;
  - a name of one part stays as it is.
  - Sending (`SendPlaylistAsync`) names a playlist from the DJ's folders with `PlaylistNames.Join`
    of its folder path, also for the same-name check (#396) and the copy kept.
- **Tests:**
  - `ServerPlaylistsAppTests`: the heading after the DJ's own; not in the tree; open in order;
    folds and remembered; ↻ and offline; kept once and stop following; the latest, and offline as
    last read; a search; copy; folders in names and a send with its path.
  - `PlaylistNamesTests`.
  - `ServerLibraryAppTests` expects no *Playlists* in the tree.

### Status: smart playlists (#455, 2.0)

A search kept by name among the playlists. Built from GZJam's own search, so there's no rule editor to
learn: the search text is the rule.

- **Library (upgrade 43):** `playlists.search` (null: a playlist of songs) and `playlists.search_in` (null: My
  music; `itunes:`; or a folder's full path, matched to the innermost music folder each time, so a music folder
  taken out and added again still counts, and moved with a restored backup). Only adds: an older GZJam shows
  an empty playlist.
- **Found inside `LibraryDatabase.Search`:** given a smart playlist's id, it searches for the kept search and
  the typed text together (`SearchQuery.Parse`'s `within`), where the playlist looks. Everything that reads a
  playlist by id gets its songs, so opening, playing, queueing, exporting, sending and sharing all work.
  Nothing is stored, so nothing goes stale. Rows have no entry id or number.
- **Read off the window's thread** wherever it's queued, played, exported or sent: about 50 ms for 8,000 songs out of
  60,000, 300 ms for all of them.
- **Order:** the song list's own sort, remembered for each playlist (#376), and carried over from the list as it's
  saved. Playing, queueing, exporting and sending keep to it. No separate order to choose.
- **No limit** ("25 songs") yet: *Play shuffled*, or picking from the list, does for now.
- **Saving:** Filter › *Save as smart playlist…*, or + New › *Smart playlist…*, from My music, iTunes or a folder of
  either, or from an open smart playlist (its search and the typed one). Not from a server, Files or a
  playlist of songs. It goes in the folder a new playlist would.
- **Not by hand:** left out of *Add to playlist*, not lit up under a drag (dropped on it anyway, a notice says why),
  no *Remove* or reordering.
- **Run again** when a label it filters on changes (a renamed one is renamed in it), the venue or `~bpm:`'s reach
  changes, or a scan ends. Hearts and plays count the next time it's opened, as for a search: the list
  doesn't move under the DJ mid-set.
- **Fixed on the way:** words after an either-or (`basie OR hootie blues`) made a full-text query SQLite refused.
  Songs go into the queue as one change (`QueueRows.InsertRange`): 8,000 took 9.6 s on the window's thread, one at
  a time, and take 33 ms.

### Status: playlist folders (#354, 1.8)

- **Library (upgrade 34):** a `playlist_folders` table (`id`, `parent_id` cascading, `name`), and
  `folder_id` on `playlists` (cascading: deleting a folder takes its folders and playlists, and
  their entries). Names are unique within a folder (expression indexes on
  `coalesce(parent, 0), name COLLATE NOCASE`), not across all.
- **The rebuild:** that meant rebuilding `playlists` without its `UNIQUE`. With foreign keys on (as
  every connection has them), dropping the old table would take every playlist's entries, sent
  copies and kept-server links with it (`ON DELETE CASCADE`). So `CreateSchema` runs such upgrades
  (`Rebuilds`) on their own, with the connection's foreign keys off (they can't change inside a
  transaction), then `PRAGMA foreign_key_check`, and puts them back on in a `finally`.
  - `PlaylistFolderTests` upgrades a 1.7 library (`CreateAsOf(path, 33)`) with entries, a sent
    copy and a kept link, and checks all of them survive.
  - Without the foreign-keys-off step, that test fails with the entries gone.
- **Older versions:** `OldestReader` stays 19. 1.7 sees the same columns plus one and lists every
  playlist flat; a playlist it makes lands at the top. Since #69 (0.7), upgrades that only add
  never lock an older GZJam out.
- **Library API:** `CreatePlaylistFolder`, `RenamePlaylistFolder`, `MovePlaylistFolder` (refuses
  moving into itself or a folder inside it), `DeletePlaylistFolder`, `MovePlaylist` (a name taken
  there gets a number), `PlaylistFolderPath`, and `GetPlaylistFolders` (each with its depth and
  playlists all the way down). `PlaylistInfo` gains `FolderId` and `Depth`.
- **The panel:** `PlaylistList` is a tree of rows, as the folder tree is:
  `LibraryViewModel.PlaylistRows` holds `PlaylistFolderRow`s and `PlaylistInfo`s, folders first,
  then playlists, by name, a folder's rows under it while it's open.
  - It's synced in place by key, so the list doesn't jump. The rows are synced before the open
    playlist is chosen again, since the list can only choose a row it has.
  - Open folders are kept in `AppSettings.OpenPlaylistFolders`.
  - A click on a folder chooses it (`ChosenPlaylistFolder`, where a new playlist goes, else the
    open playlist's folder) and opens or closes it.
- **Moving:** *Move to* (the top, then every folder by its path, its own folders left out for a
  folder) on both rows' menus, for touch. A mouse or pen drag drops onto a folder, into a
  playlist's folder, or onto the panel off the rows for the top.
- **Elsewhere:** `PlaylistsMenu` builds folder submenus, leaving out folders with no playlist in
  them. `PlaylistImport.PlanFolder` walks a folder's `.m3u`/`.m3u8` files (not `.txt`, so a readme
  isn't a playlist), puts each in folders as its subfolders, and joins folders that already exist.
  It skips a playlist already in that folder.
- **Tests:** `PlaylistFolderTests` (library: the upgrade, nesting and counts, names per folder,
  moves, deletes) and `PlaylistFolderAppTests`:
  - rows, indents and folding remembered across a restart;
  - Move to, a folder never into itself;
  - dragging onto a folder and to the top;
  - deleting asks and counts;
  - new playlists go in the chosen folder;
  - Add to playlist submenus;
  - a folder import, and again adds nothing.
- Not done here: server playlists in the panel, and their folders from names (#355).

### Status: sending a playlist the server has a name for already (#396, 1.8)

- `ServersViewModel.SendPlaylistAsync`: a playlist GZJam hasn't sent to this server (or whose copy
  was deleted there) is checked against the server's `getPlaylists` by name, trimmed, any case.
  One of the DJ's own: **Replace it** sends to its ID (`createPlaylist` with `playlistId`
  replaces its songs, keeping its ID) and remembers it as sent; **Send it as another one** is the
  old behavior. Another user's (`owner`), or several of that name: only another one, or Cancel.
- `MainWindowViewModel.ChooseAsync` and `ChoiceDialog`: a question with a few harmless answers
  and Cancel, the first the default in the accent color. The playlists are read once per send
  (they were read for the deleted check already).
- `FakeNavidrome.PlaylistOwners`; tests in `ServerSendPlaylistAppTests`.

### Status: *Read its song list again* asks the server first (#395, 1.8)

- `ServersViewModel.ReadCatalogAgainAsync`, the menu's: as GZJam's start does (#313), it asks
  `getScanStatus` first. If the server's mark (its lastScan and song count) is the one saved with
  the song list, only its playlists are read again, with a notice; otherwise, if the server
  doesn't say, or the list was read before its pictures were kept, the whole list is read.
- No way to force a full read: Navidrome sees a change to its files only by reading its music
  again, which changes its mark. A server that doesn't say (lastScan) is always read in full.
- `ReadPlaylistsAsync` says whether it read them, so the notice never claims a read that failed.

### Status: when each song plays, and a planned start (#297, 1.8)

- Danny Cherry's `plays-at-column` branch (his two commits, kept as his), brought up to date with
  main. `QueueEnd.Starts` gives each song to come its start, from the same sums as the queue's end
  (#279): the live deck's `Remaining` (its fade-out, jumps, tempo and auto-play's fade included),
  the ready decks' in auto-play's order, then each queued song's `PlayLength` (start to end, less
  its jumps, plus the fade for a *Start fade-out here*), with auto-play's gap and *Fade after*; by
  hand, none. Songs after *Stop at* or *Stop after this song* get no time; with Repeat, the first
  round only. A wait after each song makes all but the next a guess ("~").
- `PlannedStartViewModel` (`AppSettings.PlannedStart`): the clock in the queue's header, a date and
  time picker (starting at the next half hour). While nothing plays to the room, the times count
  from it, and **ENDS** shows from it; once a song is on air the real clock takes over. A plan more
  than 12 hours past is dropped.
- Not every row every second (the issue's ask, after #365): `UpdateQueueEnd` still runs each
  second, but each row keeps what it shows (`ShownStart`: the minute, a guess, another day) and
  makes and raises its text only when that changes, so once a minute at most. The plan's texts
  are raised only when the day changes or the plan is dropped (they were raised every second).
- *Plays at* is off to start with. Turned on, it gives way after the album art, ♥ and energy,
  not before them: at the default queue width it showed nothing at all, which looked broken. The
  queue's drop orders after the art moved up one to make room for it.
- The fade-outs, checked by test: a queued song marked to fade out early moves the next song up by
  what it leaves out, and a deck's song marked so counts to the end of its fade.

### Status: a deck's song in the headphones' preview (#378, 1.8)

- `DeckViewModel.PreviewSongCommand` hands the deck's song to `PreviewViewModel.Toggle`, the same
  as a row's 🎧: from the start, or stopped if it's already the one previewing. The preview
  player isn't the deck, so the deck's place, play state and CUE are never touched.
- Offered only on a loaded deck that isn't playing (`CanPreview`): a 🎧 beside Eject, on a
  compact deck too, where Eject is in **⋯** but the row is as wide (otherwise disabled and see-through, its place kept so nothing moves when the deck
  starts, as `LayoutStabilityTests` asks), lit (`IsPreviewed`) while it's the song in the headphones, and *Preview in headphones* /
  *Stop the preview* in the song's menu (right-click, and **⋯** on four decks). On a playing deck
  the key shows "Playing: use CUE to hear it"; a preview already going can still be stopped.
- **Ctrl+Alt+Shift+1..4** (Cmd+Option+Shift on macOS), in `MainWindow.DeckKeys.cs`. Not in a text
  box, as Ctrl+Alt is AltGr there. Nothing on Windows, macOS or the usual Linux desktops uses
  it with a number.
- Comparing needs nothing new: Space previews the selected song instead, and the deck's key or
  button brings its song back. Both readouts are raised on the tick, only when they change (#365).
- **The transport row fits** (found while placing the 🎧): at the window's least width (1024) it
  was wider than the deck. Eject was cut to "Ej", and the BPM, and four decks' ⋯ (the only way to
  Eject there), were past the deck's edge. It's now a `FitRow`: Eject gives way first, then the
  🎧, then the BPM; the tempo part fills what's left, up to the fader's own width (174, or 186
  with the tempo beside it on four decks), and down to `FillMinWidth` (110 / 130) before the BPM
  goes. Play, CUE and FADE OUT never do.
- `FitRow.Overflow`: a part shown only once another has given way, with room kept for it then.
  The deck's ⋯ is one on a full deck (set by a style: a local value would outrank the compact
  deck's); four decks show it always. Its menu, the song's, has all that gives way, and the BPM's
  value in its heading once the readout has gone.
- `PitchFader` leaves out its −8…+8 numbers when squeezed (less than 22 px between them).
- `DeckFitTests` (1024, 1280 and 1440 wide, two and four decks): nothing past the row's edge or
  over its neighbor, ⋯ exactly when something gave way, and what did in its menu. At 1440 with
  two decks nothing gives way; at 1366 everything still fits.
- Not done: Up from the first song in the queue moving onto the next deck (#404). The queue is
  the keyboard's last stop for now.

### Status: the dropout during a long .NET pause, looked into (#381, 1.8)

- `MemoryPauseTests` (a deck on the real speakers while full compacting collections of a
  12-million-object heap pause .NET for 250-400 ms) failed now and then: a gap of 36-312 ms,
  rarely alone, more often with the whole suite running. 1.7 says nothing on the sound's way to
  the speakers waits on .NET, so either that was wrong or the watch was.
- **Checked:** no .NET runs on the way: the decks', buses' and fades' DSPs and syncs are all
  native (gzjam_dsp, #344, #359); no `ChannelLock` or managed BASS callback anywhere on it (the
  exclusive output's notify is for device events only).
- **The watch could misjudge** (fixed): it read the speakers' position, then the clock; this
  thread held up between the two (a .NET pause another thread started, or a busy computer
  giving its core away) made the clock run on past a stale position, which looks exactly like a
  gap. Now `MixEngine.WatchForDropouts` reads the clock either side and leaves out a look taken
  over more than 5 ms (`UnsureReads`), and `DropoutWatch` reports what's still missing once a
  gap has settled, not the most that seemed to be: a real gap leaves the position behind for
  good, a held-up look catches up on the next tick.
- **But the failures were real.** Measured with a probe in the native bus DSP (the processor's
  clock between two blocks of the speakers' mixing, an experiment, not kept): normally 21-22 ms;
  in the one failing run of 20 under the whole suite, 360 ms during the .NET pauses, with the
  watch's gap matching (no look held up, nothing settled to nothing). In another run, 226 ms
  outside any .NET pause, too short to empty the buffer. So it's BASS's own native mixing thread
  being held up by Windows on a computer loaded to the limit (every core busy, memory under
  pressure, made worse by the test's own giant compacting collection), not .NET code in the way.
  20 runs with every core busy (`yes` processes, no memory pressure): no stall, no gap.
- **What it means for a night:** not something GZJam's code does, and not seen without a test
  suite running beside it. Left open in #381: whether Settings > Sound > Protection at High covers
  it, and whether the mixing thread's memory being paged out is the cause (Windows' audio glitch
  and page-fault events during a failing run).
- Tests: `DropoutWatchTests` (a held-up look is no dropout; a real gap is its own length, whatever
  a held-up look added).
- **Followed up (2026-11-12).** BASS's mixing thread (the one calling the buses' DSPs, filling the
  playback buffer) runs at `THREAD_PRIORITY_TIME_CRITICAL`, the top of the ordinary priorities
  (15); the thread Windows' shared audio runs in GZJam's process is in MMCSS, at 21. Now the bus
  DSP (`gz_bus_dsp`, gzjam_dsp version 3) joins MMCSS's "Pro Audio" task on its first block on a
  time-critical thread (BASS's own, not the app's, on which BASS fills a starting output; the
  exclusive output's BASSWASAPI thread is in MMCSS already). Windows' functions
  (`AvSetMmThreadCharacteristicsW`, `GetThreadPriority`, `QueryPerformanceCounter`) are passed in
  by the app, so the library still links to nothing; elsewhere they're null and nothing changes.
  The DSP also times the longest wait between two blocks (the probe from before, kept):
  `MixEngine.LongestMixingWait` over the last 3 s, and a dropout's log line says when GZJam's
  mixing had waited 100 ms or more, and whether it was in MMCSS.
- **Measured:** 40 runs of `MemoryPauseTests` with the whole suite looping beside it, alternating
  with and without MMCSS: no gap, and the longest wait between mixing blocks was 21-22 ms every
  time, either way, through .NET pauses of 290-390 ms. The stalls of 2026-11-11 (226-360 ms)
  didn't come back, so this can't show MMCSS helps; it's what Windows does for its own audio, and
  costs nothing. Still not known: what held the thread up then (paging was a guess: the laptop
  has 32 GB). The log will say, if it happens at a gig.
- Tests: `MemoryPauseTests.On_Windows_the_speakers_mixing_is_in_the_pro_audio_class_and_timed`.

### Status: first-time analysis, gently while music plays (#369, 1.8)

- From the performance review of 2026-11-10: `TrackAnalysisService` ran up to three decoding
  threads (`ProcessorCount / 2`, at most 3) nonstop; each song made large objects (the 128 KB
  decoding buffer, the tempo detector's onsets and their copies, LINQ copies of the waveform);
  and a song loaded before it was analyzed was read three times (into memory for the deck, then
  `Analyze` and `Detail` each from the disk) and decoded twice.
- **One thread while music plays** (`MusicPlaying`, set by the tick when a deck or the preview
  plays): only one thread takes the library's or the queue's songs; the others wait (looking
  again every 250 ms). A deck's song is taken by any thread at once, music or not, and isn't
  counted. With nothing playing, all of them, as before.
- **From memory:** `TrackAnalyzer.Songs` (the mix's `SongCache`) lends a song already in memory
  (`SongCache.Borrow`: a deck's, or read ahead); it's decoded from there, the disk not read.
- **One decode for both:** a deck's request (`GetAsync`) asks for the close-up too
  (`WithDetail`); the analysis works out both slice sets in the same pass (`Slices`), and keeps
  the close-up (a few at the most) until the deck's `DetailAsync`, which waits for the analysis
  first, takes it. A song analyzed before decodes only its close-up, from memory.
- **Less garbage:** the decoding buffer is kept per thread; the onsets' list is made its full
  size at once; the tempo's high-passed copy is borrowed from `ArrayPool`; the waveform is
  encoded without LINQ copies.
- Tests: `GentleAnalysisTests` (eight songs analyzed while a deck plays: one at a time; with
  nothing playing, several), `TrackAnalyzerTests` (the close-up from the analysis's decode is the
  one decoded alone; a song in memory is analyzed from there, with the file garbled on disk).

### Status: drawn again only when it shows something new (#366, 1.8)

- From the performance review of 2026-11-10, smaller than the close-up but adding up with four
  decks.
- **Seek bar:** `Progress` is no longer in `AffectsRender`; it changes on every tick while the
  deck plays (#365 raises it each tick, as the close-up's corrections need), and the whole
  waveform (about 550-800 rectangles) was drawn again each time. Now it's drawn again only when
  the playhead reaches another device pixel (`PlayheadPixel`, against `_drawnAt`): about 2 a
  second on a 4-minute song, not 30. Seeking with the pointer still redraws at once.
- **Made once and kept:** the speakers' meter's scale labels (were a `Typeface` and five
  `FormattedText` at every redraw), each cue's number (`SeekBar.CueNumber`), a jump's arrow (one
  shape each way, moved into place), the end's fade slope (made again only when its size
  changes), and the line shown before a song is analyzed (was a new brush each render).
- **Queue rows** (`FitRow`, `PriorityRow`): their clip is made again only when the row's size
  changes, not at each arrange. Their measuring's LINQ is left: it runs only on scroll and resize.
- The close-up's own markers went with it to the render thread (#364).
- Test: `RedrawTests` (thirty reports over 2.5 px: drawn 2-4 times, not 30).

### Status: the decks' readouts, only what changed (#365, 1.8)

- From the performance review of 2026-11-10: every 33 ms, `MainWindowViewModel.Tick` refreshed
  every deck in `Decks` (all four of the engine's, shown or not), and each raised its 22 readouts
  whether they'd changed or not: about 2,600 changes a second, each read again by every binding,
  many of the getters asking BASS where the song is (`Remaining` alone read the position again).
- **`DeckViewModel.Refresh`** reads the deck's position and time left once a tick (`_tick`;
  the readouts' getters use it while the refresh lasts), and raises a readout only when what it
  shows changed (`Raise`, against `_shown`): the bars and on-air bar every tick while playing,
  the time texts when their whole second changes (compared as seconds, not as text), the BPM
  when its tenth changes. Anything else that raises one of these readouts (a load, a setting)
  makes the next tick raise them all once (`_stale`), so nothing is left showing an old value.
- **`Deck.Length`** is read from BASS once, when the song is loaded.
- **Elsewhere on the tick:** the air line makes its "next" text only when the next song or where
  it waits changes, and compares the decks' order without making a list; the preview raises its
  time only when it changes (nothing with no preview playing); the night's safety copy compares
  each deck's song, cue, tempo and playing as values, not as a string made every tick; the room
  controls make their tooltips only when what they depend on changed.
- Dragging the crossfader still refreshes the decks on each move, now as cheaply as a tick.
- Test: `DeckTests.A_tick_raises_only_what_changed` (an empty and a paused deck raise nothing in
  two seconds of ticks; a playing one moves its bars every tick and its time once a second).

### Status: the close-up drawn on the render thread (#364, 1.8)

- From the performance review of 2026-11-10: while a deck played, its close-up asked for every
  frame (`RequestAnimationFrame`) and redrew itself whole on the window's thread, about 600-800
  rectangles a frame per playing deck. Any moment the window was busy showed as the waveform
  stuttering.
- **Now** (`CloseUpHandler`, a `CompositionCustomVisualHandler`, as `StartupLogo`): the render
  thread draws it at every frame from a `CloseUpScene` (the waveform, zoom, trims, jumps, cues,
  lock: everything but the playhead, nothing in it changing once made), sent by the window's
  thread only when one of those changes, and a `CloseUpClock` both threads share (locked): the
  playhead between the deck's reports, as before, so what's drawn and where a click lands agree.
- `CloseUpPicture` draws it the same way on either thread (`ICloseUpCanvas`). The render
  thread's drawing has only rectangles, lines and pictures: the fade's slope is a rectangle
  skewed along it, a jump's arrow thin strips, and a cue's flag with its number a picture made
  on the window's thread the first time it's wanted, and kept. On its own (not in a window,
  tests' pictures of it), the control draws it itself.
- It moves at every frame only while the deck plays, the close-up is in view
  (`IsEffectivelyVisible`) and the window isn't minimized, checked with each report from the
  deck. A marker held while the music moves on is still moved under the finger at every frame,
  on the window's thread, only while it's held.
- Checked by eye: a picture with trims, a fade, a jump and cues, drawn the old way and the new,
  is the same. Tests: `CloseUpTests` (the existing ones, and one that it moves only while
  playing and in view: not with the decks hidden, minimized or paused).

### Status: big libraries (#368, 1.8)

- From the performance review of 2026-11-10: GZJam is meant for DJs with 50,000-60,000 songs.
  Timed on a copy of a 12,714-song library made five times bigger (63,570 songs), before:
  - Reading the whole list (all of My music): about 350 ms, on the search's worker thread. Fine
    where it is.
  - On the window's thread, unsorted: 35-57 ms (the per-path index with a `List` per song, the
    played-tonight marks, the grid's reset), allocating about 14 MB.
  - Sorted by a column, which since #376 a list nearly always is: 100-180 ms each time a list
    came, and up to 240 ms on a header click. The grid's `DataGridCollectionView` sorts on the
    window's thread, and slowly whatever the comparer (a typed BPM comparer was no quicker).
- **The sort moved to the library** (`ListOrder`): the search's worker sorts what it read (a
  stable sort, so songs alike keep the list's own order; text by culture sort keys made once a
  song, case aside, about 85 ms for 63,570 titles), and builds the index (`ResultIndex`: one entry
  a song, a list only for a song a playlist has twice). A header click sorts the list shown on a
  worker thread (above 3,000 songs; a small list is sorted at once). The grid gets a
  `PresortedSort`: the column's sort description, for the header's arrow, whose `OrderBy` keeps
  the rows in the order they come. The selection stays through a header click.
- After: a 63,570-song list costs the window's thread about 20-40 ms, sorted or not, and about
  2 MB.
- **First import:** the list filled in every 1.5 s while a new library was read (14 reads of the
  whole list in 20 s on 2026-11-09); now the first fill-in comes after 1.5 s, then every 5 s.
- Not done, as the timing showed no need: updating only the rows a scan or sync changed, and
  reading the list in pages as it scrolls.
- Tests: `ListOrderTests` (text as read, stable both ways, numbers with blanks first, a tag's
  column), and in `ListSortAppTests` a list sorted away from the window, shown in order with the
  column's arrow, the selection kept, a new search arriving sorted.

### Status: acting on the song in the headphones (#386, 1.8)

- A DJ previews a song, moves on to another folder or search while it plays, then wants it in the
  queue: he had to go back and find it again. The bar under the song list had only its position
  bar and STOP.
- **QUEUE** on the bar adds it to the end of the queue (a notice "In the queue: …", or the usual
  *already in the queue* one with Undo). **⋯** and a right-click anywhere on the bar open its menu
  (`MainWindow.PreviewMenu`): *Add to queue*, *Play next*, *Load to Deck 1–4* (on-air decks grayed,
  as in the song list's menu), *Add to playlist*, then *Song info…* and *Show in folder tree*
  (grayed for a song outside the music folders; neither for a server's song not here yet).
- **Its grip** (the headphones icon and title, a hand cursor) drags the song like a row: a press
  that moves 4 px starts `StartTrackDrag`, for mouse, pen and touch alike (the bar doesn't scroll,
  so there's nothing to tell a drag from).
- **What it acts on** is `PreviewViewModel.Song`: the row the preview was started from. For a
  server's song (#290) that's its row, not the copy fetched into the preview folder (`ShowAs`), so
  QUEUE queues the server's song and it downloads as usual.
- Organize music's preview bar is unchanged (`PreviewBar.ShowsSongActions`, off there): it has no
  queue in view.
- The preview keeps playing through all of it (`PreviewBarTests`).

## Touch

### Requirements (from the DJ)

- **The DJ uses a touchscreen laptop.** Touch must be first-class, not an afterthought.
- A **tablet version** is a possible future direction.

### Design decisions

- **Every action works by touch.** Long-press acts as right-click (opens the context menu).
- **Swipes don't fight scrolling** *(built)*. In the library list a vertical swipe scrolls and a
  sideways swipe (toward the queue and decks) drags the track. In the queue, reorder by dragging
  the ⋮⋮ handle; swiping elsewhere scrolls. With a mouse, dragging works from anywhere.
- **No hover-only features.** Anything needed during a set is visible without a mouse;
  tooltips are extras, never the only way to discover something.
- **Touch works everywhere, all the time.** Gestures (long-press, swipes, drag handles) never
  depend on a mode.
- **"Touch mode" is a manual toggle that mostly resizes**: finger-sized targets (about 44 px),
  taller rows, a roomier folder tree, bigger buttons. Sizes come from a shared set of
  size resources, so the toggle swaps one set for another rather than restyling each control.
  New controls (from step 2 on) take their sizes from those resources.
- **Why it matters:** today the DJ works mostly by trackpad, which can be unreliable mid-set;
  touch is meant to be the more dependable option.
- **Deck controls designed for fingers** (step 2): large play/pause, a big crossfader handle,
  tap the readout to cycle it, drag on the cue deck's waveform to scrub.
- **Accidental touches on the live deck are guarded.** Deck protection already blocks loads;
  pausing or stopping the live deck should also need a deliberate action (setting).

### Status: touch mode and touch dragging built (2026-10-22)

- **Dragging works by touch.** The DJ found tapping worked but dragging didn't: drags used the
  operating system's drag and drop, which on Windows follows the mouse only. GZJam now moves the
  drag itself (`MainWindow.Drag.cs`), the same for finger, pen, trackpad and mouse: a tag with the
  song follows the pointer (above a finger, so it isn't hidden), the deck under it lights up or
  shows it won't take the song, the queue shows a line where it would go and scrolls when held
  near its top or bottom edge, and holding it over the Queue tab opens the queue. Escape cancels.
- **Fixed after the DJ's first try (2026-10-22): drags from library rows "almost never" worked,
  worst on the title.** Found by driving GZJam with real Windows touch input (`InjectTouchInput`,
  on the DJ's touchscreen laptop): the list's own touch scrolling starts after 5 px of movement,
  either way, and from then on keeps the finger's moves to itself, while a drag needs 14 px to be
  told from a scroll. A real finger always wobbles 5 px first. The list's scrolling now waits
  18 px, so GZJam decides first: sideways becomes a drag, up-and-down is handed to the list to
  scroll. And a drag carries the row under the finger (with the rest of the selection if that
  row is selected): a finger's press doesn't always select its row in time. Checked by real touch:
  sideways swipes from Title and Artist to the queue, a vertical swipe scrolling, a held song
  dragged up to a deck, the queue reordered by its grip, a queue song held and dropped on a deck,
  and hold-and-lift opening the menu.
- **Press and hold** (a third of a second) picks a song up: it then drags in any direction,
  straight up to a deck included. Held and lifted without moving, it opens the song's menu, as
  long-press did before (the menu no longer opens while the finger is still down, which ended the
  drag). Each drag is noted in the activity log: what, by which pointer, and where it landed.
- **Faders and crossfader:** a finger or pen never makes the cap jump. Pressing anywhere on the
  track and sliding moves the cap from where it is by as much as the finger moves, so a slightly
  missed cap can't cut the room or swing the volume. A mouse click on the track still jumps there.
- **Touch mode** (Settings › Touch mode, off by default): library rows 44 px, folder rows 40,
  queue and history rows 52 with a wider grip, deck keys 42 (play 62; compact decks 34 and 40),
  a taller crossfader, bigger search box, filter buttons, steppers, switches and settings key, and
  44 px menu items. It's a stylesheet (`Styles/TouchStyles.axaml`) added to the app while on, plus
  the shared size resources swapped; menus and flyouts follow because they're app-wide. Two and
  four decks still fit in the same space.

### Future tablet version (not planned yet, but don't paint ourselves into a corner)

- **iPad first**, then probably Android too.
- Keep platform-specific code at the edges: view models, library and audio engine stay free of
  Windows-only APIs (opening Explorer, folder watching, file pickers sit behind small seams).
- Building for iPad needs a Mac with Xcode and an Apple Developer account ($99/year) to install
  beyond 7-day test builds.
- BASS licensing: free as long as GZJam makes no money (no sales, no ads), on iPad too. If it
  is ever sold, licenses are per platform (e.g. iOS single commercial €475, or the €125 shareware
  license for low-priced apps). Checked against un4seen.com, October 2026.

- Avalonia runs on iPad and Android, and BASS has iOS and Android builds, so the engine and most
  of the UI could be shared.
- **Tablets usually have one audio output.** Headphone cue would need either a USB interface
  with two outputs, or a **split output** mode (main in mono on the left channel, cue on the right,
  via a splitter cable), as DJay Pro does. The step-2 mixer should allow for split output.
- A tablet library can't simply mirror a Windows folder tree; storage works differently there.

## Look and feel

- **The UI must look good.** This is the part of DJay Pro and similar apps worth keeping:
  a polished, dark, performance-oriented look with waveforms and clear deck displays.
  Fewer features does not mean plainer.
- **Layout approved** as in `docs/mockups/main-screen.html`: decks on top with a mixer column
  between them; folder tree, search results and queue below.
- **Fonts stay consistent across the app for now.** The deck readout font (especially time
  left) may be revisited once it's on screen in the real app.

## Roadmap: getting ready for other DJs (2026-10-21)

The plan is to give GZJam away, free, to any DJ who wants it. A fellow DJ (who uses Mixxx with
4 decks at a weekly dance, on Linux) reviewed what he relies on and what he misses. Already covered by what's built: seeing the queue and next track at a
glance (his reason for 4 decks), per-deck headphone cue and library preview, tempo with key
lock, and automatic history.

### Now: before handing it to other DJs

1. **Mono output** for the speakers: a setting, on by default. Early stereo jazz often puts the
   drums hard on one side, so half the floor loses the beat. (Since 2026-10-22 the headphones
   are mono too: see the settings redesign.)
2. **Master volume, level meter and clip light** for the speakers, with a safety limiter so
   nothing that's turned up can distort. Matters most when a laptop feeds a PA directly.
3. **Headphone volume.** (Hearing the room while previewing already works: cue the live deck.)
4. **Ratings, three-way:** unrated / ♥ (I'd play this for a dance) / 💔 (I wouldn't). Five stars
   become an inconsistent mess; the useful question is yes or no. Plus an **energy** mark
   (low / medium / high). Both stored in the library database, never in the files. Settable
   from the library, queue and decks; searchable.
5. **Search by BPM and by field:** `bpm:130-150`, `~bpm:140` (within 8%), `artist:basie`,
   `year:1938`, and rating/energy. Plus a tap-friendly way to do the BPM range.
6. **Set where a song starts (and ends) by hand**, e.g. after applause on a live recording.
   Already in the track prep spec; overrides the automatic trim, saved per file.

### Status: items 1-3 built (2026-10-21)

- Every output goes through volume → mono fold-down → a safety limiter → meter,
  in one BASS DSP on the output mixer (`OutputBus`). Settings carry over when outputs change.
- **Mono:** Settings › Sound › *Mono*, on by default, for the speakers and the headphones alike:
  the DJ hears what the room hears (including recordings that lose something when folded to
  mono), with either ear. The meter shows one bar in mono, two in stereo.
- **Limiter:** ceiling just under full scale; instant attack, 300 ms release. Loud MP3s often
  decode a little over full scale (one in the library peaks at +1.3 dB), which it absorbs quietly;
  the **LIMIT** light only comes on when it has to turn things down by more than 2 dB (two loud
  decks blended), and stays lit 1.5 s so it's noticed.
- **Volume** sliders for speakers and headphones in the mixer column (audio taper: the middle is
  -12 dB), remembered. No boost above 100.

### Status: item 4 built (ratings and energy)

- **Rating** column (♥) and **Energy** column (three rising bars) in the library; tap to cycle
  (unrated → ♥ → broken heart → unrated; unset → low → medium → high → unset). Both columns sort.
- The same two buttons on each deck, beside the artist, to mark the song while it plays.
- Queue rows show the heart and bars when set. Right-click (library or queue) › *Rating* /
  *Energy* marks several tracks at once.
- Stored in the library database (`marks`, schema upgrade 5) by path; files are never touched.
  Marks survive rescans and tag changes.
- Drawn as vector icons, not emoji, so they look the same on every system.

### Status: item 5 built (search filters)

- Typed filters, close to Mixxx's so its users feel at home (`SearchQuery`):
  `bpm:140` (anything that rounds to it), `bpm:130-150`, `bpm:>200`; `~bpm:140` = within 8%,
  the tempo slider's reach, so everything listed could be pitched to 140 (Settings › Library ›
  *BPM range* changes that, 1-20%; `~bpm:140/5` for one search); `year:1938`,
  `year:1935-1940`, `year:<1950`; `artist:basie`, `title:`, `album:`, `genre:`, `comment:`,
  `folder:` (quote several words: `artist:"count basie"`); `rating:yes|no|none`;
  `energy:high|medium|low|none` or `energy:2-3`. A leading `-` leaves things out
  (`-rating:no`, `-live`). Filters combine with ordinary words and the folder scope.
- BPM filters use the BPM the app shows (the tag's, or the detected one; see Track prep).
- A half-typed filter (`bpm:`, `rating:`) is ignored rather than emptying the list.
- **BPM button** by the search box (tap-friendly): *Near Deck 1 (144 BPM)* / *Near Deck 2*
  (the deck's tempo as the room hears it, with its slider), the four tempo ranges, or *Any BPM*.
  It writes the filter into the search text, replacing any BPM filter already there, and shows
  the active one ("BPM ≈144").
- **Auto-play and the gap moved to the top of the queue panel** (the DJ's suggestion): they run
  the queue, so they belong with it. They sit above the Queue/History tabs so auto-play's status
  stays in view on either tab. The mixer column is now just meter, volumes and crossfader, and
  the decks are back to their original 268 px.

### Status: item 6 built (start and end by hand)

- Right-click (or long-press) a deck's waveform: *Song starts* › *Here* (where you clicked),
  *At the playhead* (find the spot in the headphones first), or *Automatic*; the same for
  *Song ends*. Times shown to a tenth of a second.
- Saved per file (`trims`, schema upgrade 6) and applied on load straight away, before analysis
  returns; it overrules the automatic trim. A deck still at the top moves to the new start.
- A hand-set point gets a purple marker with a flag, so you can see it isn't automatic.
- Refused with a hint: a start or end leaving under 5 s of song, and an end before the playhead
  on the deck the room is hearing (it would stop dead).
- Not yet: dragging the markers directly.
- Later (#267, 1.3): *Start fade-out here* / *at the playhead* under *Song ends*, asked for by a DJ
  for long, repetitive outros. The end becomes where the song starts to fade, over Settings'
  fade-out length, rather than where it stops (`trims.fade_out`, upgrade 24; only adds). The deck
  (`Deck.EndFade`) starts the fade as the playhead reaches the end, plays on through it, and has
  played out when it's over (as at the end of the music: the next play starts from the top, and
  auto-play's gap follows). `Remaining` counts to the end of the fade; the readout says where it
  starts (*0:42 / fade 3:10*, as for auto-play's limit). Both waveforms draw a slope from the end
  flag to where the fade is over, shaded above. A dragged end keeps its fade; *Here*, *At the
  playhead* and *Automatic* stop there again. Fade length changes in Settings apply at once.

### Status: four decks built (2026-10-21)

The reviewing DJ runs 4 decks in Mixxx. They fit in the space of two, so the library loses nothing:

- Settings › *Four decks* (off by default; remembered). Deck 3 sits under Deck 1 and Deck 4 under
  Deck 2, each half height (two compact decks plus the gap are exactly one full deck, 268 px).
  New colors: Deck 3 pink, Deck 4 lime.
- **Compact deck:** number, ON AIR, title and artist on one line, with time left beside them; a
  shorter waveform (trim menu still on right-click); play, cue, fade out, tempo (tap the % to
  reset) and BPM. Eject, rating, energy and *BPM* move to a ⋯ menu.
- **Crossfader:** left side is Decks 1 and 3, right side 2 and 4 (DJay, Mixxx and Serato all do
  this). The side buttons show both numbers; the live label names the deck playing on the live
  side ("3 · LIVE"), or both ("1 / 3 · LIVE") when neither is.
- **One song per side:** starting a deck the room would hear while the other deck on that side is
  on air is refused with "Deck 1 is playing. Fade it out first". Off the room's side it plays
  as usual (for the headphones).
- **Auto-play** goes in number order, 1, 2, 3, 4, 1..., so every change crosses the crossfader.
  It keeps the next deck loaded, as with two.
- *Load to Deck 3 / 4* in the library, queue and history menus; *Near Deck 3/4* in the BPM button.
- Going back to two decks is refused while Deck 3 or 4 is playing; otherwise they're emptied.
- The engine always has four decks; ones not on screen are empty and cost nothing.

### Status: per-deck EQ built (2026-10-21)

- An **EQ** chip on each deck (beside the heart and energy bars; on a compact deck, beside the
  time) opens a panel laid out like a graphic EQ: a dB scale, three faders and the frequencies
  under them: **low** (shelf below 150 Hz), **mid** (bell around 1 kHz, movable since #4), **high** (shelf above
  5 kHz, where record hiss lives). -24 to +6 dB in half-dB steps.
- The faders (`EqFader`) are drawn like hardware: a ladder line every 3 dB, a brighter 0 dB line
  across all three, a slot and a metal cap matching the crossfader's. The slot and the lines
  between 0 dB and the cap light up in purple, so a cut reads as a cut. Drag, press to jump,
  double-tap for 0 dB, mouse wheel or arrow keys for half a dB.
- Tap a band's value to flatten it; *Less hiss* (treble -6 dB) as a starting point; *Flat*.
- The chip lights purple when the song has EQ, so it's clear at a glance.
- **Remembered per song** (`eq`, schema upgrade 7), saved as it's changed, and applied whenever the
  song is loaded on any deck. Flat forgets it. Never written into the files.
- It's the recording that's being fixed, so the EQ is heard in the room and the headphones alike
  (BASS_FX biquad filters on the deck's decoded stream, before the speaker/headphone split). It
  can be changed while the room is listening.
- Not a performance EQ: no permanent knobs, since it's set once per recording.

### Status: EVEN suggested for an uneven recording (2026-11-13, #271)

- `LoudnessMeter.LoudnessRange`: EBU Tech 3342's loudness range from the 100 ms sub-blocks already
  kept for integrated loudness: 3 s short-term loudness every 100 ms, absolute gate -70 LUFS,
  relative gate 20 LU under, then the 95th percentile less the 10th. Silence is gated out, so
  breaks and stop-time barely count (a 1 s break every 8 s: under 6 LU).
- Stored with the analysis (`analysis.loudness_range`, upgrade 36, only adds); analyzer version 3,
  so the library is analyzed again in the background.
- On 428 songs of a 12,740-song swing library: median 6 LU, 90% under 10, 15 over 12 (Moten
  Swing 17.9, Shiny Stockings 16.0). `EvenSuggestion.For`: none up to 12 LU, then 30 rising to 70
  at 22 LU, in steps of 10.
- The EQ panel (deck or library) shows *Uneven recording: EVEN n suggested* with **Use it** while
  the song's EVEN is off. Never set by itself.

### Status: a venue's mono and loudness target (2026-11-13, #440)

- `Venue.Mono` and `Venue.LoudnessTarget`: null is *As in Settings*. Set in the room EQ panel
  (MONO and LOUDNESS on the row under the curve; `RoomEqViewModel.MonoChoice` / `TargetChoice`,
  the first choice's label naming the default). Settings › Sound sets only the defaults
  (`AppSettings.Mono` / `LoudnessTarget`), and says so when the venue loaded has its own.
- `AppSettings.MonoNow` / `LoudnessTargetNow`: the venue's, else the default; the mixer and the
  loudness matching use them. Any change (a venue loaded, its own set, a default) goes through
  `MainWindowViewModel.SoundSettingsChanged`: mono on all three outputs, the decks and preview
  matched again if the target heard changed. A venue's target is snapped to the choices in
  `Migrate`, like the default.

### Status: MAIN and PHONES lying down beside compact decks (2026-11-13, #441)

- Beside compact decks the upright faders (`UprightFaders`) give way to `CompactFaders`: MAIN and
  PHONES as `CrossfaderControl`s (5 ticks) bound to `MixerViewModel.MainFader`/`CueFader` (the
  volumes as 0-1), the speakers' `LevelMeter` lying down (`IsHorizontal`: a row per side, no
  scale) between them, the LIMIT LED at the end of MAIN and the room EQ key at the end of PHONES.
  `CompactFaderHeight`: 22, or 32 in touch mode. Full-size decks keep the upright faders.

### Status: your own keyboard shortcuts (2026-11-14, #135)

- **Settings › Keys**, between Screen and Library: each action that works from anywhere, under
  DECK 1 to DECK 4 (3 and 4 only with four decks), MIXER and SCREEN, with its key on a button.
  Click the button (it lights, *PRESS A KEY…*), press the new key. Delete: no key. Escape: keep the
  one it had; so does clicking away or closing Settings. A line above the list says what happened:
  a key taken from another action names it, and whether that action has a key left. A changed
  action's help names GZJam's own key. **RESET TO THE DEFAULTS** puts them all back.
- `KeyMap` (KeyMap.cs) holds GZJam's defaults (`KeyMap.Defaults`, the keys of #132, #155, #164,
  #166, #178 and #129) and the DJ's choices over them, `AppSettings.Keys`: only changed actions,
  by id (`AutoPlay`, `Deck1.PlayPause`), each a list of keys saved the same on every computer
  (`Cmd+Shift+D1`: Cmd is Ctrl off a Mac; `MacCtrl` is the Mac's Control). So a backup moves
  between Windows and a Mac, and a later version's new defaults reach everyone who hasn't chosen
  otherwise; a choice keeps its key from a new default. Entries from a later version are left in the file.
- One key per action once changed; GZJam's own may be two (Settings: Ctrl+, and Ctrl+O; full
  screen on a Mac: F11 and Ctrl+Cmd+F). Taking one of two leaves the other.
- **What a key may be** (`KeyChord.Refusal`): Ctrl (Cmd) with it, a function key, or (#454) a
  plain key, alone or with Shift (`KeyChord.IsPlain`), which acts only outside a text box. Not
  Ctrl+A/C/V/X/Z/Y (editing text), Escape or Tab, Alt+F4, or on a Mac Cmd+Q/H/M/W; not Alt or the
  Mac's Control without Ctrl (Cmd): menus, AltGr, Option's accented letters, Control's text
  moves. Not the lists' keys alone or with Shift (`KeyChord.IsListKey`: Enter, Space, Delete,
  Backspace, arrows, Home/End, Page Up/Down, the menu key), since the tunneling handler would take
  them from the lists; nor Print Screen, the volume keys or Sleep. The Windows (Super) key is the
  system's. No list jumps to a song by its first letter, so a plain letter takes nothing away.
- **Plain keys** (#454): Settings › Keys adds "Works when you're not typing in a box." under one.
  Escape in the search box clears it, and when it's already empty sends the keyboard to the song
  list, so two presses always leave the box. Older versions ignore a plain key in the settings
  (it's refused there), leaving that action with no key until it's chosen again.
- **Fade out** is listed for each deck with no key at first (one press ending the song the room
  hears is too easy to hit, #132); a DJ can give it one, and it takes two presses on air like the
  button when two taps are chosen.
- One tunneling handler (`MainWindow.Keys.cs`) replaced the deck, volume, full-screen and Ctrl+D/L/,/I/F
  handlers: the key's action from the map, and in a text box only keys that mean nothing there
  (`KeyChord.WorksWhileTyping`: not a plain key, which types; not Ctrl+Alt, AltGr there; not
  Ctrl with ← → Home End Backspace Delete). A keypad digit does what its number-row twin does. While a row waits for its key, the
  handler stands aside and the Keys page takes every key (a tunneling handler on the page, and the
  key's release, so Space doesn't press the button again).
- Every tooltip naming a key reads it from the map, and is read again when a key changes; the
  song info menu items show its key. An action with no key has none in its tooltip.
- Tests: `KeyMapTests` (defaults, moving a key, saving only changes, refusals, saved form),
  `KeysSettingsTests` (choosing on the page, the new key acting and the old one not, Escape,
  refusals, Delete, reset, decks 3 and 4, the menu's key); the #132 key tests still pass.

### Status: room EQ for each venue built (2026-11-13, #272)

- The room EQ key on the mixer, between the crossfader's side keys where *1 · LIVE* was (a toggle:
  a graphic-EQ icon and an LED lit while the EQ isn't flat; the venue in its tip) rolls a panel
  down under the decks (`RoomEqPanel`, a row of its own in the main grid). Beside compact decks,
  where the crossfader takes that place, a second key at the end of PHONES (#441). While the EQ is on, the MAIN output chip adds
  *ROOM EQ <venue>*. A key under MAIN was tried first: it made the decks 38 px taller.
- Venues in the settings (`Venues`, `Venue`), each a name and a `RoomEq`. Not the volume or the
  outputs. Choosing one applies it at once; *No venue* is flat. A notice at startup names the venue.
- `RoomEq` (GZJam.Audio): one EQ, two views. Simple: low shelf 150 Hz, a mid bell (Q 0.7) movable in
  third-octave steps, high shelf 5 kHz, as the song EQ. Advanced: ten one-octave bells (Q 1.41),
  31.5 Hz to 16 kHz. -12 to +6 dB. Simple → Advanced fits the ten bands to the three bands' curve;
  Advanced → Simple only while the bands are still that shape, else *Set in Advanced*.
- On the speakers' output only (`OutputBus.RoomEq`): BASS_FX BQF effects on the main mixer, above the
  native volume/mono/limiter DSP, so the limiter still catches a boost. None while flat. Copied
  when the output is made again. The headphones and booth are fed from the decks separately.
- The curve (`RoomEqCurve`) is worked out from RBJ's cookbook formulas, which BASS's BQF uses.

### Look: controls drawn like hardware, pass 1 of 3 (2026-10-21)

The UI read as generic ("AI-looking"): stock sliders and switches beside drawn controls, purple on
everything, big rounded cards and pills. The direction: draw controls like the hardware they
stand for, color only where it means something, tighter corners. Pass 1 (decks and mixer):

- **Tempo:** a pitch fader (`PitchFader`): a tick every 1%, longer at 0 and ±4, labels under it
  on a full deck, a center notch lit green at exactly 0, the crossfader's cap. Dragging is
  relative: pressing beside the cap never jumps the tempo of a song the room may be dancing to.
  Double-tap for 0, wheel or arrow keys for 0.1%.
- **Keys with LEDs** (`Button.hw`, `Border.led`): CUE, FADE OUT and the mixer's side buttons are
  dark keys; state is an LED, not a key filled with color. LED colors by meaning: red = the
  room (on air, the live side, limit), amber = headphones, green = running, accent = set by you
  (EQ).
- **ON AIR:** a red LED and small caps, and a red bar along the deck's top edge, instead of a
  filled pill and a red outline. Number badges smaller and squarer.
- **Play:** a dark round key with a ring in the deck's color.
- **Waveform:** solid (bars touching), as on DJ decks; tighter corners.
- **Mixer strip:** an upright LED meter (one column in mono, two in stereo) with a dB scale and a
  peak marker that holds 1.2 s; LIMIT is an LED under it; main and phones are upright faders
  (`Fader`, shared with the EQ) with lines at the dB marks of the volume curve; tooltips give the
  level in dB. Fills the space the old sliders left empty.
- Crossfader cap: square corners and a white index line, matching the other faders.
- An empty deck's readout is dimmed rather than showing a bright "-0:00".

### Look, pass 2: color and corners (2026-10-21)

- **Purple retired.** The accent is now a muted steel blue (#7FA3CF), used sparingly: selected
  rows and folders (a faint tint), focus, the active BPM filter, "set by you" (the EQ LED and lit
  fader slot, hand-set start/end markers). Energy bars are light gray; the loved heart a muted
  red rather than pink. Deck colors a little less candy-bright (cyan, amber, rose, olive);
  the green a little less minty.
- **Corners:** panels 6 px (were 10), buttons and search box 4, chips 3. The EQ panel and its
  well follow.
- **Queue and history:** a plain list with dividers instead of rounded cards; the song auto-play
  takes next has a thin bar at its left edge.
- **Auto-play:** a key with a green LED instead of a switch in a glowing green box; the gap is a
  small readout window between − and + keys. The Queue/History tab underline is white, not green.
- **Waveform** colors toned down (a quarter of the way to gray, slightly darker): easier on the
  eye now that it's solid.
- An empty compact deck's "No track loaded" is dimmed.

### Look, pass 3: settings, menus, top bar (2026-10-21)

- **Settings** in the panel colors (like the EQ panel), grouped with dividers. On/off settings
  are keys with a green LED and ON/OFF (`ToggleButton.switch`), not phone-style switches.
  Fade-out length is − / readout / +, like the gap, instead of a number box. Setting names are
  semibold, explanations muted beneath.
- **Menus, drop-downs and text boxes** everywhere take the app's colors and 4-6 px corners via
  Fluent theme overrides (`ControlCornerRadius`, `MenuFlyoutPresenterBackground`,
  `ComboBox*`, `TextControl*`), instead of the stock gray.
- **Top bar:** a plain monochrome GZ mark instead of the gradient tile; the clock in a small
  readout window; the outputs as square indicators with an LED (green connected, red/amber not)
  and MAIN / CUE in small caps.
- **Headphone preview bar:** flat, with an amber edge and an amber headphones icon instead of an
  orange gradient and a filled tile; STOP is a key.
- The folder-scope chip's text is neutral (it was lavender).

### Status: full screen (#155, 0.9.2)

- **F11** toggles `WindowState.FullScreen` (on a Mac also Ctrl+Cmd+F; macOS's green button works by
  itself). A tunneling key handler, like the volume keys, so it works from the search box. Esc
  doesn't leave it: Esc already clears the search and closes Settings.
- Leaving goes back to what the window was (maximized or normal). An exit key (four corners
  pointing in) shows at the right end of the top bar while it's on; on Windows it takes the place
  of GZJam's minimize / maximize / close keys, and the bar stops being the title bar (no dragging a
  window that fills the screen). On a Mac, the room kept for the traffic lights goes.
- Saved as maximized: a booth laptop never opens to a screen with no visible way out.
- Avalonia supports full screen on all three systems but binds no key; tiling Linux desktops
  (Hyprland) own full screen and may ignore the request: to check on the Linux laptop (#19).

### Status: loudness matching built (2026-10-21)

- **Measured** in the analysis pass (`LoudnessMeter`): integrated loudness per EBU R128 / ITU-R
  BS.1770 (K-weighting, 400 ms blocks every 100 ms, absolute and relative gating), in LUFS, plus the
  sample peak. Mono files count as dual mono, since both speakers play them. Stored with the
  analysis (schema upgrade 8); the analyzer version went to 2, so the library is re-analyzed once
  in the background (about 50 minutes for 12,686 tracks; a track loaded onto a deck jumps the queue).
- **Matched** (`LoudnessMatch`): each deck is turned toward **-16 LUFS**. Cuts are unlimited;
  boosts stop at +9 dB and where the track's peaks would go more than 1.5 dB over full scale (the
  limiter absorbs that much without its light coming on). On a 228-track sample of the real
  library: median -15.9 LUFS (so a typical song barely moves), 80% between -19.4 and -11.8;
  7% held back by their peaks, the quietest ending at -20 LUFS.
- Heard in the room and the headphones alike (deck gain on both splits). If a song's measurement
  arrives while the room is hearing it, or matching is switched on or off mid-song, the level eases
  over at 3 dB a second rather than jumping; off air it changes at once.
- **Settings › Auto gain**, on by default.
- **Settings › Target level** (#122, 0.9.1): -16 LUFS (the default), -18, -20 or -23, for more
  headroom on a venue's mixer or PA that clips easily. Matching aims at it (`AppSettings.LoudnessTarget`,
  snapped to one of `LoudnessMatch.Targets` on load); with a lower target the peak limit on boosts
  holds back fewer quiet songs. Changing it eases an on-air deck over at 3 dB a second like the
  switch does. The row dims while matching is off. The meters stay in dBFS: they show how close to
  the limiter the room is, which is what a lower target changes.
- **GAIN** fader in the deck's EQ panel: the DJ's adjustment for a song on top of matching, saved
  with its EQ (same -24..+6 dB range as the bands, so every fader's 0 dB lines up with the scale).
  Under the faders: the song's loudness and what matching does ("-19.5 LUFS · matching +3.5 dB").
- Not built: a one-knob compressor for old, unmastered recordings (wait and see if it's needed).

### Status: played recently built (2026-10-21)

- Every track knows when the room last heard it and how often, from History (joined in the
  library query; nothing extra to keep in step).
- **Played** column in the library: "Today", "3 days", "2 wk", "5 mo", "2 yr", blank for never;
  sorts by date.
- **Played tonight** (since the current session began) gets a green check before its title in the
  library and the queue, as soon as it counts as played (30 s in the room), and in any later
  search. Restarting mid-gig keeps the session, so the check survives. It was dimmed until #238:
  people took the gray for a missing file, as players show one. Gray (40%) now means missing,
  with a ring-and-"!" mark and "Not found: <path>" on hover.
- **`played:` filter:** `played:7` (heard in the last 7 days), `-played:7` (leave out last week's
  set; never-played songs stay), `played:never`, `played:yes`. Listed in the BPM button's hint.
- **Naming a session:** History tab › NAME next to the session picker: "Friday Night, Oct 14". The
  picker then shows "Friday Night, Oct 14 · Oct 14 · 23 songs". Clear goes back to the date. Stored in
  `sessions.name` (schema upgrade 9).
- **Choosing columns:** right-click (or long-press) a column header to show or hide ♥ Rating,
  Album, Genre, Year, BPM, Energy and Played; remembered. A laptop can't fit them all. Genre starts
  hidden, since the folder tree already sorts music by genre and style.
- Not built: exporting a set list from History.

### Status: labels built (2026-10-21)

Mixxx's crates, renamed: "Lindy", "Balboa", "Female vocals". They cut across the folder tree
rather than being a second one.

- **Tagging:** right-click songs (library or queue) › *Labels*: every label, ticked if all the
  selected songs carry it ("(some)" if only some do); a tap puts it on all of them or takes it off.
  *New label…* asks for a name (`PromptDialog`). Names are case-insensitive; the first spelling wins.
- **Shown** as small chips after the title in the library. The title keeps at least 100 px; on a
  narrow window the chips are clipped (hide Album from the column menu to make room).
- **Filtering:** a *Label* button beside the BPM button lists the labels with how many songs carry
  each, plus *Songs without a label* and *Any label*; it writes `label:` into the search text and
  shows the active one. Typed: `label:lindy` (a prefix, any case), `label:"female vocals"`,
  `label:none`, `-label:balboa`. A label filter's results update when labels change.
- **Stored** in the library database by path (`labels`, `track_labels`, schema upgrade 10), never
  in the files. A label no song carries any more is forgotten.
- Not yet: renaming a label, labels on the queue rows and decks.

### Status: jumps built (2026-10-21)

- **A jump** leaves at the end of one phrase and lands at another, seamlessly: forward skips a
  part (a 5-minute track's third chorus), backward plays one again (stretching a tune to fit a
  dance). Up to two per song, saved by path (`jumps`, schema upgrade 11).
- **Setting one:** right-click the waveform › *Jump from here* (or *from the playhead*, after
  finding the spot in the headphones), then right-click where it lands › *Land the jump here*.
  *Remove jump 1 (1:42.0 → 3:05.0)* in the same menu. Refused with a reason: too near the start or
  end, landing within 2 s of where it leaves, or a third jump.
- **On the waveform:** a marker where it leaves (with an arrow the way it goes) and where it
  lands; an armed forward jump shades the part it skips, a backward one tints the part it repeats.
- **The JUMP key** (over the waveform, shown when the song has jumps): its green light means the
  song will jump. Each jump happens once, then the light goes out; tap to arm again (play a part
  once more) or, while lit, to cancel for this play. Jumps are armed when the song is loaded and
  when it's played again from the top.
- **Seamless:** the audio engine moves the position at the exact sample as the music reaches it
  (a BASS mixtime position sync on the deck's decode stream), not on the screen's tick; a test
  checks there's no quiet moment across a jump. Allowed on air, unlike seeking: it's deliberate.
- **Time left** counts the armed jumps ahead. A forward jump isn't counted as listening for History.

### Planned work

Features, bugs and testing still to do are tracked as [GitHub issues](https://github.com/GemZombie/GZJam/issues),
not here. This file records what was decided and built, and why.

### Status: import from Mixxx built (2026-10-22)

- **Settings › Import › Mixxx.** Finds Mixxx's library where Mixxx keeps it
  (`%LOCALAPPDATA%\Mixxx` on Windows, `~/.mixxx` or the Flatpak's on Linux, Application Support on
  a Mac), or the DJ chooses `mixxxdb.sqlite`. The window shows what would come over, by kind, and
  how many Mixxx songs aren't in GZJam's music folders (and where). Mixxx's database is copied and
  only the copy read: Mixxx is never touched, running or not.
- **Matching:** by path (Mixxx writes forward slashes, also on Windows), else by file name and size
  if one song has them (music that moved since).
- **Ratings:** 4-5 stars become ♥, 1-2 a broken heart, 3 stays unrated. **Crates** become labels.
  **History:** each Mixxx night (its set logs) becomes a session with its songs and times, songs
  GZJam doesn't have included; dated names ("2024-03-14") are dropped, as GZJam shows dates.
  **Locked BPMs** (the DJ confirmed them in Mixxx) become typed BPMs.
- **Only fills gaps:** GZJam's own ratings and typed BPMs stand, labels are added to, and a night
  already imported is skipped, so importing again is safe.
- **Not brought over: intro and outro markers.** Mixxx places them automatically when it
  analyzes a song; GZJam finds where songs start and end itself (and the DJ's own trims stay).
  Hot cues do come over, since cue keys (issue #36, below).
- **Typing a BPM** came with it: the BPM menu (library, queue and deck) has *Type the BPM…*; a typed
  BPM wins over the tag and detection, in the BPM column, on the deck and in `bpm:` searches
  (`manual_bpm`, schema upgrade 12). *Automatic* or a range forgets it.

### Status: import from other players built (2026-10-25, issue #116)

For DJs on MediaMonkey, foobar2000 and most other players (one DJ giving input plays with both,
50-60k songs): a cheap bridge before a full iTunes / Apple Music import (#97).

- **Settings › Import › Playlists.** Pick one or more `.m3u` / `.m3u8` files; each
  becomes a playlist named after its file, in order (`PlaylistFile`, `PlaylistImport`). Absolute
  paths, paths relative to the playlist, and `file://` addresses; `#` lines and web addresses are
  skipped. UTF-8 (with or without a BOM), else the computer's code page (Windows players often
  write plain `.m3u` that way). iTunes' text export (`.txt`, #221) too: UTF-16, tab-separated,
  a header first, each song's path under *Location* (or, from iTunes in another language, the
  column holding paths); a `.txt` that isn't a table is read as an M3U. Songs are matched by path (any case on Windows). A playlist made
  on another computer, or before the music moved (#202), finds its songs by the end of their
  path: the file name and at least its folder, if no other song of GZJam's ends as well
  (`MovedSongs`). Once two songs agree where a folder went (`D:\Music` is now `C:\Music`), the
  rest of it is looked for only there, so a file name in many folders is found and an ending like
  `CD1\01.mp3` isn't taken from another album. GZJam says where it found them. The rest are
  counted, with the folders most of them are in. A name GZJam has already is skipped, so
  importing again adds nothing twice. GZJam asks first, saying what comes over and what doesn't.
- **Settings › Import › Ratings from files.** A one-time import, not part of every scan:
  a dialog reads the files of the unrated songs (four at a time, with progress), shows what they'd
  become, then gives the hearts (`FileRatings`). ID3 `POPM` (0-255: Windows Media Player and
  MediaMonkey write 1 / 64 / 128 / 196 / 255; read in bands, so evenly spread steps work too),
  `TXXX:RATING` / `TXXX:FMPS_Rating`; Vorbis `RATING` (1-5, 0-100 or 0.0-1.0) / `FMPS_RATING`
  (0.0-1.0); WMA `WM/SharedUserRating` (Windows Media Player and MediaMonkey write 1 / 25 / 50 /
  75 / 99). Mapped as the Mixxx import does: 4-5 stars ♥, 1-2 a broken heart, 3 unrated. A song
  rated in GZJam meanwhile keeps its rating. AAC / ALAC: iTunes doesn't write ratings to files.
- Nothing is written to the playlist or music files.

### Status: iTunes / Music as a library source (#97, 1.12, 2026-12-08)

Kept in step with GZJam's library, not a one-time import: Settings › Library › *iTunes library* (`ITunesViewModel`), the file in `AppSettings.ITunesLibraryFile`.

- **On a Mac, Apple's iTunesLibrary framework** (`MusicApp`, setting value `music-app:`): the
  Music app has no *Share Library XML* setting any more (checked 2026-12-08: Settings › Files and
  Advanced list none), only a one-off *Export Library*. Read through libobjc (`objc_msgSend`
  P/Invokes, no native code to build), into `MusicAppItem` / `MusicAppPlaylist`, then
  `ITunesLibrary.FromMusicApp`, the same rules as the file, persistent ids spelled as the file
  spells them (16 hex digits) so a library read either way keeps its playlists. The first read
  asks for Media & Apple Music access (`NSAppleMusicUsageDescription` in Info.plist: without it
  macOS stops the app, so `dotnet run` on a Mac can't use it). Watched through the
  `Music Library.musiclibrary` folder's files, which Music writes on each change; `reloadData`
  on the kept `ITLibrary` for a later read. CI's Mac checks the selectors exist
  (`MissingSelectors`). Tried on macOS 27.2 (2026-12-08): read in 0.1 s, changes picked up within
  seconds. Music's *Favorite* (a star icon since macOS 14) isn't in the framework at all (no
  property or key; checked with the runtime's method list), only the 1-5 Rating, which Music now
  hides by default. `musicFolderLocation` is nil there: `mediaFolderLocation`, else Media.localized
  beside the library. The first look into ~/Music can wait on a permission prompt, so it's off the
  window's thread.
- **Elsewhere, the shared XML file** (`ITunesLibrary`): `iTunes Library.xml` on Windows, or a
  file exported from Music. Streamed with `XmlReader`: a 60k-song library is 100 MB+.
  Only `Track Type` File songs with a `file://` Location; not movies, TV or podcasts. Stars from
  `Rating` (0-100) unless `Rating Computed` (the album's). `Protected` / `.m4p` noted. Playlists
  without `Master`, `Distinguished Kind` (Music, Podcasts, Purchased...) or `Visible` false; a
  `Smart Info` playlist is read as the songs it lists.
- **Stored** by upgrade 39 (only adds): `itunes_songs` by path (stars, plays, last played, BPM,
  protected, and `given_rating` / `given_bpm`), `itunes_playlists` (iTunes' persistent id to a
  GZJam playlist or folder), `itunes_library` (the file's size and time when read, the *iTunes*
  folder). Paths are matched to the library's own spelling (any case on Windows and the Mac).
- **Hearts and BPMs are written into `marks` and `manual_bpm`,** so search, filters and every
  list see them with no change. `given_*` is what GZJam last gave: a later change in iTunes is
  followed only while the DJ's value still equals it, so a heart set or cleared in GZJam stands.
  Off, they stay.
- **Plays are added at read time** (`PlaysColumns`, `PlaysAndLabelsOf`, `played:`), never written to
  `plays`, which would invent nights. "Played tonight" goes by History alone
  (`Track.HistoryLastPlayedUtc`).
- **Playlists are GZJam playlists** in an *iTunes* folder, kept by persistent id from one reading
  to the next (renamed, moved, songs rewritten only if they changed), like a kept server playlist:
  every list, the queue and the menus work as for the DJ's own. `PlaylistInfo.FollowsITunes`
  for the tip and the note when one's changed here. Gone from iTunes: deleted, and a folder once
  it's empty (one holding a playlist of the DJ's stays, as theirs).
- **Read again** at startup if the file changed (size and time), and 5 s after it last changed
  (a `FileSystemWatcher` on the file; iTunes writes it in bursts), on a worker thread, in one
  transaction. Songs outside the music folders: counted, their outermost folders offered as
  music folders, except those in its own Media folder, which are added with no asking. Paths match in either Unicode form (an accent as
  one character or a letter and a mark: the Mac keeps names either way).
- **A source of its own** (`LibrarySource.ITunes`, `LibraryViewModel.ITunes.cs`), named *iTunes*,
  on a Mac too (as DJ programs call Music's library), after My music while it's on. All of it is `Search(onlyITunes: true)`
  (`itunes_songs` joined by path), wherever the songs are. Its tree: "Playlists"
  (`FolderTree.BuildITunesLists`, nodes with `PlaylistId` under `ITunesListsRootId`, opened in
  place as a playlist search), then the music folders inside its Media folder
  (`ITunesViewModel.IsOwnFolder`), marked `IsITunes` and left out of My music like the servers'
  downloads (`NotMyMusic`). Off, the source goes and those folders are My music's again. Its
  playlists stay in the Playlists panel too, as kept server playlists do.
- **Its names** (upgrade 40, only adds: `itunes_songs.title` ... `year`, `named`): XML `Name`,
  `Artist`, `Album`, `Genre`, `Year`; the framework's `title`, `artist.name`, `album.title`,
  `genre`, `year`. `GiveITunesNames` writes them into `tracks` (so search, filters, sort and
  versions see them) only where the file's field is empty, or still what iTunes gave last time
  (`named`'s bits: then it follows iTunes). Run in each sync, wherever
  songs are read from their files again (`UpsertTracks`: a scan, a tag saved), and with
  `forget` when it's turned off, which empties what it gave.
- **Its Grouping and Comments** (#488; upgrade 42, only adds: `itunes_songs.grouping`, `comment`): XML
  `Grouping`, `Comments`; the framework's `grouping`, `comments`. Two more of `NameFields`, given the same
  way, less the comments GZJam takes for junk in files too (`IsJunkComment`). The upgrade forgets the
  read library's time (`modified_utc = 0`), so the next start reads it again even unchanged.
- **The DJ's edits win over all of these,** an emptied one too: `GiveITunesNames` skips a field in
  `tag_edits`. Emptied and written into the file, it stays an edit if iTunes has something there
  (`EditsWritten`), or iTunes' would come straight back; *Use the files' tags* lets it.
- Not done: the Music app on Windows (it may not share an XML file at all); writing anything back.

### Status: About built (2026-10-22)

- **Settings › About:** the version (from the release tag; "-dev" when built locally), who made
  GZJam, the GitHub page, and the list of the software it's built with and their licenses.
  *Full license texts* opens `THIRD-PARTY-NOTICES.txt` in the computer's text viewer.
- `THIRD-PARTY-NOTICES.txt` (repo root) ships beside the program in every package: the list, then
  each license in full, including the notices of what SkiaSharp and .NET carry inside them. A test
  fails if a library is added without being named in its list.

### Status: settings redesigned (2026-10-22)

- **Settings opens over the main screen**, which dims behind it, in a lighter, bluer gray than
  the decks with its own title bar, so it can't be mistaken for part of the set. It's inside the
  main window rather than a window of its own, so it looks the same everywhere (a tiling desktop
  like Hyprland would place a separate window beside GZJam). Music keeps playing. DONE, Escape
  or a tap on the dimmed screen closes it.
- **Sections down the side:** Sound (speaker and headphone outputs, mono, match loudness), Decks
  (four decks, fade-out length, and the two safety choices), Screen (touch mode), Library
  (import from Mixxx) and About (which used to be a window of its own). It reopens where it was
  left; MAIN and CUE at the top open it on Sound.
- **Mono covers the headphones too** (one switch): the DJ hears what the room hears, and a
  headphone worn on one ear misses nothing.
- **Linux output names** say what they are: "Built-in: Headphones / Speakers", "Built-in: HDMI 1",
  "Cable Creation (USB)", from what the kernel reports for any card (USB or not; HDMI, digital or
  analog), never one driver's naming. The sound server's own entry (the same as Default) and
  Intel SOF's second copy of the headphone jack are left out; anything unrecognized keeps ALSA's
  name. The log keeps both names.

### Status: speakers for GZJam alone on Windows (2026-10-22, issue #10)

- **Settings › Sound › Exclusive mode** (Windows only; off by default since 0.9.8, #209: on a DJ's everyday computer it stopped their other music software, with nothing there to say why): the speakers' sound
  card is opened in WASAPI exclusive mode (un4seen's BASSWASAPI, `ExclusiveOutput`), so no
  notification or browser can reach the room while GZJam is open. Linux already gets this by
  opening a chosen card directly.
- Only for an output chosen by name, never *Default* (which follows whatever Windows picks), and
  only the speakers: the headphones stay shared, so the DJ can still hear other things on them.
- The mix runs at the card's own rate: 44.1 kHz where it takes it (most music, no resampling),
  else 48, 96, 88.2 or 192 kHz, with BASSmix resampling the decks. The limiter follows the rate.
- Windows lets an exclusive output take a card even from a program already playing on it, so a
  browser playing can't block GZJam. A card another program holds *exclusively* can't be opened
  at all: GZJam says who has it and the room keeps the output it had.
- A card that won't open alone for another reason (no stereo at those rates) is shared instead,
  with a notice saying so. The log says "(GZJam's alone)" when it is.
- If the card stops by itself (unplugged, or taken by Windows), GZJam opens it again if it's still
  there, else the system default, with a notice, as at startup.
- **The room comes first** (found testing on the move, 2026-10-23): headphones that won't open no
  longer stop the speakers opening (before, both stayed shut and the decks played to nothing);
  the headphones are silent and a notice says why. Speakers that fall back to the system default
  when it's the headphones' own output (a laptop unplugged from its dock and TV) leave the
  headphones off, with a notice, so a preview can't reach the room; that also predates this
  feature. Headphones chosen on the speakers' output on purpose share it rather than being shut
  out by an exclusive speaker output.
- **Unplugged mid-song** (also found on the move): Windows can still list a card just unplugged,
  so GZJam reopens the speakers only if they actually open; otherwise it goes to the system
  default, as above, and says so. When neither the new speakers nor the old ones open, the
  headphones carry on rather than going quiet with them. An exclusive output that runs dry because
  it's been unplugged counts as lost at once, not as a dropout.
- Tested on real devices on Windows (`ExclusiveOutputTests`), using a device that isn't the
  computer's default; they skip on CI machines, which have no sound cards.

### Status: songs played from memory (2026-11-10, issue #346)

- A deck and the headphone preview play the song file from memory (`SongCache`, native memory the
  garbage collector never touches): BASS read more of a playing file from the disk on its audio
  thread, so a drive spinning down, an antivirus scan or a sync tool locking the file could stop
  the music. Read whole when loaded, nothing the deck plays touches the disk; the deck plays on
  even if the file is deleted (`SongCacheTests`).
- **Read ahead** on a low-priority thread: the top two songs of the queue (auto-play's next), and
  the first songs of a drag as it starts, so loading them doesn't wait for the disk either. Six
  are kept besides those playing; a file changed since (size or time) is read again.
- Files over 300 MB (an hour-long mix) play from disk as before. A server's song not yet
  downloaded isn't a file, and isn't read ahead.
- **Moving a song just read:** reading a file makes Windows' antivirus scan it, and while it does,
  the file can't be moved ("being used by another process"). Under load the full test suite hit
  it moving queued songs to a folder. Moving and deleting song files (Organize, keeping a server's
  songs) now try again for up to 2 s while a file is in use (`BusyFile`), which a DJ's computer,
  with its own antivirus, indexer or backup, may need anyway.
- **Opened off the window's thread** (issue #361): a song the DJ loads (dropped, double-clicked,
  a deck key, a server's song arriving) is read, checked and opened through its tempo stream on a
  background thread (`Deck.Open` → `OpenedSong`), with its trim, EQ, jumps and cues read from the
  library; only putting it on the deck (`Deck.Load(OpenedSong)`) runs on the window's thread. A song
  on a sleeping drive no longer freezes the screen while it's read. Once it's ready the deck is
  looked at again: a newer load or an eject wins, and a deck that went on air meanwhile isn't
  replaced unless Settings › Load into playing deck is *Allow* (`DeckLoadTests`). The log says
  how long each song took to open. Auto-play still loads on its tick, since it needs the deck ready
  at once; its songs are the top of the queue, read ahead already, so only the opening is left
  there. The MP4 check (#224) reads a song from memory when it's been read, not the disk again.

### Status: covers and lyrics go along with moved songs (2026-12-27, issue #333)

- **One rule, in `GZJam.Library`** (`GoingAlong`), run after the songs of a move or copy have arrived:
  Organize music, the queue's move to a folder and GZCrate's filing by tags (#332) use it.
- **With a song:** `.lrc`, `.txt`, `.cue` and pictures with its name (`Song.lrc` or `Song.mp3.lrc`), even
  while other songs stay. If the song got a number there, so do they.
- **With the last song out of a folder:** pictures named `cover`, `folder` or `front`, and Windows Media
  Player's (`AlbumArtSmall`, `AlbumArt_{…}`). Any other picture could be anything (a photo on the Desktop
  beside a song), so it stays.
- **Not among other albums:** a folder's cover shows on every song in it with no picture of its own, so
  it goes only if the other songs there are of the same album. Otherwise it stays, its folder too, and
  the status line says so.
- **Empty folders** go, and the ones above them left empty by that, but never a music folder, a drive, a
  USB stick, a link, or the computer's own places (Desktop, Downloads…). `desktop.ini`, `Thumbs.db` and
  `.DS_Store` count as nothing. A side of Organize that was in one goes up to the first folder still there.
- **Undo** moves the songs back first, which makes their folders again, then the files whose songs are back.

### Status: extra protection against crackles (2026-10-23, issue #25)

- **Settings › Sound › Extra protection against crackles** (off by default): every output's buffers
  about three times as long (BASS's playback buffer 200 → 600 ms, the device buffer on Linux and
  Windows' shared output, the exclusive speakers 150 → 400 ms). One switch rather than numbers: a
  DJ can't be expected to know buffer sizes, and a wrong one causes what it's meant to fix.
  GZJam doesn't beatmatch or scratch, so a little delay costs little. Turning it on reopens the
  outputs (a short gap), since a device's buffer is set when it's opened.
- The exclusive speakers' normal buffer went from 100 to 150 ms for everyone: cheap insurance.

### Status: four levels of protection against crackles (2026-11-10, issue #347)

- **Settings › Sound › Buffer size** is a choice of four, not a switch, and the
  default is the new one in between. Still levels rather than numbers, for the reason above.

  | Level | BASS playback buffer | Device buffer (Linux, Windows shared) | Exclusive speakers |
  | --- | --- | --- | --- |
  | Low (the old "off") | 200 ms | the system's | 150 ms |
  | **Normal** (default) | 350 ms | 2 × the system's, at least 80 ms | 250 ms |
  | High (the old "on") | 600 ms | 3 × the system's, at least 120 ms | 400 ms |
  | Highest | 1000 ms | 4 × the system's, at least 200 ms | 600 ms |

- Settings from before keep what they had: the switch on is High; off is Normal, since it was
  the old default rather than a choice. The old switch isn't saved again.
- The system's device buffer is read once per run, before GZJam first changes it: BASS keeps one
  for the whole process, and a second audio engine (tests make many) built on the first one's
  choice until the device wouldn't open.
- A dropout in the log says which level is set, and that a higher one may help (#345).
- **Dropouts are logged:** the exclusive speakers' buffer is checked about 30 times a second, and
  an empty one is noted in the activity log (at most every 10 s), with a hint to try the switch.
  *Replaced in 1.7 (#345), below.*

### Status: every dropout in the log (2026-11-10, issue #345)

- At Hot Jam on 2026-11-09, 3-4 stutters in 40 minutes left nothing in the log: the check above
  only worked for exclusive speakers, and only when a tick happened to catch the buffer empty.
- **Now:** each tick compares how far the speakers' mix has played (BASS's position) with how
  much time has passed (`DropoutWatch`). They stay within a millisecond of each other; when the
  buffer runs dry the position stands still, and the difference steps up by the gap and stays
  there. So every dropout is found and measured, shared or exclusive, even when GZJam itself was
  held up and its ticks came late. Measured on Windows: holding up the audio thread for 400 ms
  against the 200 ms buffer left the position 222 ms behind, and the log said 222 ms.
- A gap is logged once it's been over for half a second (a card being unplugged stops the sound
  too, and counts as lost, not as a dropout): *Speakers: the sound stopped for 222 ms (a
  dropout)*, with how long GZJam had just stopped to tidy its memory (.NET garbage collection,
  the cause in #343) if it had. Pauses of 100 ms or more are logged on their own too, heard or
  not, and closing says how many dropouts there were. Every 10 minutes the log says how much
  memory GZJam uses: at Hot Jam it reached a gigabyte over four hours, and nothing tried since
  (browsing, a first scan and analysis of 12,700 songs, 30 songs loaded onto the decks) makes it
  grow past 200 MB, so the log is to show when it does.
- **Not a sound card starting (#521):** just opened, its position stands still until it plays, and on
  a cold start it can jump ahead and stand still again, up to 190 ms behind in all. That was logged as
  a dropout in 7 of 65 openings on one PC. The watch now counts from when the position has kept pace
  with the clock for 100 ms, or from a second after it first moved, so a card that stutters from the
  start is still logged. One that never starts still counts as lost after 2 s (#353).
- Tested on the computer's real speakers, shared (`SpeakerDropoutTests`, skipped on CI), and
  with the readings BASS gave (`DropoutWatchTests`).
- **Windows default warning:** when the speakers GZJam has to itself are also Windows' default
  output, Settings › Sound says other programs may refuse to play (YouTube did, in testing) and
  how to avoid it: make another output Windows' default.

### Status: the audio thread runs no .NET (2026-11-10, issue #344)

- **Why:** BASS mixes on its own thread, and called back into .NET there for GZJam's own
  processing: each output's volume, mono, limiter and meter (`OutputBus`), each deck's meter, and
  the deck's jumps (a mixtime sync). A .NET garbage collection stops every thread that runs .NET
  code, so the audio thread waited for each one, and a long one (400-500 ms at Hot Jam, #343) let
  the buffer run dry.
- **Now:** all of it is a small C library, `native/gzjam_dsp.c` (`NativeDsp` in GZJam.Audio), and
  BASS calls it directly. The state each callback works on is native memory GZJam allocates and
  passes as BASS's `user` pointer: the window's thread writes the volume and mono and takes the
  peaks (an atomic exchange for 0); the audio thread raises them with compare-and-swap. A jump
  calls `BASS_ChannelSetPosition` through a pointer GZJam looks up, so the library doesn't link to
  BASS; the deck sees the jump on its next update and reports it.
- The limiter is the same as before, sample for sample: instant attack, 300 ms release, a ceiling
  of 0.99. BASS's own effects were tried first (BASS_FX_VOLUME, BFX_MIX, BFX_COMPRESSOR2): the
  compressor works on the average level, not peaks, so two loud decks blended reached 1.34, over
  full scale. Not good enough for a limiter.
- **Builds:** the libraries are kept in `lib/bass/<platform>` beside BASS's own and copied with
  them (`Bass.targets`), so building GZJam needs no C compiler. `native/build.cmd` (Windows: no C
  runtime and no Windows libraries, 3.5 KB, needs only `cl.exe`), `native/build.sh` (macOS:
  Intel and Apple Silicon in one; Linux: no C library, so any glibc; x64 or arm64, as the machine
  is), and the Native workflow, which builds all four when the C file changes. `gz_version` guards against an old library.
- **Tested:** `MemoryPauseTests` plays a deck (a jump armed) on the real speakers, shared, while
  full compacting collections of a 12-million-object heap stop .NET for up to 0.5 s. On the old
  code the sound stopped for 1.4 s; now there are no gaps. It's skipped where the pauses come out
  shorter than the buffer (fast computers), and on CI (no sound card). Every limiter, meter and
  jump test passes unchanged.
- Everything else BASS runs is native already: decoding, tempo, EQ, the mixers and the exclusive
  output (BASSWASAPI feeds from the mixer itself).

### Status: the Raspberry Pi 5, Linux on 64-bit ARM (#617, 2.0)

A DJ asked whether GZJam runs on a Raspberry Pi 5. .NET 10, Avalonia, SQLite and SkiaSharp all
support Linux on 64-bit ARM, and un4seen publishes every BASS add-on GZJam and GZCrate use for it.

- **Libraries:** `lib/bass/linux-arm64` and `lib/bass/rip/linux-arm64`, from un4seen's Linux
  packages (their `libs/aarch64`). `Bass.targets` takes them for `-r linux-arm64`, and for a
  build with no RID on an ARM Linux machine. `libgzjam_dsp.so` is built for ARM by `native/build.sh`
  on an ARM machine (the Native workflow's `ubuntu-24.04-arm` job): it uses no C library there
  either.
- **Packages:** the Release workflow packs on `ubuntu-24.04-arm` too: the same .deb, .rpm, Arch
  package and .tar.gz, named `-linux-arm64` (`package.sh`'s fourth argument; nFPM's `ARCH`).
- **Tests:** CI runs the whole suite on `ubuntu-24.04-arm` once merged and in runs by hand, as
  it does macOS; pull requests stay on Linux and Windows. `tools/deploy-linux.sh` builds for the
  machine's processor, so it puts a test build on a Pi as on any Linux machine.
- **To check on a real Pi:** hours of playing through PipeWire with a library scan and analysis
  running, the screen with four decks and waveforms, touch mode on the official touchscreen, and
  a USB sound card for the headphones (the Pi 5 has no analog output). Analysis of a big library
  takes longer than on a laptop; it runs in the background.
- Supported as macOS 12 is: built and tested by CI each release, played on by hand now and then.

### Status: fades and the crossfader carried by the sound (2026-11-10, issue #359)

- **Why:** fade-outs, the crossfader's glide and the end of a song were stepped by the window's
  33 ms timer. Busy for a moment, the window held a fade halfway (then it dropped or cut), left the
  room between two decks, let a song play on past the end the DJ set, and skipped auto-play's limit
  altogether after a freeze over a second (it only fired if the playhead moved less than a second
  between ticks).
- **Fades:** a deck's fade-out is a gain stage on its own sound (`gz_fade_dsp` in
  `native/gzjam_dsp.c`, on the tempo stream after the EQ and evening out, before it's split for
  the speakers, headphones and booth), timed in frames as the music is decoded. FADE OUT asks for
  one; the song starts its own with mixtime position syncs (`gz_fade_sync`) at the end of its music
  (a 5 ms stop, or the song's own fade, #267) and at auto-play's limit (#98). The deck sees the fade
  begin and end on its next update, and pauses once it's silent; a late update only delays the
  pause, never the silence. A fade asked for while one is under way takes the quicker of the two.
  `Remaining` reads how far the sound has got. A deck's meter now shows its fade going down.
- **The crossfader:** a glide (the 300 ms switch, auto-play's slide through the gap) still moves
  with each tick along the equal-power curve, and each tick also has BASS slide every deck's volumes
  on to where the glide is going (`MixEngine.CrossfadeToward`, `BASS_ChannelSlideAttribute`, on
  BASS's own thread). Setting a volume stops a slide, so moving the fader by hand takes over.
- **Still on the tick:** auto-play's next song starting after the gap (a late tick lengthens the
  silence, it never cuts music), and noticing the end of the file (the sound has stopped by then).
- **Tests:** `MixEngineTests` render audio with no updates at all and check a fade, an end point
  and auto-play's limit fall silent where they should, a song already past the limit plays on, and
  the crossfader reaches its target with the app held up. Fade tests now play the music through,
  rather than move a clock.
- **Library version 2** (`gz_version`): built for every platform by the Native workflow.

### Status: shared speakers unplugged mid-song (2026-11-10, issue #353)

- **Found** while testing for #343: GZJam played on a shared USB card ("Speakers (Cable
  Creation)"), the default way since #209. The card dropped out of Windows, twice in an hour.
  GZJam went silent and stayed so for 12 minutes, the deck still shown ON AIR and playing, its
  clock frozen, and nothing in the log: only exclusive speakers were watched, and the dropout
  watch (#345) reports a gap only once it's over.
- **Now** the speakers count as lost, shared or exclusive, when any of these says so
  (`MixEngine.Update`):
  - BASS says the device stopped (`BASS_ACTIVE_PAUSED_DEVICE`, as for the headphones, #72);
  - an exclusive output reports it, as before;
  - the sound has been gone for 2 s (`MixEngine.SpeakersGoneAfter`), whatever the reason: the
    dropout watch now says how long the current silence has lasted (`DropoutWatch.Silent`). The
    mixers run non-stop, so a play position standing still always means no sound. This one
    doesn't depend on how each system reports a card going.
- The app does what it did for exclusive speakers: opens them again if they're still listed, else
  the system default, never the headphones' own output, with a notice. The log says how long
  there was no sound. Speakers that go quiet again within 10 s of being opened again (Windows
  can still list a card just unplugged) aren't tried a second time.
- Switching back by itself when the card is plugged in again: #338, below.
- **Tested:** offline, with a stand-in for BASS's "device stopped"; on the real speakers, shared,
  with the audio thread held up for 4 s (found lost after 2.0-2.5 s of silence, and not logged as
  a dropout); and the dropout watch with a position that stops for good.

### Status: the speakers come back by themselves (2026-11-10, issue #338)

- **Any time MAIN is on a fallback** (the saved output wasn't there at startup, or was lost during
  the night, #353), GZJam looks for the saved one every 2 s (`LookForSavedSpeakers`, by name and
  driver: `AudioEngine.FindDevice`), as the headphones and booth already were (#72).
- **Never under a song:** it switches only while no deck is on air (`DeckViewModel.IsOnAir`). With
  one on air, a notice says so once ("… is plugged in. The speakers switch to it when nothing is
  playing.") and it switches at the next quiet moment, which with auto-play is the gap between
  songs. Then "Speakers are back on …". The headphones and booth come back as saved, so
  headphones a fallback turned off (they'd have played in the room) are on again, and a saved
  split is split again.
- **The saved choice survives the fallback:** a change of outputs in Settings while on a fallback
  (the headphones, the booth, the split) no longer saves the fallback as MAIN; only choosing MAIN
  does (`SavesMain`). Settings › Sound lists the saved speakers first, *(not plugged in)*, as
  MAIN's choice, so picking the fallback from the list is a real change: the way to stay on it.
- A card that's listed but dead (Windows can list one just unplugged): if it's lost again within
  10 s of switching back, GZJam goes straight to the fallback, and doesn't try again for 30 s.
- **Tested:** the decision (`DecideSpeakersBack`: nothing, wait, or switch), the saving rule, and
  the Settings list; the switch itself needs real devices (TESTING.md › Unplugging).

### Status: asking before closing mid-set (2026-10-23, issue #28)

- Closing GZJam (the close button, Alt+F4, Cmd+Q) while the room is hearing a deck asks
  "Stop the music and close GZJam?", naming the deck and song. *Keep playing* is the default:
  Enter and Escape choose it, so a reflex keypress can't quit. *Close GZJam* is red, the room's color.
- Only the room counts (the DJ's decision): music only in the headphones (the preview, or a cued
  deck off air) closes straight away, as does an idle GZJam.
- Never when the computer is shutting down (`WindowCloseReason.OSShutdown`), so GZJam doesn't hold
  that up. The activity log notes each question and the answer.

### Status: one bar at the top (2026-10-22, issue #32)

- The maintainer's suggestion, after djay Pro. GZJam's top bar (the GZ mark, clock, background
  progress, MAIN and CUE, settings) is also the window's title bar on Windows and macOS
  (`MainWindow.TitleBar.cs`): 44 px instead of the system's 32 px plus GZJam's own 72, about 50 px
  more for the decks and library. Touch mode makes it 54 px, and the title bar follows.
- The bar is marked as the title bar for Windows' hit-testing, so its empty space moves the window
  and a double-click maximizes; every key in it is marked as a key.
- **Windows:** Avalonia 12 would draw Windows' title bar itself, the window's title included,
  over the left of the bar, so the decorations are border-only and GZJam draws and handles
  minimize, maximize (restore when maximized) and close in Windows' style. First tried marking
  them as Windows' own buttons: Windows recognized them (and would show snap layouts on hover) but
  with border-only decorations neither it nor Avalonia acted on a click, so they did nothing (the
  maintainer found it). Snap layouts on hover would need Windows' messages handled directly; drag
  to a screen edge and Win+Z still snap. Checked by asking a real window (WM_NCHITTEST) about each
  spot. When maximized, the window's off-screen edge is kept clear of the bar.
- **macOS:** the bar leaves room on the left for the window's own buttons. Not yet seen on a Mac
  (issue #18).
- **Linux** keeps the system's title bar where there is one; tiling desktops like Hyprland have none.
  For those, Settings has **QUIT GZJAM** at the bottom of its side column (issue #55), on every
  platform and every section: out of the way of the decks, and it asks first while the room hears
  a deck, like any other close.

### Status: a level meter on each deck (2026-10-23, issue #2)

- A slim LED column on each deck, in the frame's padding along the edge nearest the mixer (Decks
  1 and 3 on the right, 2 and 4 on the left), so it takes no room from the deck's controls; half
  height with four decks. One column (the louder side), no scale: the speakers' meter has that.
- Measured like a mixer's channel meter: after the deck's gain (loudness matching and the DJ's)
  and EQ, before the crossfader. A deck the room can't hear still shows its level, which is the
  point when cueing. A DSP on the deck's split to the speakers' mix (`Deck.TakePeak`), where BASS
  hasn't yet applied the crossfader's volume. Same segments and colors as the speakers' meter;
  the top (red) light is the limiter's ceiling, so a deck lighting it would make the speakers'
  limiter work at full crossfader.

### Status: nothing moves as a deck starts or goes on air (2026-10-23, issue #34)

- The maintainer noticed things resizing as a deck went live. Measured: the ON AIR / OFF AIR line
  only appeared while playing, so starting a deck pushed its title down 14 px and shrank the
  waveform by 10; with four decks the title jumped about 60 px sideways, then 3 back on air.
- The line now always keeps its space (blank until the deck plays), and with four decks has a
  fixed width. `LayoutStabilityTests` records where every visible control is, plays a deck and puts
  it on air, and fails if anything moved except the play key's icon and the words themselves.

### Status: cue keys (2026-10-23, issue #1)

- **The ask:** jump somewhere *now*, at a moment the DJ chooses (on a long track, wait for the end
  of a phrase and go to the outro). Jumps fire by themselves where they were set; this is the key
  for the moment itself. The maintainer chose numbered keys (over one key that goes to the next
  marked point) and allowed them on air, like jumps.
- **Marking:** the waveform's menu › *Cue N here* / *Cue N at the playhead* (N: the lowest free
  number, 1 to 4), *Remove cue N*. Two cues within a second of each other are refused. Saved by
  path (`cues`, schema upgrade 15); a removed cue's number is free again, the others keep theirs.
- **Going there:** a key per cue over the bottom left of the waveform (the JUMP key is top right),
  and a flag with the number on the waveform, in the jumps' blue (both are things the DJ set).
  Tapping one seeks at once, playing or paused, on air or not; seeking by the waveform stays locked
  on air. Not snapped to the beat: GZJam knows a song's BPM but not where its beats fall, so the
  tap is the timing. A test checks the room hears no quiet moment as it goes.
- **Touch:** keys 40 x 44 px, 8 apart, acting on release (sliding off cancels). A four-deck
  waveform is 24 px at its shortest, too short for them, so four decks have *Go to cue N* in the
  deck's ⋯ menu instead (the maintainer expects touch to be used mostly with two decks). The JUMP
  key, 32 px in touch mode, made a four-deck waveform (and its deck) taller; it's now 16 px there.
- **From Mixxx** (issue #36): Settings › Import › Mixxx › *Hot cues*. Mixxx's hot cues 1 to 4
  (it numbers them from 0, and has up to 36) become cues 1 to 4, numbers kept, for songs with no
  cues in GZJam; higher ones are counted in the dialog and left behind. Not saved loops, the main
  cue point, or the intro and outro markers. Mixxx stores where a cue is in samples of both
  channels (`CueDAO`: `FramePos::toEngineSamplePos`), so seconds = position / 2 / the song's
  sample rate.

### Status: phones mix (2026-10-23, issue #3)

- **The ask:** while previewing a song in the headphones, keep one ear on what the dancers hear,
  with a knob to balance the two (a DJ mixer's cue/master knob). Before, the only way was to cue
  the live deck too, at the same level as the preview.
- **PHONES MIX**, a small crossfader under MAIN and PHONES (CUE at the left, MAIN at the right; its
  cap's line amber, the headphones' color). At CUE, where it starts, the headphones are as before:
  the cued decks and the preview. At MAIN, what the room hears and nothing else. At the center,
  both at full; between, one turned down as the other comes up. Saved in the settings.
- **How:** no new audio path. Each deck's headphone feed is set to the louder of "cued" and "as
  much as the room hears of it" (the crossfader, the deck's level, a fade-out), each scaled by the
  phones mix; a deck that's both cued and on air isn't doubled. The preview is cued, so the room
  side turns it down. The PHONES fader still sets the overall level.
- **Height:** the mixer grew by the fader's row (two decks: 268 to 297 px; touch: 280 to 337) and
  the decks with it. With four decks the upper decks took all of the extra height, and in touch
  mode they already did (issue #37): the two rows now share it equally, and a test checks the
  decks are level with each other and with the mixer in all four layouts.

### Status: a close-up waveform (2026-10-23, issue #14)

- **The ask:** find a spot precisely (a phrase end for a cue or a jump, the end of applause for a
  start point). On the whole-song view a pixel is a fifth of a second, and a fingertip ±4 s.
- **Two decks: always both** (the maintainer's choice over a ZOOM key): the close-up takes the top
  two thirds of the waveform, the whole song the bottom third, in the same space, so the deck is
  no taller. The playhead stays in the middle and the music scrolls past it; the whole song shows a
  box around what the close-up covers. Cue keys sit on the close-up, the JUMP key at its top right.
- **Four decks:** the waveform is 24-48 px, too short for both, so it's the whole song, and the
  mouse wheel or a pinch on it zooms that deck in (the close-up in its place); out past the widest,
  back to the whole song.
- **Detail:** the stored overview has 1,000 slices a song, about 0.2 s each. The close-up needs
  10 ms, which for a whole library would be about a gigabyte, so it's worked out when a song is
  loaded (`TrackAnalyzer.Detail`, a second decode of that file, well under a second) and not
  stored; until then the close-up stretches the overview.
- **Zoom:** 2 to 30 seconds across, 8 to start with; the mouse wheel (25% a notch) or a pinch.
  The same on every deck, remembered (`CloseUpSeconds`).
- **Moving through the song:** off air, dragging moves it like a record (the playhead goes the
  other way), and a mouse click goes to that spot; a finger has to drag, so a tap can't move the
  song. On air it's locked, like the whole-song view, and says why. Right-click or long-press: the
  waveform's menu, with "here" where it was pressed.
- **Nothing grows:** the hint, the "Analyzing…" label and the JUMP key sit in an `OverlayPanel`,
  which lays them over the waveform without asking for room. Before, the analyzing label (27 px)
  and a hint made a 24 px four-deck waveform, and so its deck, taller while they showed: a test
  checks a hint no longer does.
- Next: dragging the start, end, jump and cue markers on it (issue #12, below).

### Status: dragging markers (2026-10-23, issue #12)

- **What drags:** the start and end (where shown: away from the file's edges, or set by hand),
  either end of each jump, and each cue, on both the close-up and the whole song. Not a jump
  still waiting for where it lands.
- **Grabbing:** a press within 5 px of a marker by mouse, 14 px by finger or pen, grabs the
  nearest (`MarkerGrab`); anywhere else does what it did (the whole song seeks, the close-up drags
  the song). Over a marker the mouse pointer shows sideways arrows. It moves once dragged 4 px;
  a press on a marker without dragging is a press there like anywhere else (a seek, a click on the
  close-up, or, on air, why it's locked).
- **While dragging,** the control draws the marker where the pointer is; on the close-up while
  playing, a marker held still stays under the finger as the music moves on. Let go: the deck is
  asked to move it (`DeckViewModel.MoveMarker`), to the millisecond as it's saved. The same checks
  as setting it from the menu apply (the start before the end, a jump at least 2 s long and clear of
  the ends, a cue not within 1 s of another, on air the end not before what's playing); refused,
  it goes back and the hint says why. A jump keeps its armed state; a cue keeps its number.
- **On air too:** moving a point changes nothing the room hears until the music gets there, so
  markers aren't locked like seeking is.
- **The start, followed:** a deck waiting at its start (cued up, paused) moves with it when it's
  dragged earlier as well as later; mid-song, the deck stays where it is.

### Status: tap tempo (2026-10-23, issue #11)

- **Where:** on a deck only (BPM menu › *Tap tempo…*, from the BPM under the deck, the readout's
  BPM menu or, with four decks, the ⋯ menu): tapping along needs the song playing. Not in the
  library or queue menus.
- **On the deck, not a window** (the maintainer's choice over a small dialog): a panel over that
  deck's waveform, in an `OverlayPanel` so the deck stays its size, with a TAP pad, the BPM, how
  many taps and whether they're steady, SET and CANCEL. The other decks and the mixer carry on, so
  a DJ can tap a song cued in the headphones mid-set. Four decks: all on one line.
- **Tapping:** the pad counts on the press (`ClickMode=Press`), by finger, mouse, or Space/Enter
  while it has the focus (it takes it on opening). Each tap lights the pad. Escape or CANCEL puts it
  away unchanged; loading or ejecting a song does too.
- **The BPM** (`TapTempo`): the least-squares line through every tap since the last pause, so one
  tap off barely moves it. Shown from 4 taps; "steady" from 8, when the taps are on average within
  8% of a beat of the line (about 20 ms at 260 BPM). A 2 s gap (or a tap out of order) starts again.
- **Tempo:** the DJ taps what they hear, so the deck's tempo change is taken out (tapped ÷ (1 +
  tempo%)); with the tempo changed, the panel says what they're hearing too. Rounded to 0.1 BPM.
- **SET** saves it as the song's typed BPM (`SetManualBpm`: GZJam's database, never the file), so
  the BPM menu then shows "Typed: …", and the activity log notes the taps and tempo.

### Status: labels on the decks and queue, and renaming (2026-10-23, issue #13)

- **Shown:** the same gray chips as the library's (`LabelChips`): on a deck after the artist (four
  decks: after the artist on the title line), and on a queue row after the artist (a size smaller
  there, so a row with labels is no taller: a test checks). `PriorityRow` lays them out: the title
  or artist takes the room it needs, the chips go straight after it in what's left, cut off at the
  edge, and aren't shown at all with less than 24 px. Nothing grows or moves.
- **Renaming:** Labels › *Rename a label* › each label (with its count), from right-clicking songs
  or the Label button by the search; it asks for the new name, starting with the old one. Renamed
  on every song (`LibraryDatabase.RenameLabel`), and on every copy on screen (library, queue,
  decks); a `label:` search for it follows the new name. A change of case only respells it.
- **Two become one:** renaming to another label's name (any case) puts both sets of songs under
  that label, with its spelling, and says so. The dialog warns before. It can't be undone.
- Not followed: a `-label:` exclusion in the search. A Mixxx crate imported again comes back under
  its old name, since GZJam only reads Mixxx's database.

### Status: how near `~bpm:` reaches (2026-10-23, issue #7)

- **A setting:** Settings › Library › *BPM range*, ±1% to ±20% (8% to start with, as far as the
  tempo slider goes), remembered (`NearBpmPercent`). It's how far `~bpm:` reaches either side,
  so the BPM button's *Near Deck N* choices follow it too. Changing it redoes a `~bpm:` search.
- **Typed, for one search:** `~bpm:140/5` (or `/5%`), up to 50%. `~bpm:140/` while still typing
  uses the setting meanwhile rather than dropping the filter.
- Passed to `LibraryDatabase.Search(..., nearBpm)` as a fraction; the library holds no setting.

### Status: a library from a newer GZJam (2026-10-24, issue #67)

Going back to an older GZJam after a newer one (or a test build) had upgraded the library made it
close as it started, without a word in the window or the log: `CreateSchema` threw "from a newer
version", and the startup screen's error path rethrew it unlogged.

- **Said, not silent:** before the startup screen, `LibraryDatabase.CheckCanOpen` reads the
  library's upgrade number (read-only). If this GZJam can't read it, a window says so (*Get the
  newest GZJam* opens the releases page; *Quit*), the log records why, and nothing is opened or
  changed. Any other failure while starting is logged too.
- **Fewer lockouts:** most upgrades only add (a table, a column with a default), which an older
  GZJam reads fine. Upgrade 19 adds `schema_compat (oldest_reader)`: the oldest GZJam (by
  upgrade count) that can read the library, raised only by an upgrade older ones can't live
  with (`LibraryDatabase.OldestReader`, 19 for now). A GZJam opening a newer library whose
  `oldest_reader` it meets opens it as it is, without touching its upgrade number. GZJam 0.6
  and before don't know the table and still refuse any newer library.

### Status: playlists (2026-10-24, issue #6)

Asked for in the Mixxx DJ's review; built because DJs newer to it will want to plan a set before
the night, whether or not labels and the queue are enough for experienced ones. Labels say what
a song is (no order, searchable); a playlist is a plan (ordered, by name); the queue is tonight's
live list, which a playlist feeds and which can be saved as one.

- **Where:** a PLAYLISTS section under the folder tree (*+ New*), a flat list in alphabetical
  order with song counts; no folders of playlists yet. A playlist is opened in the song list
  instead of a folder (one or the other), shown in its order with its number before each title,
  under a bar with its name, length, how many were played tonight, *Add to queue* and ⋯
  (Rename…, Delete…), and how many are missing. Search filters within it; played tonight gets its
  check, as everywhere. The open
  playlist is remembered (`OpenPlaylist`).
- **Adding:** drag songs onto a playlist's name (it lights as a target), or the songs' menu ›
  *Add to playlist* › a name or *New playlist…*. A song can be in a playlist twice: each entry is
  its own row (`Track.PlaylistEntryId`), so marks and "played tonight" reach every copy.
- **Reordering and removing:** drag rows within the open playlist (a line shows where); not while
  a search filters it. Delete or *Remove from playlist* takes the entry out; the file and its
  library entry are untouched.
- **Playing it:** *Add to queue* appends the whole playlist, never replacing the queue; *Add to
  queue from here* the rest from a song on. It's a plan, not a record: no progress of its own
  beyond songs played tonight being checked; History is the record. Missing songs stay behind.
- **Saving:** the queue's menu › *Save queue as playlist…*, and History's ⋯ › *Save as playlist…*
  (the night in the order it was played).
- **To a server (#303):** a playlist's menu › *Send to* (`createPlaylist`, then `updatePlaylist` 100
  songs at a time, each call's song IDs being in its address) and *Share a link…* (`createShare`).
  A file's song on the server comes from `server_songs`; `server_sent_playlists` (upgrade 33)
  remembers the playlist made there, so sending again updates it.
- **Data:** `playlists` and `playlist_entries` (upgrade 18), entries by path, numbered from 0,
  renumbered on every change. Names are unique ignoring case; a taken name gets a number
  ("Saturday 2"), so playlists are never merged.
- **Songs from anywhere** (#237, asked for by a DJ whose curated collection is his music folder,
  with many other files all over): a playlist holds any song. Dropped from the file manager or
  another player, or imported, a song outside the music folders joins the playlist, not the
  library: it isn't in searches or the folder tree. It's listed with its own tags, read from the
  file and kept in memory until the file changes (`LibraryDatabase.OutsideEntries`), and with the
  DJ's marks, kept by path as for any song; its analysis counts if it's for the file as it is. A
  song whose file is gone (moved or deleted outside the music folders, or on an unplugged drive)
  stays, by its file name, missing (`Track.IsMissing`), and comes back when the file does.
  Searched, a playlist looks through its library songs (the others have no indexed tags).
  *Show in folder tree* is grayed out for an outside song. The playlist's count is every entry.
- **Importing** (M3U, iTunes text): a listed song that's on this computer, where the playlist
  says, comes along even outside the music folders (`PlaylistImport.OutsideSongs`); only songs not
  on this computer are left out. The confirm says which.
- **Mixxx import:** the DJ's own Mixxx playlists (`Playlists.hidden = 0`: not Auto DJ's queue,
  nor History) come over in their order, songs GZJam doesn't have left out; a name GZJam already
  has is skipped, so importing again adds nothing twice.
- **Not yet:** folders of playlists; dragging a playlist's rows while it's sorted by a column (it
  opens in its own order); export as M3U.

### Status: the gap, the end of a song, and the dividers (2026-10-24, issues #61, #62, #60)

From the maintainer's test on the small Linux touch laptop: in auto-play the gap between songs
felt as if GZJam had stopped, and the panel dividers were hard to find by finger.

- **The gap (#61):** when the song the room hears finishes, auto-play glides the crossfader to
  the next deck's side over the gap (`MixerViewModel.GlideTo`, the same glide as the 1 and 2
  keys, at the gap's length), so it finishes as the next deck starts. Before, it jumped at the
  end. The next deck's status line (where ON AIR goes) shows *STARTS IN n*, its red light
  blinking twice a second (`DeckViewModel.StartsIn`). Grabbing the crossfader during the gap
  stops the glide, and auto-play then leaves it where the DJ put it; the song still starts.
  Turning auto-play off in the gap clears the countdown.
- **The end of a song (#62):** as on CDJs, the big readout (whatever it shows) blinks slowly,
  dimmed for half of each second, in the last 30 s of the song the room hears, to
  `Deck.Remaining` (which counts the trim, the tempo and armed jumps). Only on air; no color
  change. Could become a setting if it's found distracting.
- **The dividers (#60):** a short grip in the middle of each 12 px gap (taller in touch mode), and
  in touch mode the splitter reaches 8 px into the panels either side (above them), so a finger
  needn't land in the gap.
### Status: smoother close-up when zoomed in tight (2026-10-24, issue #46)

- **Measured first** (`GZJam.DevTools clock`, playing silently on the default output): a deck's
  reported position moves in 20 and 40 ms steps (now and then 80), each report on average 8 to
  17 ms off a steady line. The close-up added a tenth of each report's error at once, so at the
  tightest zoom (2 s across, about 4.4 px a frame) single frames moved up to 2 px more or less
  than they should: the choppiness.
- **Now** each report's error counts for at most 30 ms, and the correction is shown over about
  0.15 s rather than in one frame. Fed the same real reports at 60 frames a second, the worst
  frame went from 0.5 to 2.3 px off steady to about 0.07 to 0.4 px, and the playhead stays as
  close to the music (worst 2 to 4 ms). Gentler still (smaller corrections, or nudging the speed
  instead) was smoother but drifted up to 100 ms from the music, so no.
- **Blending:** zoomed in so far that a bar is shorter than a 10 ms slice, a bar takes a blend of
  the two slices either side of its middle, rather than neighboring bars repeating one slice.
- **Not done:** snapping bars to whole pixels. At 175% the strip moves about 7.6 screen pixels a
  frame, so snapping would alternate 7 and 8, the very unevenness being removed.

### Status: evening out and a movable mid (2026-10-24, issues #5 and #4)

Both asked for by the Mixxx DJ, and both kept in the EQ panel, set once per recording like the
rest of it.

- **EVEN** (`TrackEq.Even`, 0 to 100 in steps of 5): a fader after GAIN, set apart by a divider
  since it isn't in dB. A BASS_FX compressor (`BFX_COMPRESSOR2`) on the deck's stream after the
  EQ, so the room and headphones hear it alike; at 0 it's taken out altogether, so off is
  exactly as before.
  - It works around the song's own measured loudness (`Deck.Evening`), so one setting suits a
    quiet transfer and a loud one: threshold from 3 dB under the integrated loudness (the
    compressor's average sits about there) down to 20 dB under at 100, ratio 1:1 to 4:1, attack
    30 ms (a drum or horn keeps its attack), release 400 ms (no pumping). Before the song is
    measured it assumes -16 LUFS, put right when analysis finishes.
  - Make-up gain gives back 60% of what it takes from the typical level, so quiet passages come
    up and loudness matching (measured on the song as it is) roughly holds; GAIN covers the rest.
  - In the test, a tone with passages 20 dB apart ends up 6.9 dB apart at 100.
- **The mid band's frequency** (`TrackEq.MidHz`): ◀ ▶ under the MID fader step through the
  third-octave centers from 200 Hz to 5 kHz (a graphic EQ's bands), so it's precise and works by
  touch; the frequency shows in the accent color when moved, and tapping it goes back to 1 kHz.
  Moving it alone counts as EQ set (the chip lights), so it's saved.
- Saved in the `eq` table (upgrade 17: `mid_hz`, `even`). *Flat* resets all of it.

### Status: album art (2026-10-23, issue #44)

- **Where:** decks (64 px in the corner, before the title and artist; 24 px with four decks),
  queue rows (30 px), and a library Art column (22 px), hidden to start with. The deck's square
  is always there, so nothing moves when a picture appears. No picture (or no song): a dim record
  in the deck's color (neutral gray in the queue and library); never a made-up picture, a blurred
  background or colors taken from the art.
- **Which picture** (`AlbumArtFinder`): the file's own (the front cover if marked, else the
  first), since it can differ per song; else the folder's `cover.*`, `folder.*`, `front.*` (also
  within a longer name like "Album - Front.jpg"), else its only image that isn't plainly the back,
  disc or inlay. jpg, png, webp. Read only; nothing is downloaded.
- **Small copies** (`AlbumArtCache`): 128 px wide PNGs in the data folder's `art/`, named by a
  hash of the source picture, so an album's songs share one. The `art` table (upgrade 16) records
  each song's picture or none, valid while the file, its folder's modified time (a cover added
  later) and `AlbumArtFinder.Version` are unchanged. Found when first shown, newest request first,
  on one below-normal thread, rather than in a pass over the library: on `C:\music` (1,000 songs)
  finding takes about 1 ms a song and a small copy about 2 ms, and 88% have a picture (55% in the
  file, 34% in the folder). Up to 300 pictures stay in memory. `GZJam.DevTools art <folder>`
  measures a library.
- **The deck's number moved for it:** the colored number square and the art were two squares
  competing for one corner. The number is still needed (Load to Deck N, the mixer's 1/2 and 1+3
  / 2+4 keys, auto-play's "Next: Deck 2", History), so it's printed above the title as `DECK 1`
  in the deck's color, like a label on hardware, with ON AIR beside it. Four decks: just the
  number before the art, and ON AIR's kept space at the end of the line, before EQ, rather than
  a gap between the number and the art.
- **Settings:** `SeenColumns` makes a column added later start hidden in settings saved before it
  existed, once; after that `HiddenColumns` holds the DJ's choice.
- **Not yet:** a bigger picture on hover or tap.

### Status: a booth (monitor) output (2026-10-24, issue #8)

- **The ask:** a third output for a monitor speaker at the DJ table, for big rooms where the
  speakers face away from the DJ. Mixxx, djay Pro and VirtualDJ have one in software; with
  rekordbox it's usually the controller's own BOOTH jack. In a laptop setup GZJam is the mixer, so
  the booth has to come from GZJam.
- **What it plays:** what the room hears, after the crossfader, at its own volume: never the
  headphones' preview or a cued deck. Mono with the speakers and headphones (one switch). Its own
  limiter, like every output; no meter.
- **Where:** Settings › Sound › Booth output (None by default), with *Booth volume* (−/+ in steps of 5,
  shown in dB like the faders) once one is chosen. Not a fader on the mixer: it's set for the room
  at the start of the night, and the mixer strip has no room for a third fader. A BOOTH chip joins
  MAIN and CUE in the top bar only once a booth is chosen (amber while it isn't connected).
- **Rules:** like the headphones, the booth never falls back to another output, and a booth that
  won't open never stops the speakers opening (`MixEngine.BoothRefusal`, said in a notice). A
  booth on the speakers' or headphones' own output isn't opened: it would play the room twice
  over, or into the headphones; Settings goes back to None. A saved booth that isn't connected at
  startup is kept for next time, with a notice.
- **How:** each deck gets a third split stream into a booth bus, at the same level as its feed to
  the speakers. All three splits start together with each song, so two sound cards' clocks can
  only drift apart within one song (tens of milliseconds at most), not over a night. Another
  output of the speakers' own sound card shares its clock and doesn't drift at all.
- **Not yet:** a delay for the booth, to line it up with the room's speakers far away; wait for a
  DJ to ask.

### Status: speakers and headphones from one output (2026-10-24, issue #15)

- **The ask:** a laptop (or later a tablet) with one output, and no USB interface: the speakers
  in mono on its left channel and the headphones on its right, through a splitter cable (a "DJ
  splitter": one stereo plug to two mono sockets), as djay does.
- **Where:** a switch of its own in Settings › Sound, *Split output*,
  between Speakers and Headphones, saying what to plug in. On, the Speakers row says the room is
  the left side, and the Headphones row shows "The right side of the speakers' output" in place
  of its list; a notice says the same. (0.7.0 had it as an entry in the Headphones list, which a
  DJ testing it couldn't find or make sense of: nothing on the Speakers side mentioned it, and
  the top bar's ", left" was trimmed off a long name.) The top bar puts the side first, "Left · …"
  and "Right · …", so trimming can't hide it. The speakers' own output isn't offered whole for the
  headphones: that would put them in the room. Moving the speakers to the headphones' own output
  turns the headphones off, with a notice, rather than splitting by surprise. Turning the switch
  off leaves the headphones off until chosen.
- **How:** the speakers and headphones each keep their own mixer, volume, limiter and meter (as
  decoding mixers), then both go into one mixer on the device, each summed to mono on its own
  side (`MixEngine.Split`, a BASSmix matrix). Saved as headphones on the speakers' own output, so
  it comes back at startup, and after an unplug like the speakers. It can be GZJam's alone on
  Windows like any speaker output.
- **Mono:** both sides are always mono in this mode, whatever the Mono switch says.

### Status: songs from the file manager (2026-10-24, issue #99)

- **The ask:** play a file that isn't in the library (a song a dancer brings on a USB stick, one
  in Downloads) without adding a music folder. BallroomDJ 4 calls these external requests; the
  DJ wanted it before 1.0.
- **What it does:** drag files from Explorer, Finder or a Linux file manager onto the window.
  One song goes on a deck; any number of songs, and whole folders (their songs in path order,
  other files left out quietly), go into the queue where the line shows. The deck and queue
  light up as for a drag from the library, and a deck won't take several. A dropped file that
  isn't a song says so.
- **Library or not:** a file in the library comes as the library's song, with its marks; one
  outside is read from its tags and plays like any other (analysis, History), without joining the
  library. Its marks are kept by path as usual, so they show if its folder is added later.
- **How:** the system's drag and drop (Avalonia `DragDrop`, files as `IStorageItem`s with local
  paths), on all three systems; GZJam's own drags stay in-app. Tags are read off the UI thread
  (`MainWindowViewModel.TracksFromFiles`, `LibraryDatabase.TrackForFile`).
- **Onto a playlist** (#229, asked for by a DJ): files and folders dropped on a playlist's name
  go at its end, and into the open playlist where the line shows, lit up as for a drag from the
  library. A playlist lists only the library's songs (its song list joins the library), so a
  song from outside the music folders, or not scanned yet, is left out, saying so ("a playlist
  holds songs from your music folders"). The usual "already in this playlist" notice, with Undo.

### Status: a microphone or line input (#121, 2.0)

- **For a laptop plugged straight into a PA.** Off unless one is chosen (Settings › Sound). Then the mixer has a
  latching MIC key with a red light and a level, and Ctrl/Cmd+T does the same (Cmd+M is the Mac's own).
  Beside compact decks the key is at the end of MAIN, where the limit light was (that goes under it); with
  hidden decks it's in the top bar, so a live microphone is never out of sight. MIC isn't remembered: it's off when GZJam
  starts, and when the input goes. One that comes back is ready, and off.
- **Not through the mix.** That's kept 350 ms ahead at Normal, 1 s at Highest, so that nothing the computer does is
  heard. A voice that late can't be talked over. It has a stream of its own on each output, with no buffer but the
  device's: on Windows straight to WASAPI (shared, event driven, 20 ms), as BASS's device buffer is 80 ms at
  Normal; elsewhere through BASS with `BASS_ATTRIB_BUFFER` 0. Measured on a Windows laptop from what Windows
  plays: 157 ms through BASS at Normal, about 95 straight to WASAPI, whatever the buffer size, of which some
  20 are the measuring. The microphone's own side adds about 10.
- **Native all the way** (`gz_mic_record`, `gz_mic_stream`, library version 4): BASS's recording thread writes a ring, and
  each output reads it, with no locks and no .NET (#344). 10 ms are kept waiting, and 5 more each time it runs
  out, up to 60. The input's clock and the output's are never quite the same, so it's read 0.2% faster or slower
  when too much or too little is left over. After a hold-up it goes on from the newest sound.
- **The music's dip** (−6, −12 or −18 dB) is on the mixes' playback volume, which BASS applies as they're played, so
  it's as quick as the voice: down in 120 ms, back in 800. With the speakers and headphones split from one output, the
  speakers' side is itself mixed ahead, so there the dip comes a buffer later.
- **Never over full scale:** the microphone's limiter allows only what the dipped music at its loudest leaves.
- **Exclusive mode is held off** while an input is chosen: nothing can be added to that output late. Settings says so.
- **Mono, no EQ and never in the headphones.** Both sides of a stereo input are averaged, so a microphone on
  input 1 of a sound card is 6 dB down: the level goes to +12 dB.
- The input is open all the time it's chosen, so MIC works at once and the bar shows it's alive. Opening is off the
  window's thread, and one that isn't there is tried every 2 seconds.

### Status: starting over, and a library that says what it's doing (2026-10-24)

- **Seen on the first real Mac** (Intel, macOS 15.7, 12,850 songs on the Desktop): after a folder
  was first added, the library stayed empty (the folder didn't expand, the list showed no songs)
  while analysis worked through all of them; a restart showed everything. Not reproduced over SSH
  in a separate data folder, four ways (startup scan into an emptied library, with a remembered
  selection, removing and adding the folder again, a fresh start with the Desktop permission
  reset). The log said nothing about scans, so there was nothing to go on (#18).
- **Logging:** each scan (start, first time or not, songs found and to read, the result and how
  long it took, any error, now including unexpected ones), the folder tree each time it's rebuilt,
  and each list GZJam itself asks for (startup, a scan filling in or finishing, a folder removed):
  how many songs, how long, and whether a newer search replaced it. Typing isn't logged.
- **Start over** (Settings › Library): asks first, never while the room hears music. GZJam
  closes, leaving a `start-over` marker, and opens itself again; the next start moves
  `library.db` (with its `-wal`/`-shm`) and the `art` folder into `previous libraries/library
  <date time>` before opening anything, and forgets the selected folder and playlist. Settings
  stay. Done at the next start rather than while running, so nothing has the library open.
  Restoring one is by hand for now (backup and restore, #84, will cover it).
- **Mac menu bar:** the application's `Name` is GZJam (it showed Avalonia's default).

### Status: saying when a new version is out (2026-10-24)

- **At startup,** in the background after the outputs open, one request to
  `api.github.com/repos/GemZombie/GZJam/releases/latest` (`UpdateCheck`), with a 10 s timeout. It
  sends GZJam's version as the User-Agent and nothing else; offline, slow, rate-limited or an odd
  answer, it says nothing (the log notes why). GitHub's "latest" leaves out drafts and
  pre-releases, and they're refused again if they come back anyway.
- **Newer:** by version numbers; a build made here (`0.8.0-dev`) counts as older than 0.8.0.
- **The line** sits in the top bar's middle, where short notices go (a notice takes the spot while
  it lasts): "GZJam 0.9.0 is out. What's new · Download", the link opening the release page.
  Gone for the session the first time a deck plays to the room, and an answer that arrives later
  says nothing; it isn't a dismissal, so the next start says it again.
- **Closing it** remembers the version (`DismissedVersion` in the settings); only a later one is
  mentioned.
- **Settings › About › Check for updates,** on by default. Off, GitHub isn't
  asked, and a line on screen goes. GZJam never downloads or installs anything itself.
- **Check now** (Settings › About, under the switch): asks GitHub straight away, even with the
  switch off (the DJ asked), and says what it found beside the button: "GZJam 0.9.0 is out." with
  the same link, "GZJam 0.7.3 is the newest version.", or that GitHub couldn't be reached. A
  version dismissed from the top bar is still shown here; nothing appears in the top bar.

### Status: headphones and booth unplugged during a night (#72, 2026-10-25)

- **Noticed** from the playback tick (`MixEngine.Update` → `WatchTableOutputs`): BASS reports a
  shared output whose device stopped by itself as "device paused" (`BASS_ACTIVE_PAUSED_DEVICE`,
  e.g. a USB card disconnected). Headphones and booth only; split headphones ride on the speakers'
  output, which has its own watch. Raised once (`OutputUnplugged`).
- **Quiet meanwhile:** nothing is moved. The decks' feeds to that output are split streams; BASS
  drops a lagging split's data rather than hold the others up, so the room plays on.
- **Back:** every 2 s, once the device is listed again (`AudioEngine.FindDevice`, by name and
  driver), `BASS_Start` on it; if that doesn't bring it back, or it came back as another device,
  the output is opened afresh (`MixEngine.Reopen`), moving only that output's feeds (and the
  preview) to the new mixer, at the same volume. The speakers aren't touched. `OutputBack`.
- **Still the choice meanwhile:** Settings lists only what's plugged in, so it shows the headphones
  as None; changing the speakers or booth meanwhile keeps them (`MixEngine.WaitingFor`), and
  headphones or a booth that won't open at a change of outputs are waited for the same way. Trying
  again never waits on a busy Linux card (that would freeze the screen; see `AudioEngine.BusyWait`).
- **On screen:** a notice each way ("Headphones unplugged. They'll come back by themselves when
  plugged in." / "Headphones are back."), and the top bar's CUE (or BOOTH) chip says *Unplugged*
  with an amber light meanwhile. Logged with the device's name.
- **Headphones on Default** (Settings › Sound): a warning, since Default follows the computer's own
  choice and the computer may move it anywhere when they're unplugged. Choose them by name.
- **Not covered:** a laptop whose jack shares one output with its built-in speakers (common with
  Realtek): the sound chip switches between them by itself, invisible to GZJam. (Speakers on a
  shared output weren't watched for unplugging either, until #353.)
- **Untested on hardware so far:** whether Windows, macOS and Linux all report "device paused"; the
  checklist (docs/TESTING.md › Unplugging) covers it.

### Status: a tap during a screen freeze is still a tap (#81, 2026-10-25)

- **The problem:** in two-tap mode, holding play for 0.6 s pauses an on-air deck, timed by a clock
  started on the press. If the UI thread froze during a quick tap, the timer's callback could run
  before the release was handled, and the tap paused the room.
- **First, the timer waits its turn:** its callback is posted below input priority, so a release
  already waiting after a freeze is handled first and cancels it (where the platform tells
  Avalonia about pending input).
- **Then, the input's own times** (`PlayHold`): the press's and release's `Timestamp`s are the
  system's, from when they happened. If the timer paused but the release came less than 0.6 s
  after the press, it was a tap: the pause is undone at once (`DeckViewModel.UndoHoldPause`, on
  from the same spot, logged), and the click then asks for the second tap as usual. Both happen in
  the same catch-up after the freeze, so the gap is milliseconds.
- **Tests:** headless input is stamped when it's sent, so a test can't fake a freeze; the decision
  is tested on its own (`PlayHoldTests`), and the undo on a playing deck.

### Status: the night comes back after a crash (#96, 2026-10-25)

- **Kept** in `night.json` beside the library (`NightState`): the queue's songs by file, in order;
  each deck's song, position, tempo and cue button; whether auto-play was on; and whether GZJam
  closed normally. Written from the playback tick (`MainWindowViewModel.KeepNight`) within a second
  of a change (the decks are compared, since they report changes every tick), and every 5 s while
  a deck plays, for its position. Written in the background, each after the last, crash-safely: a
  temporary file flushed to the disk, then swapped in.
- **Closing normally** (`CloseNight`, as GZJam exits) writes it once more, marked so, and waits
  for it. A crash, a forced quit or the power going leaves the last one, marked as running.
- **At the next start** (`RestoreNightAsync`), before anything is written: after a crash, the queue
  and the decks come back, paused where they were (`DeckViewModel.Restore`: never playing by
  itself; a position before the song's start is left at the start), with a 12 s notice, "GZJam
  didn't close normally: the queue and decks are back as they were, paused.", and "Auto-play is off
  until you turn it on." if it was on. After a normal close, the queue and the decks too (#117,
  2026-10-25; at first the queue alone, but in use empty decks felt like losing something), each
  deck at the start of its song (one played to its end or halfway isn't left there), with its
  tempo and cue button, and a short notice: "The decks and queue from last time are back (5 songs
  queued)." Files are read off the UI thread, as for dropped files; a song that's gone since is left out with a note, and its
  path logged. A deck loaded meanwhile isn't replaced; restored songs go before anything queued
  meanwhile.
- **Starting over** with an empty library moves `night.json` aside with the library.
- **Tests** run GZJam twice on one data folder: a "crash" (no normal close), a normal close, and a
  song deleted in between.

### Status: songs moved between music folders, and the queue and decks following (#87, 2026-10-25)

- **Between music folders:** each folder is scanned on its own, in either order, so the scanner
  (`LibraryScanner.PairWithOtherFolders`) remembers, for the session, what's gone from one folder
  and what's new in another, unmatched, and pairs them as `FindMoves` does within a folder (size
  and modified time; the file name where several match). The first folder scanned counts the song
  as removed (or added); the second counts the move and carries the marks over. A song's marks
  are kept by path even after it's gone, so the move finds them. Moved from a folder and back,
  or copied, isn't a move.
- **The queue and the decks follow:** a scan reports its moves (`ScanResult.Moves`, old path to
  new); `LibraryViewModel.SongsMoved` swaps the queue's entries for the song at its new path, and
  a deck's song (`DeckViewModel.FollowMove`) without loading it again, so a playing deck plays on
  (Windows lets a file BASS has open be renamed). The night (#96) is kept with the new paths.

### Status: backing up and restoring the library (#84, 2026-10-25)

- **A backup** (`LibraryBackup`) is one `.gzjam` file, a zip: `library.db`, a consistent copy
  made while GZJam runs (`LibraryDatabase.BackUpTo`, SQLite's `VACUUM INTO`); `settings.json`;
  and `backup.json`, what it holds (when, which GZJam, songs, songs with marks, playlists,
  nights, music folders). Everything is in it, waveforms and analysis too, so a restore needs
  nothing worked out again: a 12,687-song library (76 MB) makes a 47 MB backup in about 2 s.
  Album art copies and the music files aren't in it. Written whole or not at all.
- **Back up** (Settings › Library): a save dialog, the work in the background, a notice, and
  "Last backed up …" under the button (`AppSettings.LastBackupUtc`).
- **Restore:** an open dialog; refused while the room hears music; the backup's own description
  in the question ("Restore this backup?", with *Restore*). Then it's unpacked into `restore`
  beside the library and checked (a newer GZJam's is refused with the version it needs, a damaged
  one too), and GZJam closes and opens again, as starting over does. At the next start, before
  the settings are read (`App.RestoreIfAsked`), the library, its art and the night are moved to
  `previous libraries/library <date> (before restoring a backup)` with the settings, and the
  backup's library and settings take their place. A notice says which backup is back.
- **Automatic copies:** once the library has started, if none was made today, one goes to
  `backups` beside the library, in the background; the last five are kept. Off in tests.
  GZCrate makes the same copy before its first change of a session (#76), and changes nothing
  if it can't (the code is shared, in `GZJam.Library/LibraryBackupFile.cs`).
- **Not yet:** restoring on a computer where the music lives somewhere else (everything is kept by
  path), #112.

## Decided against

- **Streaming from Spotify (or Apple Music, TIDAL, Beatport).** DJ streaming is only available to
  partner companies (rekordbox, Serato, djay since September 2025); Spotify's public developer
  policy forbids mixing/segueing its content, and its audio can't be routed through our mixer.
  A playlist-matching feature (Spotify playlists → tracks in the local library) was possible but
  isn't useful without streaming. Revisit only if the streaming landscape changes.

## Open questions

- What worked well in BPM Studio that should carry over?

### Status: compact decks (#128, 2026-10-26)

A DJ trying GZJam on a laptop saw 6 songs in the library and 5 in the queue (Mixxx shows them 24, and
29 with its decks shrunk), and would switch back and forth during a night.

- **Switching:** the top bar's arrows key (beside the gear), Ctrl/Cmd+D, the grip under the mixer
  (drag up 16 px: compact; down: full; a tap switches), and Settings › Decks › *Compact decks*.
  Remembered (`AppSettings.CompactDecks`).
- **Two decks:** the four-deck compact layout (half height: 130 px instead of the ~297 px row).
  The mixer is held to the decks' height (`MaxHeight`, set from their measured height once laid
  out, since four decks and touch mode need more): its faders shorten, the meter leaves out scale
  labels that would collide, PHONES MIX is hidden (it still applies), and the 1 and 2 keys sit
  either side of the crossfader on one row, narrower, so it keeps about 90 px.
- **Four decks:** compact decks also leave out their waveforms (`DeckView.IsMini`): about 90 px
  each, 188 px a side.
- Nothing on a deck moves when it starts or goes on air, compact or not (the layout test covers all
  four combinations). A drag instead of a continuous height: two sizes that each look right, rather
  than a deck squeezed to any height.


### Status: MAIN and PHONES volume from the keyboard (#132, 2026-10-26)

- **Ctrl+↑ / Ctrl+↓** (Cmd on macOS) turns MAIN up or down by 2 on the slider's 0-100 (about
  0.3 dB near the top, more lower down: the sliders' audio taper), and with **Shift**, PHONES. Held,
  the key repeats; a step never jumps enough to blast the room.
- Taken ahead of the lists and the search box (a tunneling handler on the window), so they work
  from anywhere, the search box too, as they type nothing. Plain arrows still move through the lists
  and from the search box into the results.
- The sliders' tooltips name their keys. Customizing keys is #135.

### Status: keys for the decks, the crossfader and auto-play (#132, 0.9.2)

- All Ctrl (Cmd on macOS), in one tunneling handler (`MainWindow.DeckKeys.cs`), so none fires
  while typing and all work from the search box:
  - **Ctrl+1..4** (number row or keypad): the deck's play button (`TogglePlayCommand`), so the
    two-tap rule on air applies.
  - **Ctrl+Shift+1..4**: its CUE.
  - **Ctrl+Alt+1..4**: load the selected song. From the queue if keyboard focus is in it (the
    song leaves the queue, as from its menu), else the library's selection; one song only, or a
    notice. Through `LoadToDeckAsync`, so loading over a playing deck is blocked or asked as set.
    Not in a text box: Ctrl+Alt is AltGr there, which types characters on many layouts.
  - **Ctrl+← / →**: the crossfader's 1 / 2 keys (a glide). Not in a text box, where they move by word.
  - **Ctrl+P**: auto-play on or off, or a notice when there's nothing to play.
- Decks beyond those on screen are ignored. Fade out has no key: one keypress ending the song the
  room hears was judged too easy to hit.
- The play, CUE, crossfader and AUTO-PLAY tooltips name their keys (`Shortcuts.Command`).

### Status: a key for Settings (#166, 0.9.3)

- **Ctrl+,** (Cmd+, on macOS, its standard Settings key; many Windows and Linux apps use Ctrl+,
  too) and **Ctrl+O** (O for Options: a DJ asked for it, and nothing in GZJam opens files). Either
  opens Settings, and again closes it, as Escape does. Only the plain key, no Shift or Alt.
- Not Ctrl+S, which a DJ also suggested: it means "save" nearly everywhere, and pressing it from
  habit shouldn't put a panel over the night.
- In `MainWindow.OnKeyDown` with Ctrl+D and Ctrl+F; the gear's tooltip names both keys.

### Status: the on-air bar shows how far into the song (#165, 0.9.3)

- The red bar along the top of the deck on air (`Controls/AirBar.cs`) fills left to right: played
  in full red, the rest at 30%, so the whole bar still reads as "on air" at the start of a song.
  Full decks; hidden off air, as before. Not on compact decks since 1.10 (#469, a tester's note):
  the waveform right under it shows the same (`DeckView`, wrapped in a `full-only` panel, since the
  bar's own `IsVisible` is bound).
- `DeckViewModel.AirProgress` measures in real time from the trim start to where the time left
  ends: played / (played + `Deck.Remaining`), the played part divided by the speed. So tempo, armed
  jumps and an auto-play fade count as the readout counts them, and the bar is full at -0:00.

### Status: more room for playlists (#163, 0.9.3)

- A DJ with one music folder and every album straight inside it plays from the whole library or a
  playlist, never an album's folder, so the tree was wasted room and the playlists were held to
  220 px (about eight rows).
- **Fold:** an arrow beside LIBRARY (`LibraryViewModel.AreFoldersFolded`, saved as
  `AppSettings.FoldersFolded`). Folded, every folder closes and the tree's row is only as tall as
  the music folders; the playlists' row takes the rest. Opening any folder (its arrow, or *Show in
  folder*) unfolds; unfolding by the arrow opens the music folders again, as at the first start.
- **Grip:** on the playlists' top edge, like the decks' grip. Dragging sets the list's most height
  (`AppSettings.PlaylistsHeight`, 220 to start with), from 60 px (two rows) up to leaving the
  folders 70 px; clamped again as the window changes size. A short list stays as short as its
  playlists. Hidden while folded, where there's nothing to share.

### Status: hiding the decks (#164, 0.9.3)

- One step past compact decks (`AppSettings.DecksHidden`, remembered): the decks and mixer
  (`DecksRow`) give way to one line under the top bar (`AirLine`), and the library and queue take
  the rest. Unhiding brings them back as they were, compact or not.
- **Keys:** Ctrl+Shift+D (Cmd on macOS) hides and shows. Ctrl+D, the top bar's decks key and a tap
  on the grip bring hidden decks back. (The top bar's three-way switch and the grip's two steps in
  one drag came with #171.)
- **The line** (`AirLineViewModel`, refreshed every tick): *now* is the deck on air (the
  crossfader's side first, in a blend), else the loaded deck on the crossfader's side, ready to
  start. It shows that deck's play key (its `TogglePlayCommand`, so the two-tap rule and its hint
  apply; no press-and-hold here), DECK n and ON AIR, title and artist, any hint, the time left
  (always time left, whatever the deck's readout shows; it blinks in the last 30 seconds) and a
  full-width on-air bar (#165). *Next* is another loaded deck (one off air first), else the first
  song in the queue. Colored by the deck shown.
- Not shown: the mixer's meter and faders (MAIN and PHONES keep their keys). Hiding pauses
  nothing, and the decks' views stay alive underneath.

### Status: a deck-size switch (#171, 0.9.3)

- Hidden decks (#164) could only be reached by Ctrl+Shift+D or the grip from compact decks: not
  findable. The top bar's one decks key became a three-key switch (`DeckSizeSwitch`): full,
  compact, hidden, the size now a raised, lit key; one click reaches any size. Tooltips name
  Ctrl/Cmd+D and Ctrl/Cmd+Shift+D. `MainWindowViewModel.DeckSize` over the two saved booleans:
  hidden keeps whether they were compact, so the keys bring them back as they were.
- Settings › Decks: *Deck size* (Full, Compact, Hidden: one line) in place of the compact switch.
- The grip follows the finger in one drag: 16 px a step, 76 px two (full to hidden, or back).

### Status: side panels fold into a strip (#173, 0.9.3)

- The library and queue panels could be dragged to nothing, leaving a divider at the window's
  edge; in full screen on a touch laptop the system takes swipes from there, so the panel was hard
  to get back.
- Now a panel let go narrower than 120 px folds into a 34 px strip (`LibraryStrip`, `QueueStrip`):
  the panel's name sideways and an arrow, the whole strip one tap target that opens it to its width
  from before. Each panel's header has an arrow that folds it. Folded, the divider is hidden.
- `AppSettings.LibraryPanelWidth`/`QueuePanelWidth` (kept between 120 and 560 px) and
  `LibraryPanelFolded`/`QueuePanelFolded` are remembered; before, widths reset at each start.
- In `MainWindow.Panes.cs`.

### Status: the queue takes the room in the middle (#178, 0.9.4)

- A DJ's request: some nights are spent reordering a long queue (100 songs), adding from the
  library only now and then, as in Mixxx, whose queue is as tall as its playlist view. The queue
  panel could be folded for the song list, but not the other way round.
- **Ctrl+L** (Cmd+L), or `QueueWideButton` beside the queue's fold arrow (a divider with an arrow
  to the left, turned round once wide), swaps which side has the room. Wide, the queue's column is
  the stretching one and the song list keeps a width of its own (420 px to start, never under
  240); otherwise as before.
- Each way keeps its own divider: `AppSettings.QueuePanelWidth` as before, and
  `WideSongListWidth` for the wide queue. `QueueWide` is remembered too.
- Folding a wide queue gives the song list the room (wide is cleared); Ctrl+L with the queue folded
  opens it wide.
- In `MainWindow.Panes.cs`. More columns in a wide queue are #131.

### Status: choosing what the queue shows (#131, 0.9.4)

- A DJ's request (2026-10-25): the library's columns can be chosen, the queue's couldn't. With a
  wide queue (#178) there's room for more.
- The queue's menu › *Show* (`QueueColumnsMenu`, filled as it opens) ticks parts on and off:
  album art, ♥, energy, labels, album, genre, year, played, BPM, time. Title and artist always.
- Album (140 px, trimmed), genre (80), year and played are new, in their own group before the icons;
  they start off (`AppSettings.HiddenQueueColumns`). Off parts are hidden by `hide-<name>` classes on
  `QueueList` and styles in AppStyles, so the row template stays one template.
- The title keeps at least 90 px, however much is shown.
- In `MainWindow.QueueColumns.cs`.

### Status: the Time column in view (#379, 1.8)

- A DJ couldn't find song length in the library. It was there, as Time, but last: on a laptop with
  the default columns it was squeezed to 20 px at the right edge, and as it can't be hidden it
  wasn't in the column menu.
- **Time is after Artist** (`MainWindow.axaml`). The column menu lists the columns in the list's
  order, with Title, Artist and Time (`FixedColumns`) ticked, grayed, "Always shown".
- **The number columns are narrower** so moving Time up didn't push Played off instead: Year and
  BPM 58 (were 72), Time 60 (76), Energy 64 (84), Played 70 (86). On a 1366 × 768 screen every
  default column fits, none narrower than 56 px (`ColumnsTests`). Library column widths aren't
  saved, so nothing to carry over.

### Status: when each file arrived, in Files (#383, 1.8)

- A DJ drops new music into a folder and curates it later, newest first, as File Explorer's date
  sort lets him. Files (#318) had no date.
- **Added**, after Time, in Files only (`LibraryViewModel.IsFilesShowing`; not a playlist): "Today
  8:42 PM", "Yesterday 6:10 PM", then the computer's short date and time (`Format.Added`). Listed in
  the column menu while it shows, grayed (it can't be hidden there).
- **The file's created date** (`FileSources.ArrivedUtc`, `Track.AddedUtc`, read with the folder's
  listing and never stored). A copy, download or unzip sets it to that moment; the modified date
  keeps the original's, so a 2019 file copied in today would sort as 2019. Where a drive keeps no
  created date, .NET gives the older of the modified and changed times on Linux; a missing date
  (before 1980) falls back to the modified one. A stick song read in already arrived when the
  stick's file did.
- **macOS, not yet as Finder:** a Finder copy keeps the original's created date (and setting a
  file's modified date earlier moves its created date back too), so Added can show an older date
  there. Finder's own *Date Added* is a separate attribute (`ATTR_CMN_ADDEDTIME`, read with
  `getattrlist`): a follow-up if Mac DJs use this. Windows (the DJ who asked) and downloads
  anywhere are right.
- **The first click sorts newest first** (`DataGrid.Sorting`, handled for Added), the next oldest
  first. Leaving Files takes a sort by Added away with the column, so My music isn't left in an
  order nobody chose.

### Status: moving songs into My music, from Files (#384, 1.8)

- A DJ curates a drop folder: previews each song and keeps the good ones. *Add to my music* only
  copied, so keepers and rejects stayed mixed in the drop folder, and each keeper took its space
  twice.
- **The dialog asks, from Files only** (`AddPlaceViewModel.Move`, `MoveChoice`): *Move them, out of
  where they are now*, remembered (`AppSettings.AddToMyMusicMove`). Off to start with, so nothing
  changes for a DJ who doesn't choose it. Not asked for a server's songs, or the queue's songs
  sent to a folder.
- **A USB stick's songs are only copied:** the choice shows grayed, saying why, and what was
  chosen for the computer's files is kept.
- **How** (`FilesViewModel.MoveIn`): on one drive a rename (`BusyFile.Move`, waiting out a virus
  scanner); across drives copied whole, its size checked, then the original removed; if it can't
  be removed, the copy goes and the original stays (whole in one place or the other). The very
  same file there already (byte for byte): the original goes. Another file of that name: a number.
- **Afterwards:** hearts, cues and plays move with it (`MoveSongFiles`); the queue and decks follow
  (`LibraryViewModel.FollowMoves`), so a song playing keeps playing from memory (#346) and is
  under its new place. Only songs move: anything else in the folder, and the folders themselves,
  stay.

### Status: the song list keeps its sort (#376, 1.8)

- A DJ moving over from Mixxx: sorting the library by BPM, opening a playlist and coming back lost
  the sort, every time (opening a playlist cleared it, so the playlist showed in its own order).
- **Whose sort** (`LibraryViewModel.SortKey`): each playlist its own (`playlist:12`), and My
  music, Servers and Files one each, shared by their folders and kept through a search.
- **Remembered** in settings (`AppSettings.ListSorts`: the column, by its sort path or `tag:` and
  a tag's key, and the direction). A list with none is in its own order. A deleted playlist takes
  its sort with it (on deleting, and when the settings are saved).
- **Clicks** (`MainWindow.Sorting.cs`, handling the grid's `Sorting` itself): ascending,
  descending, then off, back to the list's own order. Added (#383) goes newest first, then oldest,
  then off. The grid's sort is set directly, with the column's comparer for a tag's column.
- **A sorted playlist can't be reordered by dragging** (`CanReorderPlaylist` is false while
  `IsSorted`): a drop between two rows means nothing when the rows aren't in the playlist's order.
- Tests: `ListSortAppTests` (the library through a playlist, a folder and a search; each playlist
  its own; a restart; the third click; a deleted playlist), and the Added column in `FilesAppTests`.

### Status: one clear selection (#377, 1.8)

- Several things looked selected at once (the open folder, a song in the library, a song in the
  queue), and the song list's selection was faint (18%), so a glance didn't say what Enter, Space
  or Ctrl+Alt+1 would act on.
- **The active list** (`MainWindow.Selection.cs`, the `active` class): the queue, History, the
  folders, the playlists or the sources while the keyboard is in them, and otherwise the song list,
  the search box included. The same rule the keys already used (`LoadSelectedOnto`,
  `ShowSelectedSongInfo`). Organize music: the side the keyboard is in, the left otherwise.
- **Brushes** (`App.axaml`): `SelectionActiveBrush` (the accent at 38%), `SelectionInactiveBrush`
  (10%, the selection kept for going back), their hover steps, `RowHoverBrush` (white at 6%,
  lighter than either) and `PlaceHoverBrush`. Styles last in `AppStyles.axaml`, so they win over
  the lists' own: the song list's row background (`Rectangle#BackgroundRectangle`), and the item
  presenter of the queue, History and Organize's rows.
- **A place, not a selection:** the open folder, playlist or source has no fill, an inset accent
  bar at its left edge (`BoxShadow`, so nothing shifts) and its name in the accent color; a fill
  only while the keyboard is in that list.
- Tests: `SelectionAppTests` (the strong and faint fills moving with the keyboard, the search box
  counting as the song list, hover lighter than a selection, the open folder as a place), with
  screenshots `selection-library-active` and `selection-queue-active`.

### Status: no disk or device checks on the window's thread (#367, 1.8)

- From the performance review of 2026-11-10: small, regular I/O on the window's thread, each
  harmless until a disk or driver is slow.
- **The activity log** (`Log`): logging only queues the line; a writer thread of its own (below
  normal priority) puts what's waiting in the file in one write, 50 ms after the first line of a
  burst. `Log.Error` writes everything at once (an error may be GZJam's last act), and so do
  closing and the process's exit. One file write at a time, so lines stay in order.
- **USB sticks** (`FilesViewModel.CheckSticksAsync`): the 2-second timer lists the drives on a
  worker thread (a card reader or failing stick can be slow to answer `IsReady`), skips a tick
  while one is still running, and only a change comes back; the tree, made again, shows what
  was read rather than reading the drives again on the window's thread.
- **Saved speakers** (`LookForSavedSpeakers`): nothing is listed while MAIN is on the saved
  output (`IsOnSaved`: by name, and driver), which is nearly always. On a fallback, the outputs
  are listed on a worker thread (on Linux that reads `/proc/asound` for each card).
- Tests: `LogTests` (lines from four threads all there, each thread's in order; written by the
  log's thread soon, an error at once), the stick check off the window's thread in
  `FilesAppTests`, and `IsOnSaved` in `OutputChoiceTests`.

### Status: deleting songs from Files (#385, 1.8)

- A DJ curating a drop folder keeps the good songs (#383, #384) and wants the rest gone from the
  drive without going to File Explorer.
- **Delete…** in the song menu and the Delete key, in Files only (`LibraryViewModel.IsFilesShowing`,
  not a playlist), for one song or a selection. Grayed with the reason when none can go.
- **Never deleted** (`FilesViewModel.CantDelete`): a song in My music, on a USB stick (GZJam never
  changes a stick), on a deck, in the queue or in a playlist. The question says which stay and why;
  with nothing left to delete there's no question, only a notice.
- **One question** (`ConfirmAsync`): "Move 2 songs to the Recycle Bin?", the first three titles, and
  that they can be put back. Where the drive has no bin (`RecycleBin.CanRecycle`: a network or
  removable drive), "Delete 2 songs for good?" and *Delete for good*.
- **The bin** (`GZJam.Library.RecycleBin`): Windows' shell delete with undo (`SHFileOperationW`,
  silent, no dialogs of its own); macOS' `NSFileManager trashItemAtURL`; on Linux the
  freedesktop.org trash as Dolphin, Files and Thunar keep it: the file in `Trash/files`, a
  `.trashinfo` with its escaped path and date in `Trash/info` (claimed first, so two of a name
  each get their own), the home trash for the home's drive and the drive's own `.Trash-uid`
  otherwise. Checked afterwards: a file still there is a failure, said in the notice.
- **Afterwards:** what the DJ gave a deleted song (hearts, cues, EQ, labels, analysis) is forgotten
  (`ForgetSongFiles`), so a new file at that path starts fresh; its plays stay in History. A
  preview of it stops. Logged, one line a song.
- Tests use a stand-in bin, so running them never fills the computer's own; the real bin is tested
  on CI's throwaway machines only (`RecycleBinTests`).

### Status: Grouping and Comment columns (#161, 0.9.4)

- A Mac DJ sorts their iTunes library with Grouping and Comments (dance, feel, era, vibe) and wants
  to see them while playing. Both are in the song files, so no iTunes import is needed.
- **Grouping is read** (`Track.Grouping`): in an MP3 the iTunes `GRP1` frame first (TagLib# 2.3
  doesn't know it, so `TagReader.FrameText` decodes the unknown frame), else `TIT1`; M4A `©grp`;
  FLAC, Ogg and Opus `GROUPING`, those three through TagLib#'s `Tag.Grouping`.
  `TagReader.Version` 2, so the next scan reads every song again, once.
- **Upgrade 21** adds `tracks.grouping` and remakes the full-text index with it (0.11 s on a
  12,700-song library). It only adds, so `OldestReader` stays 19: 0.9.3 still opens the library,
  and its writes leave grouping as it was.
- **Search:** plain words cover Grouping; `grouping:` searches only it.
- **Columns** *Grouping* (130 px) and *Comment* (160 px), resizable, cut off with "…" and the whole
  text in a tooltip. Hidden to start, for existing settings too (`AppSettings.NewHiddenColumns`).

### Status: when the queue ends (#279, 1.3)

- Split from #269 (the night ahead in the queue; its tempo curve and marks stay there).
- `QueueEnd.Work` (pure, unit-tested): from the end of the room's song (`Deck.Remaining`, so its
  fade, end fade and auto-play's limit count), through the decks ready (their `Remaining`, in the
  order auto-play takes them) and the queue, adding auto-play's gap before each and cutting each
  at *Fade after* (with its fade). *Stop after this song*: the room's song is the last. *Stop at*:
  the song playing then is the last, as `AutoPlayViewModel.OnDeckFinished` decides. *Repeat* (the
  queue, or this song): no end, unless *Stop at* ends it. Auto-play off: the songs one after
  another, no gaps, no stops.
- A queued song's length: `LibraryDatabase.GetSongPlays` (its start and end, the DJ's else the
  analysis's, its end fade, and what its jumps skip), read off the UI thread once per song and
  cached, read again when its trim, jumps or analysis change; the file's length until then.
- Shown beside the clock as **ENDS** (`MainWindowViewModel.QueueEndText`, its tip `QueueEndTip`
  saying ends or stops and why), worked out every second and as the queue changes: a time while a
  song plays to the room, "—" before then and with Repeat. Shown whenever something is queued or
  loaded, at a fixed width, so nothing moves as a song starts and the time comes in.
- Where it goes took two tries: after the queue's summary in its header, the queue's usual width
  has no room (the summary already gives way); as a line under AUTO-PLAY, it appeared a second
  after a song went on air and pushed the queue down, which the layout test caught on CI (it now
  works the time out itself before measuring, rather than leaving it to the clock's tick).

### Status: stop after this song (#270, 1.3)

- *Stop after this song* in auto-play's options (`AutoPlayViewModel.StopAfterThisSong`, a switch
  under *Stop at*): a one-time *Wait for me*. When the room's song ends, the next is lined up on
  the other deck, the crossfader glides over, and it waits for play (`_waiting`, as for
  *WaitAfterEach*); pressing play carries on with auto-play still on. Cleared as it happens (with
  a notice saying which deck is ready), or when auto-play turns off. The on-air deck's status says
  *ON AIR · LAST SONG*; the options line *Stops after this song*. Not remembered.
- A key for it can come with #135 (your own keys).

### Status: the room's song from the taskbar or the Dock (#262, 1.3)

- A DJ's request: pause, fade or move on without switching to GZJam. `RoomControls` (on
  `MainWindowViewModel.Room`, refreshed each UI tick, `Changed` when what the buttons show changes)
  says what they do: the deck the room hears (else one ready on the crossfader's side), its title
  in the tips, and the deck's own `TogglePlay` and `FadeOut`, so Settings' two taps on air apply
  (*Click again to pause*). Auto-play as Ctrl+P (which now goes through it), with the same notice
  when the queue is empty. Every click is logged (*Room controls: ...*).
- **Windows** (`TaskbarButtons`): a thumbnail toolbar, `ITaskbarList3::ThumbBarAddButtons`, added
  when the window opens and again on *TaskbarButtonCreated* (a new taskbar button, Explorer
  restarted); clicks are `WM_COMMAND`/`THBN_CLICKED` through `Win32Properties.AddWndProcHookCallback`;
  `ThumbBarUpdateButtons` as the state changes. Icons drawn from GZJam's shapes
  (`RoomButtonIcons`: play, pause, the fade slope, auto-play with a dot when on) as PNGs at the
  screen's small-icon size, made into icons with `CreateIconFromResourceEx`. Checked on Windows 11:
  added, and a click reaches GZJam.
- **Mac** (`DockMenu`): `NativeDock.SetMenu` on the application, three `NativeMenuItem`s (auto-play
  a check box), following the same state. Not yet seen on a Mac.
- **Linux:** nothing; desktops have no common place for it.
- Deliberately not: media keys and the systems' media controls (a stray press on headphones would
  silence the room), and jump-list items (they'd start a second GZJam to pass the click on).

### Status: song info and tag editing (#129, 1.2)

- #129 is one song dialog in two steps: first shown, then editing one song or many, kept in the
  library or, if the DJ turns it on, written to the files. Both are in 1.2. Rule-based clean-up of
  a whole collection stays in the companion app idea (#76).
- `SongInfoWindow` (`SongInfoViewModel`): the right-click menu's *Song info…* in the song list,
  the queue and History (any number of songs selected), or Ctrl+I (Cmd+I, the Mac's Get Info) for
  the ones selected where the keyboard is. Not modal, so the decks are a click away; one at a time,
  another's replacing it (`MainWindow.OpenSongInfoAsync`), after asking if it has changes not
  saved (as Escape and the close button do).
- **Layout:** a header with the cover art, the title and artist, and a line of what a DJ looks
  for first (BPM · length · format · rating · energy); below, two columns, so most songs need no
  scrolling: the tags on the left (the part that becomes editable in step 2), the file and what
  GZJam knows on the right.
- **Tags:** GZJam's own fields (empty ones a faint dash), then the song's other tags as the
  library keeps them (#119).
- **Show all tags** (`AppSettings.ShowAllTags`): the ones the library leaves out, read from the
  file when the window opens (`SongFile.Read` off the UI thread, `SongTags.ReadLeftOut`), by the
  names the file gives them (`REPLAYGAIN_TRACK_GAIN`; ID3 frames and M4A atoms named, TSSE is
  "Encoder settings"), values cut off at 400 characters. `SongTags.Visit` walks every format's
  tags for both this and `Read`.
- **File:** the path (on one line, cut at the start so the file name shows; all of it on hover), the kind of audio as DJs say it (AAC and
  Apple Lossless rather than M4A; bits for lossless, kbps for the rest, "(variable)" for a VBR
  MP3), the sample rate, mono or stereo, length, size, when it changed.
- **In GZJam:** BPM and where it came from (typed, the tag's, detected, in a range), rating,
  energy, labels, plays and the last, cues, EQ, loudness, playlists (`GetPlaylistsWith`).
- A file gone, or one TagLib# can't read, says so; what the library knows is still shown.
- Fixed before release: WMA's own names for the usual tags (WM/AlbumTitle, WM/ContentGroupDescription,
  WM/BeatsPerMinute, WM/...SortOrder) were shown as other tags; WM/PartOfSet is "Disc".

**Step 2, editing:**
- **Fields in place**, no Edit button: each tag a `TagField` (its box, "(several)" when the songs
  differ, an error under a year or BPM that isn't one), rating and energy as lists with
  "(several)", labels as checkboxes (a dash: on some of the songs; three-state only then), *Add a
  tag* and *Add a label*. Emptied, a tag comes off; for several songs that differ, the box's ✕
  (shown on hover or focus) takes it off all of them. *Save* (Enter) saves everything changed,
  *Cancel* puts the fields back, *Undo* the last save. Several songs: asked first, saying how many
  and what changes (`ConfirmAsync`).
- **Kept in the library** (the default): upgrade 23 adds `tag_edits` (path, field, value; null
  takes a tag off), keyed by path like the marks, so it follows a move (`SongDataTables`).
  `LibraryDatabase.EditTags` saves edits and updates the index at once (searched, in the columns);
  every scan puts them back over what it reads (`UpsertTracks`, through `EditsReader`, skipped
  when there are none), so an edit lasts even if the file changes later, until the DJ clears it
  (*Use the files' tags*, `ClearTagEdits`). Fields are `SongFields`: GZJam's own ("title",
  "year"...) and `tag:<name>` for the others, one per key whatever the spelling. Only adds, so
  `OldestReader` stays 19.
- **Written into the files** (`AppSettings.WriteTagsToFiles`, Settings › Library and the window's
  box, off at first): `TagWriter.Write` through TagLib#, only the tags, saved by TagLib# as it
  does. GZJam's own fields where every player reads them (TagLib#'s combined tag; in an MP3 also
  TBPM as text, so 156.5 stays, and iTunes' GRP1 when it's there, since GZJam reads it first;
  every comment GZJam might show goes, so the one written is the one read). Another tag
  (`SongTags.Write`) changes wherever the file has it, every spelling, or, new, goes in the file's
  main kind of tag by its usual name there (TCOM; TXXX DANCE; COMPOSER and DANCE in Vorbis;
  ©wrt or a freeform iTunes tag in M4A; WM/Composer). Tested on MP3, FLAC, Opus, M4A and WMA.
  Never into a song on a deck or being previewed (see #461 below), or a file that can't be written
  (read-only, locked, a drive that can't be written to, one TagLib# thinks may be damaged): those
  are kept in the library instead, and the window and notice say which and why. The file's analysis is kept
  (`TagsWritten` moves it to the file's new size and date), not done again; the file is read
  again into the index.
- **Undo** puts back each song's edits exactly as they were, and writes each file's old values
  back (read from it before writing); a file that can't be written back keeps its old values as
  edits in the library, so it still shows them. Rating, energy and labels go back per song.
- **Saved while playing** (#461): the edit is kept in the library and marked `for_file` (upgrade 37;
  only adds), and written 2 s after the song leaves the decks and the preview, or the next time
  GZJam runs (`WriteWaitingTagsAsync`). One that can't be written yet is tried again at the next
  song change. Edits made with writing off are never written by themselves: *Write into the files*
  in the song's info does that. Undo puts the file back even if it was written since.
  `SongCache.Write` keeps a deck from reading a file halfway through a write: a load of that song
  waits, no other does, and the copy read ahead is read again.
- **On screen:** a `Track`'s tags change in place (`CopyTagsFrom`, with change notifications), so
  the song list keeps its order and selection, and the queue, decks and History show the edit
  (the tag columns follow too).

### Status: every tag in the song files (#119, 1.2)

- Asked by an evaluator ("display and filter by any non-standard tag") and DJs, first in a
  Facebook group vote. Ballroom DJs often keep the dance in a custom tag (#103).
- **Read, not chosen:** the issue suggested choosing tags to read in Settings. Instead every tag is
  read (`SongTags.Read`), so the column menu can offer what the library actually has, and nothing
  needs setting up or a rescan when a DJ wants another. `TagReader.Version` 5: the next scan
  reads every song again, once.
- **Each format:** ID3 TXXX by description and a list of known frames (TCOM, TPE3, TMOO, TKEY...;
  MVNM, unknown to TagLib#, through `FrameText`), Vorbis comments, M4A freeform `----` tags by
  name and a few atoms (©wrt, ©wrk...), APE text items, WMA (`WM/` stripped). One tag however it's
  spelled: `SongTags.Names` maps keys (a name's letters and digits, lowercase) to the name shown
  (INITIALKEY and TKEY are "Key"; LABEL and ORGANIZATION "Publisher", so it can't be mistaken
  for GZJam's own labels). The first spelling found in a file wins.
- **Left out:** the tags GZJam has columns for, tags for programs (MusicBrainz, ReplayGain,
  AcoustID, encoders, sort names, iTunes' iTunNORM..., names ending in "id"), values over 500
  characters (lyrics, cue sheets, rip logs), at most 40 per song. Names are tidied: all capitals
  or all lowercase become "Band leader"; mixed case stays as written.
- **Kept** in `tracks.tags` (names and values) and `tracks.tag_text` (values only, in the
  full-text index, so plain words find them, ranked with Grouping, and `mood` doesn't find every
  song with a Mood). Upgrade 22 adds both and remakes the index. It only adds, so `OldestReader`
  stays 19 and 1.1 opens the library; songs it writes keep their old tags until the next scan here.
- **Search:** `key:words` for any tag the library has (`LibraryDatabase.GetTagNames`, kept until
  the songs change); the full-text index narrows to songs with the words in some tag, then
  `gz_tag_matches` (a function registered on each connection, `SongTags.Matches`) checks it's in
  that tag, with the index's rules: word starts, any case, accents ignored, phrases in quotes.
  GZJam's own filters win over a tag of the same name. A tag no song has is plain words, as
  before. Suggestions offer tag names and their values.
- **Columns:** the column menu's *Tags in your songs* lists the most used (12), the rest under
  *More tags*; chosen ones are `AppSettings.TagColumns`, by key, added in code before Year, sorted
  with a `CustomSortComparer`. A tag sharing a name with one of GZJam's columns is "Energy (tag)".
- Not in the queue's parts, *Search only in* or exports yet.

### Status: versions of the same song (#9, 1.12; first tried in 1.11.0-beta.1)

A live and a studio take, or two compilations' copies of one recording, as one song to choose
between. Design in #9's comments (2026-12-05): matched automatically, split or joined by hand; one
row in the song list with the others folded under it; the most played (or the DJ's pick) on top;
a versions chip on the deck and queue to swap one in.

- **Part 1, matching and the library.** `SongVersions.Key`: title and artist, loosely (case,
  accents, punctuation and spaces aside; a leading *The*; a bracketed or dashed note on the title
  unless it's *(Part 2)*; *feat.*, *and His Orchestra* and a band word on the artist). No title
  or no artist (after the file name's guess), no versions. The same title by another artist is a
  cover. On the maintainer's library (12,787 songs): 1,475 songs with versions, 3,661 files.
- Upgrade 38 adds `tracks.version_key` (indexed) and `song_versions` (path, `group_key`,
  `first`): the DJ's split (`SongVersions.Alone`, its own key) or join (the other song's key),
  and the version to play first. Kept by the scan's upsert and tag edits (the DJ's group over the
  match, in SQL), moved and copied with a song's other data (`SongDataTables`), and checked again
  as the library opens (`RefreshVersionKeys`: about 60 ms for 12,787 songs, 0.8 s the first time),
  which also fixes keys an older GZJam left behind after reading or editing a song.
  `VersionsOf(key)`: the first, then the most played, then a hearted one, then folder order.
  `SplitVersion`, `JoinVersion`, `SetFirstVersion` each return the choice before, for Undo
  (`SetVersionChoice`). Nothing on screen yet.
- **Part 2, the song list** (with what was part 3, the version on the row). Each song read for a
  list carries `VersionCount` (a count by the key's index, about 7 ms more for the whole library)
  and `IsFirstVersion`. `LibraryViewModel.Folded`, as rows are shown (`ShowRows`, after any
  sort): in My music, not a playlist, a server's songs or Files, each song's matched versions are
  one row, where that version sorts: the DJ's first, else the most played, else a hearted one,
  else the first in the list. A song unfolded (`_openVersions`, by key, kept while browsing) has
  all its other versions under it (`VersionsOf`, the list's own copy of each where it has one),
  matched or not. The chip (`HasVersionsChip`, *▸ 3 versions*), → and ← (`ShowVersions`) put them
  in or take them out with `ResultRows.Insert` / `RemoveAt`, one row at a time, so the list keeps
  its place and selection; ← on one of them selects its song's row. The list's place after a
  search (`PutBack`) goes by the rows shown, not every result. A tag edit (or its Undo) that
  changes a song's key (`ShowTagsChangedAsync`, `Track.CopyTagsFrom`) counts the old and new keys
  again (`VersionCounts`) and folds the list again in its order (`RefoldAsync`), keeping its place
  (`RowsRefolding`/`RowsRefolded`); a selected song folded away selects its song's row (`RowOf`).
- **Part 4, the deck and the queue.** A deck's song with versions has a *3 versions* chip beside
  its EQ (`DeckViewModel.CanSwapVersion`: more than one, and not on air, raised with the deck's
  readouts), and *3 versions ›* in its menu (four decks, one deck). A queued song has the chip under
  its title, before the artist (`QueueItem.HasVersions`), so the title keeps its line however
  narrow the queue. Both open `VersionsMenu`: each version (`VersionsOf`, the song list's copies)
  as `DescribeVersion` puts it, its title and artist first when they differ, the one there ticked.
  On a deck, `SwapVersionAsync` loads the one picked (`LoadToDeckAsync(swap: true)`: never onto a
  deck on air, even one that goes on air while it opens, and the one it replaces never goes back
  to the queue); in the queue, `SwapVersion` puts it in the row's place (`QueueViewModel.Replace`).
  Both undoable from the notice.
- **Part 5, the DJ's say.** *Versions ›* in the song list's menu (`FillVersionsMenu`; library songs
  only, `CanHaveVersions`): *Play this version first* (one song with versions, ticked when it is:
  `PlayVersionFirstAsync`, `SetFirstVersion`, or the choice kept without `First`), *Not a version of
  this song* (`NotAVersionAsync`, `SplitVersion` for each selected with versions), *Versions of one
  song* (two or more not all one song, `CanJoinVersions`: `JoinVersionsAsync` joins every version of
  each to the selected song with the most). `ChangeVersionsAsync` keeps each touched song's and its
  versions' `VersionChoice` first, for Undo, which puts them back not-first ones first (setting one
  first clears the others). Then `ShowVersionsChangedAsync`: decks' and queued songs' keys and
  counts read again (their chips follow), and the song list searched again (its place kept).
  "Versions of…" in the design became *Versions of one song* on a selection: no dialog to find the
  other song, and a folded row stands for its whole song.

### Status: a now-playing screen (#464, 1.10)

For a second monitor facing the dancers (a portable one, a projector): what the room hears, large.

- `NowPlayingViewModel`: the song on air (`AirLine.Now`, else any deck on air), or the last one
  for `StillPlaying` (30 s: a gap, a pause), then LAST PLAYED; its `AirProgress`; the last three of
  `History.Tonight` (the song shown left out once it's recorded); `AirLine.NextText` only with
  `AppSettings.NowPlayingShowsNext`. Never ratings, energy or labels. Read once a second, from
  `MainWindowViewModel.Tick`, and only while it's open (`IsShown`).
- `NowPlayingWindow`: laid out at 1920 x 1080 in a `Viewbox`, so any screen gets the same; dark,
  no pointer, Esc turns it off. The full picture (`AlbumArtFinder`) decoded off the UI thread at
  720 wide over the small cached one; a server's song keeps the small one.
- `MainWindow.NowPlaying`: `AppSettings.NowPlayingScreen` (Settings › Screen, `KeyCommand.NowPlayingScreen`,
  no key to start with) opens it full screen on `ChooseNowPlayingScreen`'s pick, the biggest
  screen GZJam's window isn't mostly on; one screen, none (and a notice). `Screens.Changed`
  closes it when its screen goes and opens it when one comes. Not followed: GZJam's window
  dragged onto its screen.
- A `Run` bound to a record's property binds two ways and wrote its `StringFormat` back without end
  (a stack overflow): the earlier songs' runs are `Mode=OneWay`.
- Sharing the night (#482): `AppSettings.NowPlayingStepsBack` sets `SteppedBack` once the music's
  been stopped `GapSeconds` + `StepBackAfterGap` (5 s), so a gap between the DJ's own songs never
  blinks it. `ShowsLogo` (idle, or stepped back) shows only the logo, `LogoMark` at 440 over the
  `Wordmark` at 72 (of 1080), and hides the song, EARLIER and UP NEXT, which would only be the
  DJ's. Playing to the room again clears it at the next read. `Clock` is a `TimeProvider`, for tests.

### Status: one deck (#462, 1.10)

From a DJ who plays from a list (Embrace and Apple Music): two decks were confusing; what matters
is what's playing and what's next.

- `AppSettings.DeckCount` 1: `MainWindowViewModel.SingleDeck`, with `ActiveDecks` still Decks 1
  and 2. Nothing in the audio changes: read-ahead, auto-play's gap and its crossfader glide work
  as with two; the crossfader is just not on screen.
- `AirLineViewModel.Now` is the deck on screen. With one deck it holds on to the song that ended
  (or was paused) until another plays to the room, though the gap's glide moves the crossfader
  across underneath. `Waiting` is the other player; `NextInQueue` is it once loaded, with the
  decks on screen, shown atop the queue as a queue row marked NEXT (`QueueNext`, a `deck-row`, so
  drops reach it through `DeckRows`), with its 🎧, EQ and length, the same columns as the queue's.
  Till something's on it, the queue's first song is next.
- Why atop the queue: a box beside the deck for what's next (first with a play key, big time and
  art; then as a list of the next few) read as a second deck, the confusion one deck is for. In
  most players the next song is just the top of the queue.
- ⏭ (`DeckViewModel.PlayNext`, `MainWindowViewModel.PlayNext`): with the song paused or over, the
  other player starts at once (the queue's top loaded first if it's empty); while it plays, it
  fades out (`AutoPlayViewModel.PlayNextAfter`) and `OnDeckFinished` goes on as auto-play would,
  gap and countdown, even with auto-play off (its `Tick` runs while a gap is pending). Two taps on
  air if pausing takes two (`IsNextArmed`). A song that's had its turn isn't left as next
  (`MainWindowViewModel.Retire`): the queue's next takes its place, or the player is emptied.
- Play on a player out of the room (`DeckViewModel.PutInRoom`, still there for keys and the
  hidden rows): with nothing else on air, the crossfader is set to its side at once (silent:
  nothing is playing) and it plays; with a song on air, refused with a hint.
- `DeckView.IsSingle` (class `single`): `decks-only` parts left off (number, CUE, 🎧, Eject, tempo
  fader, and the deck's meter: with no crossfader it shows what MAIN's does); ⋯ always shows, with Tempo steps (±8%) in it. `DecksRow` is "*,212": both players'
  views share column 0 (the one `Now` names shows, in Deck 1's color), the mixer column 1.
- The first run asks (`FirstRunDecks`, in the empty library's "Add your music folder" panel, so
  it goes with it): one deck or two, `MainWindowViewModel.ChooseDecks`; four in Settings.
- `DeckViewModel.RowName` / `AccentLabel`: NOW PLAYING / NEXT and Deck 1's color for the rows atop
  the queue and the hidden decks' line.
- The gap, made visible (part 2): with no crossfader gliding across to watch, a silent gap could
  look like GZJam stopped. The deck on screen says ENDED (`DeckViewModel.IsEnded`: finished, one
  deck), and through the gap `AirLineViewModel.Refresh` gives it the next player's countdown
  (`ShowNextStartsIn`): `Countdown` / `CompactCountdown` take the readout's place (NEXT SONG IN 3,
  light blinking as STARTS IN's does) and `GapBar`, in the deck's color where the on-air bar
  goes, drains (`GapLeft`, from `GapLength`, the gap when it began). The NEXT rows atop the queue
  blink their light by STARTS IN, and the hidden decks' line says STARTS IN 3 for NEXT.
- Tonight, top to bottom (part 3): `HistoryViewModel.Tonight` is tonight's session's plays,
  whichever session the History tab shows; `AirLineViewModel.Played` the ones shown above the
  queue (`PlayedPanel` / `PlayedList`, its own row in `QueueLists` above NEXT), the last
  `PlayedFolded` (3) unless `IsPlayedOpen`. The song on the deck, recorded after 30 seconds as
  History counts it, is left out while it's `Now`'s. Rows as the queue's (`FitRow`, same keys) so
  the columns line up, the time played in the grip and number's room, at 55%. 🎧, History's menu
  (`PlayedMenu`, the History handlers acting on `_playsList`, the list last pressed) and drag
  (a copy, as from History); no double-click, next to NEXT.
- From a tester's notes on the beta (1.10.0-beta.2):
  - Auto-play off, a song ends (#472): `AutoPlayViewModel.OnDeckFinished` calls
    `MainWindowViewModel.LineUpNext`: the other player (loaded from the queue if empty) goes in
    the room at once (`Mixer.SetNow`, silent), `AirLineViewModel.Show` puts it on screen, and the
    song that ended is `Retire`d. Play on the deck then starts the next song; before, ENDED stayed
    and play played it again, ⏭ being the only way on. *Wait after each song* does the same with
    one deck, in place of the crossfader's glide. With nothing next, ENDED stays.
  - NOW PLAYING in the list (#470): `AirLineViewModel.NowInQueue` (one deck, decks on screen),
    `QueueNow` above `QueueNext` in `QueueTopRows`: as the queue's rows, with the status, time left
    under Time and the on-air bar; no keys (the deck has them), and not a drop target.
  - A drop on NEXT (#468): `ReplacedSongGoesBack` is true with one deck whether auto-play is on or
    not, since NEXT is the queue's top; the song that was next goes back to the top of the queue.
  - No deck numbers (#473): auto-play's `Status` (*Next song in 0:03*, *The next song is ready*,
    nothing for "Next: Deck 2"), the stop-after notice, the locked-seek hint (*Pause it*), and the
    on-air load notices (`OnAirNoLoad`) and open-with notices.

### Status: hidden decks atop the queue (#177, 0.9.4)

- A DJ's suggestion after trying hidden decks (#164): the line at the top said what's playing and
  next, and the queue what comes after: one running order in two places.
- With the decks hidden and the queue in view, `QueueDecks` shows a row per deck atop the queue,
  in `AirLineViewModel.Order`: the deck the room hears (else the crossfader's side), then the
  others in turn. Each row: its play key (the deck's own command, so two taps on air still
  apply), the deck's name and status in its color, art, title and artist, time left; the room's
  row brighter, with its on-air bar along the bottom.
- A song dropped on a row loads that deck, refused while it's on air as on the deck itself.
- `MainWindowViewModel.DecksInQueue` (hidden, Queue tab, queue panel open; the window reports the
  panel through `QueuePanelOpen`) and `ShowAirLine` (hidden, otherwise): the room's play key is on
  screen exactly once.

### Status: your own music server (#184, 1.4)

- The rule, from #184's design: **the room only plays files on this computer.** Streaming is for the
  headphones (`PreviewAsync`, into a temporary folder emptied each session); a server song goes on a
  deck or into the queue only once it's downloaded.
- **Servers** (#282): `servers` table (address, user, what the last check found); the password in
  `PasswordStore` (Windows Credential Manager, the Mac's Keychain, the Secret Service; a file only
  the user can read on a Linux desktop without one). `SubsonicClient`: token auth (salt + MD5),
  falling back to the password for servers that refuse tokens (error 41); `download` (the original
  file, never `stream`), with a stall watchdog. A server without `downloadRole` is preview only.
- **The catalog** (#290): every song read a page at a time (`ServerCatalogReader`, search3 with an
  empty query, else album by album) into `server_catalog`, with its place in the server's folders
  (`ServerPaths.CatalogPlace`: the real path when Navidrome reports it,
  `Subsonic.DefaultReportRealPath`, else album artist / album), so the server's folders, search and
  filters work offline. Read when added and at most twice a day; an empty answer from a server that
  had songs is ignored. Its playlists in `server_playlists`, cover art IDs kept for the rows.
- **Downloads** (#283, #284, #290): `ServerSync` brings what's chosen (`server_choices`: playlists,
  starred, albums, artists, folders, songs) into the downloads folder, laid out as on the server
  (`ServerPaths.Place`, made safe and short), by way of `.partial` files; `server_songs` maps each
  server song to its file here. On the spot (a deck, the queue, a playlist): `GetOneAsync`, one
  download per song shared by everyone waiting, the queue's two at a time, a deck's first.
  `own_copy`: a song the DJ already has (title and artist, then the same size or a length within 1.5
  s, `LinkOwnCopies`), used rather than downloaded.
- **Keeping** (#285): *Keep a copy in my library* moves a download (with everything kept by path,
  `MoveSongFiles`) or downloads straight into a music folder the DJ chooses, marked `own_copy`:
  never removed. Keeping a whole server: a pass a song at a time in the background
  (`KeepWholePassAsync`), waiting while the room hears music, at a speed (`ThrottledStream`), paused
  and resumed, picked up after a restart.
- **Unreachable** (#290): marked offline on a failed request or a quick check at startup and on
  network changes, asked again every 2 minutes; *Only on this computer* turns on by itself.
- **The Downloads window** (#304): `ServerSync.Report` (`IDownloadReport`) feeds
  `DownloadsViewModel` from every source; a line per sync or keep, a row per song; four updates a
  second at most.
- **Hearts** (#286): a ♥ stars the server song (`star`/`unstar`) for each path that's one
  (`GetServerSongsAt`, own copies too); `server_hearts_out` holds them until the server answers. Per
  server, `ServerHeartsNotSent`. No `setRating`: GZJam has hearts only.
- **Room** (#286): *Keep downloads* (`KeepDownloads`: until removed, 4 weeks after last
  played, the night only) at startup, after the night is restored; a sync past the limit asks
  `MakeRoom` for the least recently played. Never what a kept list needs (`server_choices.song_ids`,
  what each choice brought at its last sync, so this works offline), songs downloaded on purpose, or
  anything on a deck, in the queue or played tonight. Removed this way, a song isn't held back
  (`ForgetServerDownloads`), unlike *Remove from this computer* (`server_removed`).
- **Moved on the server** (#286): after the catalog is read, `FindServerMoves`: the same ID with a
  new path, or a gone ID with exactly one new song of the same size and the same file name (or title
  and artist), as Navidrome's IDs come from the path. A download moves to its new place with its
  data; a kept or own copy is re-linked where it is; one on a deck waits for next time.
- Danny (who built his own take on servers in a fork) reviewed and tested this against his
  Navidrome; the Downloads window, two-at-a-time downloads and kept playlists' marks came from his
  version, and the freezes he found on a big server were fixed (#302).

### Status: where a night was, and who played it (#457, #458, 2.0)

- **The venue is the session's,** taken from the one loaded in the room EQ as each song is recorded. The latest
  choice wins for the whole night: the usual mistake is last week's venue still loaded for the first
  few songs. So two venues in one session (within three hours) go by the second. Choosing a venue
  changes nothing in History until the next song, so trying a venue's EQ at home doesn't move last night.
- **Set by hand in History** (⋯ › *Venue*), it stays until another venue is chosen. A venue renamed takes its
  nights with it; one deleted leaves its name on them.
- **`played-here:`** takes what `played:` takes (days, `never`, `yes`). With no venue chosen it's left
  out of the search, like a filter half typed, rather than emptying the list. iTunes' plays don't count: it
  doesn't know where they were. Nights from before 2.0 have no venue unless it's set by hand.
- **The DJ is each song's** (`plays.dj`), so a handover needs no new session. A name applies from the next
  song on and never to songs already recorded: at a handover those are the other DJ's.
- **Out of the way of a DJ who plays alone:** the DJ key shows only once there's a name, and there are no
  accounts or sign-ins, only a name.
- The spreadsheet's new columns, DJ and Venue, come last, so the others stay where they were.
- Schema upgrade 41 only adds, so an older GZJam still opens the library.

### Status: GZCrate rips CDs (#41, 2.0)

- **Where:** *Rip CD* in the toolbar, File › *Rip a CD* (Ctrl/Cmd+D), or the CD itself above the
  albums. It never comes up by itself when a disc goes in.
- **Only while GZJam is closed,** like GZCrate's other jobs, and it stops if GZJam opens: a drive
  spinning up, two encoders and new files in the library are nothing to have beside a dance.
- **Reading:** BASSCD on Windows and Linux, in a "no sound" BASS that never opens the computer's
  output. The drive's own error reports (C2) are used where it has them, and a bad spot is read again
  up to 5 times. A song with spots that stayed unreadable is kept and named in the results; one more
  than a tenth unreadable isn't kept. There's no AccurateRip check yet, so "no trouble" means the
  drive reported none.
- **Linux:** BASSCD 2.4.8's `BASS_CD_GetTOC` crashes there unless it's asked for times
  (`BASS_CD_TOC_TIME`): working out frames, it takes the table's size with its bytes the wrong way round
  and writes past the buffer. So GZCrate asks for times and works out the frames itself. Nor can it
  eject: the system locks the door when a disc goes in, so GZCrate asks the kernel (`LinuxCd`).
- **macOS:** BASSCD has no Mac version. GZCrate reads the disc as macOS mounts it: AIFF tracks in
  `/Volumes`, and the table of contents in its `.TOC.plist`. macOS does its own error handling and
  doesn't say when a spot was bad. It names the disc and the songs but no artists, and capitalizes
  them its own way, so GZCrate asks the drive for the CD-Text itself (`MacCdText`), once a disc.
- **Names:** MusicBrainz by disc ID, then by the songs' lengths, then the CD's own text, or *Search by
  name*. No gnudb: it wants an email address with every request, and GZCrate sends nothing about the DJ.
- **Files:** written as `.partial`, tagged, then renamed, so what's in the folder is whole. An existing
  file is never replaced. FLAC is checked as it's encoded (`-V`). `folder.jpg` goes only into a
  folder made for the album. Discs of a set are "Album (Disc N)", so each has its own folder.
- **LAME** is LGPL: `bassenc_mp3` stays a separate file that can be replaced, as the notices say.

### Status: GZCrate opens folders outside the library (#515, 2.0)

*Files* (#547, below) has since replaced the places and their libraries; adding songs to the music is as here.

- **Places** are listed above the albums: *My music*, then the folders opened, kept in `gzcrate-folders.json`.
  Each keeps its own changes not saved, and its own Undo.
- **A library of its own** (`SongPlace`): a folder's songs are read into a small library in the temporary
  folder, gone when GZCrate closes, so every tool works on them as on the collection. GZJam's library isn't
  told of them.
- **GZJam may be open** for these songs: the rule that GZCrate writes only while it's closed is about the
  library. Two things still wait for it to close: moving or renaming a file GZJam keeps a heart, a cue, a play or a
  playlist entry for (songs opened from Files can have those), and cleaning up recordings, which plays sound.
- **Never two ways in:** a folder inside a music folder opens *My music* instead, one with a music folder in it isn't
  opened, and one made a music folder later comes off the list.
- **Adding** (`AddToMusic`): moved, or copied from a stick, a network drive or anywhere without a trash. Between
  drives a song is copied whole as `.partial`, renamed, and only then taken from where it was. A name that's
  taken gets " (2)"; the same name and size counts as there already. An album's picture goes into a folder made for
  it, and folders left empty go, never the one opened.
- **GZJam's library** reads the songs at once when it's closed. Open, its folder watcher finds them, so GZCrate doesn't
  write to a library in use.

### Status: GZCrate files songs into folders by their tags (#332, 2.0)

- **Rename files** (`FileRename`, `FileNamePattern`), with a pattern that has a `/`. The folders are made in the music folder
  each song is in, or *Into* another, or a folder inside one, never outside the music: GZJam wouldn't show the
  songs. The pattern and the folder are kept in `gzcrate-rename.json`. A recipe's rename always uses each song's own music folder.
- **The library follows song by song** (`RenameSongFiles`), so stopping, or a crash, leaves each file and its place
  in the library together. A song keeps its row in another music folder too, with nothing to scan again. 6,000 songs took 5 seconds
  on a laptop, and as long to undo. To another drive, each is copied whole before the original goes.
- **What goes along** is Organize music's rule (`GoingAlong`, #333). Besides that, when one album goes to several folders,
  or only part of it goes, its cover is copied to each new folder that has none and only that album's songs.
- **Album artist** falls back to the artist, or to Various Artists on a collection (#573). An album by a few artists
  that isn't clearly one comes apart then. That's easy to miss among
  thousands of new names, so the window says which album, in red, before anything moves.
- **Capitals:** on Windows and macOS, *count basie* and *Count Basie* are one folder, so songs go by the name it has on disk,
  as a scan will find them. It isn't renamed.
- **A server's downloads** aren't moved to another music folder: GZJam manages those itself.

### Status: GZCrate knows collections (#573, 2.0)

- **The rule** (`Album.IsCollection`): several artists on one album, and none of them on half the songs, alone or with
  others. In one library of 700 folders that told 86 collections from 9 bands' albums with guests, with nothing in between.
  The album artist Various Artists says so too, and so does the compilation tag, read from the file only where the
  artists don't tell. The library doesn't keep that tag: it would mean reading every song again for GZJam, which has no use for it.
- **A note, not a problem.** What's wrong with the album besides (no track numbers, two album names) is still listed.
- **Filing** (`Collections.Tell`) goes by the whole album, so one song of it filed alone goes where the others go.
- **Mark as a collection** (`MainWindow.Collections.cs`, `CompilationTag`) writes into the files, whatever Save is set to:
  it's for other players. Album artist *Various Artists*, as most players group by that, and the compilation tag: `TCMP` in ID3
  (iTunes' own, never in the standard, but widely read), `cpil` in M4A, `COMPILATION` in FLAC, Ogg and APE,
  `WM/IsCompilation` in WMA. An album is done whole, whichever of its songs are selected.
- **It's a toggle** (#578): the menu's tick and the window's ticks are what the files say now, read from each album's first
  song. Taking the mark off removes the compilation tag, and the album artist only when it's *Various Artists*.

### Status: GZCrate finds duplicates and missing files (#490, 2.0)

- **Cheap checks first, then the sound:** only songs with the same title and artist, file name or size, and within
  2.5 seconds of each other, are compared. The very same file is known byte by byte. A copy with other
  tags, another name and another size isn't found: that would mean listening to the whole collection.
- **By sound** (`SoundPrint`): after Haitsma and Kalker, whether each of 16 bands grew against its neighbor, twenty times
  a second, over the whole song. Not Chromaprint (AcoustID): one more library for each
  system, and it usually listens to the first two minutes only.
  Measured on 20 real songs: copies at 96 kbps, in AAC at 48 kHz, in mono or starting later differ by at most 0.18 in
  their worst five seconds, two songs by at least 0.53; the line is 0.3. A remaster's print is the same, so the
  bands' levels are compared too, and 1.5 dB apart is another version.
- **Time:** 247 candidates took 16 seconds on a laptop, on half its processors. A collection of 12,800 songs had
  2,187.
- **Put aside, not in the Recycle Bin:** Undo can take a file back from a folder on every system, and a copy on a
  network drive has no bin. A server's downloads are left out: GZJam manages those itself.
- **Missing** is anything GZJam keeps by path (marks, cues, playlists, plays) for a file that isn't there. The music
  folders are scanned first. A match is sure by size with date or name, or by name and length; the same title,
  artist and length alone is offered, not ticked.
- **Joining** (`JoinSongs`): the song kept has its own marks, and takes those it hasn't got; cues and jumps come whole or not
  at all. Undo puts both songs' rows back as they were, and leaves plays since then alone.

### Status: GZCrate cleans up old recordings (#275, 2.0)

- **No AI.** In a listening test on a worn 78, a neural network trained on 78s sounded worst
  ("compressed with lots of artifacts") and took minutes a song; classic restoration did the job in
  a second or two. It's plain C# with nothing to download, so it's the same on every system.
- **Clicks** (`ClickRemover`): linear prediction finds the samples the music can't explain, and least
  squares fills them in from both sides (Godsill and Rayner). Brass was the trap: a trumpet's pulses
  are as sharp as clicks, but they come again a turn of the pitch later, and a click doesn't.
- **Hiss** (`HissReducer`): Ephraim and Malah's log-spectral estimate. The hiss is learned from the
  song's quietest moments and followed slowly, by at most 5 dB. It's turned down 12 dB and no more at
  the usual strength: taken down further, what was left came and went with the music, which one
  listener noticed on two of ten songs. In that blind test the cleaned one was preferred nine times
  and the original never (the tenth was squashed in the original, beyond help); the two songs were
  then fixed, and preferred so.
- **Tone is left alone:** a gentle and a strong correction could hardly be told apart by ear.
- **A mono record in a stereo file** (the sides less than -20 dB apart) is mixed to one channel, which
  takes out some wear by itself. Real stereo stays stereo.
- **Copies only:** 16-bit FLAC at the song's own rate, written as `.partial` and renamed when whole,
  never over a file. The title gets "(cleaned)", which GZJam takes for a version of the same song.
- **Its sound:** on the output GZCrate's player uses (`PlayOutput`, #593, below), opened when *Play* is pressed. It lets go at once if GZJam opens.

### Status: GZCrate trims songs you already have (#526, 2.0)

- **One picture with a START and an END to drag** (#589, `TrimWindow`, `SplitWave.HasHandles`), for one song at a time:
  each has its own start and end, so nothing is gained by doing many at once. It first had a recording's two pictures
  with grips under them, and it wasn't plain which to use. *Look at* brings one end closer in the same picture.
- **It opens with a suggestion:** the start and end the DJ set in GZJam (and a 5-second fade, if the end fades
  there), or else without the silence at the ends, found as for a recording. *Crop* works once
  something is cut or faded.
- **An MP3 can be cropped itself** (#590, `Mp3Cut`, `CropJob`), and is unless the DJ picks the copy (remembered while GZCrate is
  open). Its frames are kept byte for byte and never encoded again. A silent frame in front holds what the first ones borrow from
  those before them (the bit reservoir), and the LAME header says how much to skip, so it starts and ends at the exact sample. A
  fade lowers each frame's own volume (`global_gain`, in steps of 1.5 dB), as does the 1/40 second at an end that's cut.
  - **Checked before it's used:** the new MP3 is decoded and compared with the song, sample by sample. If they differ, as with
    damaged frames, the song isn't touched and the window says why. Tried on 118 real MP3s and 13 kinds made by ffmpeg.
  - **The MP3 as it was goes to the bin,** so there's a way back; where there's no bin, only the copy is offered. Undo puts it back
    with its cues, jumps, start and end, unless the file changed since.
  - **Tags stay as they are,** but for the few that give the old length or places in the file (TLEN, MLLT, iTunSMPB).
  - A song with tags not saved yet has to be saved first, as its file is read again.
- **Otherwise a copy, never the file,** saved as a cleaned one is (`CopyJob`, shared by the two): 16-bit FLAC at the
  song's own rate. Sound that was 16-bit and isn't faded comes out bit for bit. An end that's cut fades for
  1/75 second, so it doesn't click; one that isn't cut is left alone.
- **Cues move with the music** (`CopyToTrimmed`): each cue and jump by as much as was cut from the start. One
  in a part cut off is left out, and the window says so before saving. A cue up to 50 ms before the cut is
  put at the copy's start, since both were meant for the first note. The heart, energy, labels, EQ and
  BPM go along. The heart, energy and labels can move instead (#533; off by default, and offered only if there are
  some), so a search by them doesn't bring up both; the EQ and BPM say how the song sounds, so it keeps those.
  *Undo* gives back what moved, but for a mark the DJ has given the song since. The start and end set in GZJam don't, as the copy is that part, and the version that's
  played first stays the one the DJ chose.
- **Songs up to 20 minutes,** since the whole song is held in memory.

### Status: GZCrate records (#523, 2.0)

- **Where:** *Record* in the toolbar, File › *Record* (Ctrl/Cmd+E), in the place of an album's songs, as
  a CD is. A recording goes on while the DJ looks at albums, with a line of its own above them.
- **Neutral by design:** it says *Record*, *Line in* and *Computer audio*, and names no service or website
  anywhere. It blocks, detects and nags about nothing: what to record is the DJ's decision. It records
  only what the system gives it.
- **Sources** (`SoundSources`): every input through BASS, on all three systems. None is opened until the
  DJ chooses it, so a laptop's microphone never comes on by itself.
- **Computer audio on Windows:** BASS's loopback of an output. Windows gives no data at all while nothing
  plays, which would lose the silence between songs, so GZCrate plays silence there itself. In a trial
  a quiet tone came back at the same level, with the difference under -120 dB full scale.
- **Computer audio on Linux:** the monitor of the sound server's usual output, through PulseAudio's simple
  client library, which PipeWire answers too. Without the library, only the inputs are listed.
- **Computer audio on macOS:** not yet. It needs native code, macOS 13 or later and another permission.
- **The file:** 16-bit stereo at the source's own rate (44.1 or 48 kHz; others go to the nearer one), in a
  WAV file beside the library until it's saved. The sound card's thread only queues the sound, and
  another writes it, so a slow drive leaves no hole. A crash loses nothing but the last moment: the
  length is worked out from the file. It stops with 200 MB left on the drive, or at 4 GB (six hours).
- **Splits** (`SongSplits`): a gap is 1.2 seconds or more that's 26 dB under the music on both sides, or 18 dB
  under and steady, as a groove's noise is. Songs under 30 seconds are joined to a neighbor, so a break in
  the music isn't a gap. Clicks under a tenth of a second don't fill one. The silence around each song is
  left out, and a fade is kept until it's lost in the noise. Every split is shown first and can be moved.
- **A song's own start and end** (#526): grips in the closer look, for every song in it, beside each other where
  two songs touch, so a split and both its songs' ends can each be taken hold of. What the DJ set stays when
  the silence is kept or left out, the songs are found again, another side is recorded or a split is moved
  over it and back; an end the DJ didn't set still follows what's found. Fades are 1 to 10 seconds, off by
  default, and at most half a song. *Play start* and *Play end* play the very sound that will be saved. Not a
  sound editor: nothing is cut out of the middle, and there are no effects, EQ or volume. Songs
  already in the collection are trimmed the same way (below).
- **Which of the album's songs** (#563, `CdAlbum.Guess`): a CD's songs are the release's by number, but a recording
  may be one song or side B. A title the DJ typed decides first. With as many songs as the album, they go in order.
  With fewer, the place where the lengths fit is taken when it's plain: within 5 seconds a song, and 4 seconds
  better than anywhere else. A single song that fits nowhere plainly is left empty and asked about; it's never
  taken for song 1. ▾ beside a title lists the album's songs. The rows after a pick follow on, as far as one the DJ
  picked or titled. The # is the number on the album, for the tag and the file's name, apart from the song's place
  in the recording; typing it takes that song's names, but not over a title the DJ typed. Every disc of a
  set is offered.
- **Saving** goes the way of a ripped CD (`RecordingDrive` stands in for the drive): the same names, patterns,
  encoders and never writing over a file. A song's first and last 1/75 second fade, so a cut in the
  hiss doesn't click. The comment says what it was recorded from, so it can't pass for a lossless original.
- **Too loud** is four samples in a row at the very top, and only told for inputs: computer audio is as loud
  as it was made.
- **Only while GZJam is closed,** and GZJam opening stops it: computer audio would record the room's music
  too. What was recorded is kept.

### Design: GZCrate's Library and Files (#546–#549, 2.0)

Layout approved 2026-12-30 as in `docs/mockups/gzcrate-library-and-files.html`. All of it is built. How it looks is
apart from this (#550, below).

- **Why:** GZCrate listed *My music* and opened folders side by side, both as albums, and an "album" was really a
  folder. It wasn't plain what was being changed, the files or GZJam's library, and a folder inside the music
  couldn't be opened as a folder at all.
- **Two keys, Library and Files,** in place of the list of places (#515).
- **Library** (#546) is GZJam's library: *Songs* (one list, with GZJam's search and its search words, sorted by any
  column), *Albums* (as before, one per folder, which filing, covers and track numbers need) and the DJ's playlists,
  smart ones too. Playlists were only for finding songs at first; since #594 songs go in and out of them here too, and since #596 they're made here.
- **Files** (#547) is a folder tree and nothing else: the music folders first, then the rest of the computer. Any
  folder can be opened, in the music or not. A folder lists its own songs, and those below it only with
  *Subfolders too*, so clicking a drive doesn't read all of it.
- **A song is the same song in both.** One in GZJam's library is marked ♪ in Files, and the library follows its file, with its
  hearts, cues and playlists. One that isn't has only its file changed. Changes not saved belong to the song, not to
  the list it was found in, and Undo is one for both.
- **Where a save goes** (#548): in Library, two keys by Save. *Into the files*, on at first, writes the files, and the
  library follows. *GZJam's library only* keeps the change as GZJam's own song info does, and leaves the file
  alone. The status bar says which. Covers and file names are only ever in the files. This replaces the first plan
  (#76), to follow GZJam's *Write tags to files*: the choice should be in sight.
- **While GZJam is open** (#549), songs in its library wait, one by one rather than a place at a time. Save does the
  others. Nothing is written by itself when GZJam closes: the DJ presses Save. The rule stays as it was: GZCrate
  changes GZJam's library, and the files in it, only while GZJam is closed.
- **As built, Library** (#546): *Songs* opens first, with nothing selected, so a tag typed never goes to thousands of songs by
  accident; albums still open with all their songs selected. A song has one row (`SongRow`), shared by every list,
  which is what keeps its changes with it. After a save the list isn't searched again, so songs don't go from
  under the DJ. A playlist shows each song once, and says how many aren't in the music folders. *Look up* takes
  songs of one album. The search goes by GZJam's settings for `~bpm:` and the venue, which are only read.
- **As built, Files** (#547): `FilesTree` reads a folder's folders when it's opened, never ahead, and looks at the sticks every
  two seconds while Files is on. A folder in no place it lists (on a network, say) gets a line of its own. *Subfolders too*
  turns itself off when a drive is clicked. After a job the folder is listed again, so what moved out of it goes from the list.
- **One row for each song,** by its path (`MainWindow.RowOf`), whether GZJam's library has it (`SongRow.InLibrary`) or not. The jobs
  tell a `SongStore` what they did, and it tells the library only of the library's songs, so one job and one Undo do a
  folder with both. This replaced a small library for each folder opened (#515).
- **Songs outside the library** are read from their files (`FolderSongs`), and again only when a file changed. A music folder's
  path is matched as the system does, so `d:\music` and `D:\Music` are one, and its songs are never taken for strangers.
- **While GZJam is open,** Save already does the songs it doesn't have and leaves the others waiting; a tool with a library
  song among those selected waits for GZJam to close. As a job starts, the library is asked again, in case GZJam found one of
  the songs meanwhile. The rows that wait are marked, beside the dot
  so it's seen without scrolling, and a line above the songs counts them (#549), only while there are any.
- **With no library yet,** Files works with an empty one of GZCrate's own (`OwnLibrary`), and never makes GZJam's. If GZJam makes its library
  meanwhile, GZCrate stops changing files until it's opened again, as it can't tell whose songs they are.
- **As built, where a save goes** (#548): `LibraryOnlySave` keeps the tags with `LibraryDatabase.EditTags`, as GZJam's song info
  does, never marked to be written into the file later. The key is remembered (`gzcrate-save.json`) and hidden in Files. With *Library
  only* on, new covers and songs GZJam doesn't have wait, and the status bar says so; a recipe still writes into the
  files, and its window says so. The dot is GZJam's, beside the tag's name. Undo goes tag by tag, so an edit made in GZJam since
  stays. The keys are under the tags with Save (#586). The album filter is above the albums, as the search is above the songs.
- **Considered:** albums grouped by their tags (a search for `album:` in *Songs* finds those), and writing a library song's
  file while GZJam is open and leaving GZJam to notice (it could show the old tags, or have the song on a deck).

### Status: GZCrate moves songs and folders (#564, 2.0)

Approved 2026-12-30 as in `docs/mockups/gzcrate-moving.html`, and built so.

- **Why:** GZCrate could file songs by their tags (#332), but not put this one there, which is how DJs keep their folders.
- **Three ways, one result:** drag in *Files*, the keys under the folders, and *Move to…* from any list. Library has no folders
  to drop on, so there *Move to…* brings the music folders to the DJ. Dragging is never the only way, nor is a right-click.
- **It asks first,** with what goes where, and Move is the key Enter presses. Inside the music that can be turned off; it still asks
  when a name is taken, two folders become one, songs leave the library, or they come out of more than ten folders. A folder just chosen in *Move to…*
  isn't asked about again unless there's one of those.
- **Songs** move with the code that renames files (`FileRename.PlanInto`), so covers and lyrics go along and folders left empty
  go. The folder listed in Files stays when its last song goes: it may be the one songs come in by.
- **Folders** (`FolderMove`) go in one go when they can: on one drive, to a name nothing has. The library follows in one
  write, and if it can't, the folder goes back. Else it goes file by file. A folder with a link in it, or that can't all be read, stays.
- **What stays:** the music folders, a folder with one in it, the computer's own folders, and the folder GZJam downloads a server's songs to.
- **While GZJam is open** nothing moves in, into or out of the music folders. Songs elsewhere do, unless GZJam keeps something for them.
- **A change not saved goes with its song:** the row is the same row, at its new path, with its new cover if it has one (#568).
- **The drag is GZCrate's own,** as GZJam's is, since the system's follows only a mouse. What tells a drag from a scroll or a held finger is shared
  (`GZJam.UI/DragStarter`).
- **Left out:** deleting songs or folders, which came next (#570).

### Status: GZCrate deletes songs and folders (#570, 2.0)

Asked for 2026-12-30, after moving songs and folders.

- **Always asked,** unlike a move, with what the DJ would lose: songs with a heart, in a playlist, with cues or labels, or with changes not saved.
- **Into the bin, or not at all.** Windows deletes for good without a word when the bin is off for a drive or too small, so GZCrate looks at both
  first (`RecycleBin.Room`), and the shell is asked again as each file goes (`WindowsBin`). GZJam's own delete in Files (#385) uses the same
  code, and still offers to delete for good where there's no bin.
- **A folder goes as one thing,** so it's one thing to put back by hand. Songs go one by one, with Stop.
- **The library** (`LibraryDatabase.TakeOut`): the song, its hearts, cues, labels and playlist places go, so nothing shows as missing. Plays stay in
  History. `PutBack` brings back all of it, for Undo. If a file can't come back, its hearts and the rest still do, for when the DJ takes it out of the bin by hand.
- **What stays:** as in a move, the music folders, the computer's own folders and a server's songs, and all the music while GZJam is open.

### Status: a picture dropped on the cover, in GZCrate (#568, 2.0)

Asked for 2026-12-30: drop an image on the cover, as pictures in folders seem archaic.

- **A cover belongs to the song,** as its tags do. It's kept on the song's row (`SongRow.Cover`), so it's saved, reverted, marked *Waits*,
  counted and moved with the song, and a single in a mixed folder can have its own. It was for a whole folder before.
- **Into the file** (`SongCovers.SetFront`): in place of the front cover, or as the first one. The back and the disc stay. Undo puts back
  the file's tags as they were, byte for byte. With *Library only* on, covers wait.
- **The folder's own picture** (`cover.jpg`, `folder.jpg`) is replaced only if there is one and every song in the folder has the new cover
  now, so no player shows the old one. None is made. *Look up* works this way too; it made a `folder.jpg` before. *Covers…* can
  still save one, and a ripped CD still gets one, as well as the cover in each song.
- **What can be dropped** (`DroppedPicture`): a picture file, a picture, or one from a web page. Browsers hand that over as a piece of the
  page or an address, so GZCrate gets the picture from there itself, with nothing sent but its name. Any other file dropped there opens its folder,
  as in the rest of the window.
- **Ready for players** (`CoverImages.ForSongs`): JPEG and PNG stay as they are up to the size covers are kept to (1000 pixels). Bigger ones, WebP and
  photos lying on their side become a JPEG. *Keep it full size* takes the whole picture.
- **Not only by dragging:** the cover is a key with a menu, for a finger and the keyboard (Ctrl+V on it pastes).
- **What shows is what's in the file** (#580): `AlbumArtCache.LookAgain` looks up every song shown so far again after each
  save, undo or move, those just written first, and each keeps its picture until the new one is ready. The others are
  looked up too, as a folder's picture belongs to all its songs.
- **An MP3's tag made again starts empty** (#581, `SongCovers.Fresh`): TagLib# fills a new ID3v2 tag from the ID3v1 one,
  which would double every field.

### Status: GZCrate has a player (#593, 2.0)

Asked for 2026-12-31: GZCrate is where people truly curate their collection, and that means hearing it. GZJam can do the same things, above all
while DJing; doing them in both apps is on purpose. The plan, with what follows (#594 to #598), is drawn in
`docs/mockups/gzcrate-listen-and-curate.html`.

- **Out loud, but never at a dance.** GZCrate's players used to be for the headphones only. With GZJam closed there's no room to protect, so
  *Speakers* is allowed, and where it starts. The rule now: nothing sounds while GZJam is open. The player looks ten times a second, and stops and
  lets the output go (`ListenTick`). It doesn't start again by itself.
- **One choice for every window** (`PlayOutput`): *Speakers* is GZJam's main output, or the computer's usual one when that isn't there, as at home without
  the mixer. *Phones* is GZJam's headphones, and says so when they aren't plugged in: never out loud instead.
- **From memory** (`SongPlayer`, with GZJam's `SongCache`), so the file is free: tagged, renamed, moved or deleted while it's heard. A file over 300 MB plays
  from the disk, and is let go when a job starts.
- **The list it was started in is the one that plays on,** whatever is searched for meanwhile (`_playOrder`), in the table's order. Moved songs keep their
  place in it.
- **The selection goes along** only if the song heard was the only one selected and no tag is being typed: tags must never change under the DJ's hands.
- **The waveform** is GZJam's from its analysis. A song GZJam hasn't analyzed is drawn when it's played, and not stored: GZJam's
  own analysis does more. Loudness matching is GZJam's too, for songs it has measured.
- **Other windows that play** (Trim, Clean up, Duplicates) and a recording take the output, and the player waits where it was. Nothing plays while GZCrate records,
  as it may be recording the computer's own sound.

### Status: GZCrate gives hearts, energy, labels and playlists (#594, 2.0)

- **At once, not with Save** (`MarkJob`): they're GZJam's own and never in a file, so there's nothing to write, and GZJam keeps them at once too.
  Only while GZJam is closed, and after the day's backup, like all GZCrate changes there.
- **Undo takes back marks before the last save or job** (`_marks`, above `_last`): a heart given after a big save must never cost that save its Undo.
  It puts back only what's still as it was left, so a change made in GZJam since stays.
- **The player's keys are for the song heard,** never the one selected: while listening, the DJ looks at others. With no song in the player they say so.
- **A playlist gets a song once.** In GZJam adding it twice is a plan for a night; here it's nearly always a slip. Smart playlists, and a
  server's or iTunes', aren't listed.
- **A song stays in the list** when a mark means the search would no longer find it: the list must not jump under the next click. A playlist that's
  open does follow what's put in and taken out.
- **A music server** is told of hearts as from GZJam (`AddServerHeartsOut`), when GZJam is next open.
- **Added** is the file's own date, read only while its column is shown, and not stored.

### Status: GZCrate has Quick sort, its number keys (#595, 2.0)

An experiment the maintainer wants to judge in use (2026-12-31): if the keys don't earn their place they change or go. All of it is in
`MainWindow.Keys.cs` and `NumberKey.cs`, and one row of the player, so taking it out is easy.

- **Called Quick sort** (#608): "+ Number keys" didn't tell the maintainer what they were for. The menu that sets one says so in its first line, for fingers too.
- **They act on the song heard,** like the heart beside them, and never on the selection.
- **A key keeps its number** when others are taken away: fingers learn them. **+** takes the lowest number that's free.
- **A label or a playlist is a switch,** lit while the song has it. A folder key moves the file (`MoveSongsAsync`), so a second press can't take it back; Undo does.
- **A folder key doesn't ask,** as the DJ chose the folder when setting it, unless there's a warning. A folder in the music that's gone is made again: GZCrate
  takes a folder away when its last song leaves, and the key must still work.
- **Keys follow** a label's new name, a playlist's (by its id) and a folder moved or renamed here. They're kept in `gzcrate-keys.json`, on this computer.

### Status: playlists are made and changed in GZCrate (#596, 2.0)

- **GZJam's playlists, GZJam's rules:** names, folders and smart searches go through the same library methods. At once and each with Undo, as
  hearts are (`MarkJob.Playlists.cs`), and only while GZJam is closed.
- **Delete can be undone,** which GZJam can't do yet. `RemovePlaylist` and `RemovePlaylistFolder` keep what they took, and `PutBack` puts it back under the
  same number with its links to servers, so a number key set to it, and GZJam's sync, still know it. It still asks first when there's something in it.
- **The list on the left** has *+ New* on its heading, which is there even with no playlists yet: otherwise nobody would find where to make the first.
- **Order** is a column that's there only in a playlist. Songs are dragged only in that order and with no search: in any other, "here" has no meaning,
  and it says what to click. A list that changed stays scrolled where it was.
- **Delete in a playlist takes songs out of it,** and never deletes files: that's what the key does in every player. Deleting the files is in the menu.
- **A song that's in a playlist twice** is one line, as everywhere in GZCrate (one song, one set of tags), with both its places. Its first is the one moved.
- **A new playlist isn't opened,** as the next thing is to drag songs to it from the list that's open. A smart one is, to see what it found.
- **Dragging** is one piece of code for Files and Library (`MainWindow.MoveDrag.cs`): each drag says what it can go into, and why not.

### Status: BPM, filters and versions in GZCrate (#597, 2.0)

- **One copy of each rule.** What a filter writes into a search (`SearchFilters`), the filter menus (`FilterMenus`), the BPM ranges (`BpmRange.Named`) and tap tempo
  moved to the shared projects. GZJam's menus work as before.
- **One Filter key,** where GZJam has BPM, Label and Filter: the song list is narrower here, and filtering isn't done in a hurry. In a narrow window the
  count beside it goes before the search box gets too small to type in.
- **Tapping is for the song heard,** never the one selected: that's the one the DJ is tapping along to. If the next song starts meanwhile, the taps are forgotten.
  T works from anywhere in the window but a box being typed in. Held down, it's one tap.
- **Halve and Double** aren't in GZJam's menu: there a range does it. Here most wrong BPMs are off by exactly that, and nothing needs listening to.
- **Listening again** writes only what it found, a song at a time, and stops the moment GZJam opens. Undo puts back the BPM, the range and the
  analysis that were there.
- **Versions aren't folded into one row** here. Each file has its own tags to put right. The column sorts them together instead.
- **Menus filled as they open** use GZJam's `FlyoutMenus`, in the shared project now: on Windows a menu's window keeps the size it opens with.

### Status: cues are set in GZCrate (#598, 2.0)

- **GZJam's cues, by GZJam's rules:** four at most, the lowest free number first, and none within a second of another. The rules are `SongCue`'s,
  shared by both apps, and the flags are the same `SeekBar`'s.
- **On the song heard,** like the other keys under the player, and kept at once with Undo. Not for songs outside the library: they have nowhere to keep them.
- **No jumps, fades or trims here.** Those are about how a deck plays a song on the night, and are heard best there. A cue only marks a place.
- **Low windows** leave the cue keys out. C, the flags and the waveform's menu still do everything.

### Status: a tag's values listed, to give one to every selected song (#606, 2.0)

- **Why:** as in Mp3tag. One song of an album has the wrong year, and the right one is on the song beside it: typing it again is work, and a chance to get it wrong.
- **An arrow only where there's a choice:** several songs are selected and they differ. One song, or a tag they share, has a plain box.
- **The most common first,** with how many songs have each: that's nearly always the right one. *(empty)* is listed when some songs have none. At most 40.
- **What was saved stays in the list** after one is chosen, so a wrong choice is swapped without *Revert*, which forgets every other change too.
- Typing works as before, and nothing is written until Save.
- **The cover too** (#609): the songs' covers are listed in the cover's own menu, as pictures, since a file name or a size says nothing. Two are the same
  only when they're the same to the last byte. A borrowed one goes into the others as it is, even a big one, so the song it came from
  isn't written. The files are read for it in the background (the library doesn't keep which songs share a picture), so at most 500 songs.

### GZCrate's look (#550, 2.0)

Chosen 2026-12-30 from three in `docs/mockups/gzcrate-looks.html` (A, "GZJam's sibling"), and drawn for the other
screens in `docs/mockups/gzcrate-look.html`.

- **Why:** the first look, soft gray or graphite with stock controls, was plain and had little of GZJam in it.
- **GZJam's parts, not its black:** panels on a darker ground, molded keys with LEDs, sunken fields, figures in GZJam's
  digits. Slate in dark mode and aluminum in light mode, following the computer: GZCrate is a tool for the
  desk, not the gig screen. The LEDs don't glow.
- **One bright key in a window:** the one that writes (*Save*, *Rename*, *Rip*). In a tool's window it says
  how many files it will do ("Rename 12 files"). *Save* is just that: "Save 2" read as a second place to save to, and the status
  bar says how many songs are changed.
- **Color only where it means something:** a tag changed and not saved, that tag alone; what's wrong with an
  album; red for recording. An open place is a bar and its name in the accent color, as in GZJam (#377).
- **Keys are written in capitals by how they're drawn** (`Look/KeyText`): the button's own words, and what a screen reader
  says, stay as written.
- **The stock controls are styled, not each window** (`Look/Look.axaml`, colors in `App.axaml`), so a new window has the look
  without asking for it.
- **Touch** follows GZJam's *Touch mode* (`Look/TouchSizes`), read when GZCrate starts, so it's chosen once for both.
- **Narrow or low windows:** the toolbar shows its icons alone, and the record screen's keys shrink so the songs keep their room.
- **Save is under the tags** (#586), as everything it writes is typed or shown there: what's changed, where it goes, Save and
  Revert, which asks, as there's no Undo for it. The line is there with nothing changed too, so the panel doesn't jump at the first
  letter typed. *Undo* is in the toolbar: it takes back jobs that aren't about tags. Drawn in `docs/mockups/gzcrate-menus-save-trim.html`.
- **Menus by what they work on** (#587): *Tags*, *Songs*, *Library*. One *Tools* menu had grown to 20 items.
- **Track numbers in one window** (#588): as listed and from the file names are changes to save, and need no closed GZJam; two
  digits are written into the files, as a tag not saved holds a plain number. A recipe's step keeps its two choices.
- **Not chosen:** *Sleeves* (big covers, artists as a record crate's dividers) and *Workbench* (the old look, tidied up).

### Status: day mode (#616, 2.0)

A DJ asked for dark text on a white background. Settings › Screen › *Colors*: *Dark* (the default), *Light*, or *As the
computer*, changed at once.

- **Every color has a dark and a light value** (`GZJam.UI/Theme/Palette.axaml`, `ThemeDictionaries`), so every use is a
  `DynamicResource`, and colors set from code are bound to the resource (`GetResourceObservable`), not looked up once.
- **Light is GZCrate's aluminum:** the same grays, so the two apps look like siblings in light mode too. Deck colors, the
  on-air red and the green are darker, so they still read on a light panel.
- **Stays dark:** the now-playing display (`RequestedThemeVariant="Dark"`, it's for the dancers), and for now the hardware
  parts drawn in code: fader slots and caps, meters and the waveforms, like screens in a metal case.
- **Dark stays the default,** so nobody's night looks different until they choose.
