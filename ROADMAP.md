# GZJam: what it does, and what's next

GZJam is a free DJ app for social dance nights: swing, West Coast, blues, ballroom and more, on
Windows, Mac (macOS 12 and later) and Linux. Simple, intuitive and useful: what you need to play
music for dancers, without the clutter. This page is the big picture: what
GZJam can do today, what's coming, and what's being considered. It's brought up to date after each
release.

**Up to date as of 1.12.0** (10 December 2026). [Download the latest release](https://github.com/GemZombie/GZJam/releases/latest) ·
[what changed in each release](CHANGELOG.md) · [ideas and questions](https://github.com/GemZombie/GZJam/discussions) ·
[the Facebook group](https://www.facebook.com/groups/2178840716051629/)

## What GZJam does today

**Library**
- Your music folders are the library: a folder tree, with search covering everything under the
  folder you pick. Nothing to import, and GZJam never changes your music files unless you ask it
  to: by moving songs in Organize music, dragging one from the queue to a folder and saying yes, or
  writing your tag edits into them.
- The library's sources, a click apart: **My music** (your music folders), **Servers** (your own
  music servers, below) and **Files** (the computer's places and drives, and any USB stick). A
  request on a stick plays without leaving GZJam, and pulling the stick out never stops the room.
  Each song in the queue, History and a playlist says where it's from.
- New music in Files: a folder you drop songs into, sorted by when they arrived, newest first; the
  keepers moved (or copied) into My music, and the rest deleted, to the Recycle Bin.
- Double-click a song in Explorer, Finder or a Linux file manager and it plays in GZJam: on a
  deck, or only in the headphones while a song is on air.
- Organize music: two sides under the decks, to copy and move songs between your music, the
  computer's folders and USB sticks, with hearts, cues and playlists going along, and an Undo.
  *Add to my music* brings songs in from a server, Files or a stick, into the folder you choose,
  and a song dragged from the queue to a folder in My music goes there.
- Search filters: `bpm:130-150`, `~bpm:140` (within reach of the tempo slider, or as near as you choose), `artist:`,
  `year:`, `label:`, `rating:`, `energy:`, `played:` (`-played:7` leaves out the songs the room heard last week)
  and `file:`. Words in quotes are a phrase, and `OR` finds either of two (`label:balboa OR label:charleston`).
- Search puts the best matches first (title and artist), and songs that only mention your words in a
  comment last. Filters are suggested as you type, with what your library holds; a Filter button
  taps them in, a **?** shows how to search, and a typo that finds nothing gets "Did you mean...?"
- Choose the song list's columns, Grouping and Comment among them (as iTunes, Music and many
  other players keep them in the song files), and what the queue shows of each song. The queue's
  columns can be dragged into another order and width, and a narrow queue (or a thin song list
  column) gives way a part at a time rather than overlapping. The song list keeps its sort (the
  library one, each playlist its own) and its column widths between runs, and only the list
  you're working in shows its selection strongly.
- Every tag in your song files, not only the usual ones (the composer, a mood, the dance in a tag
  of your own): shown as columns you choose, and searched (`composer:ellington`, `dance:waltz`).
- Song info (right-click a song, or Ctrl+I): everything about it in one window, and its tags
  edited there, for one song or many at once (an artist's spelling across every song a search
  finds), with Undo: kept in GZJam's library, or written into the files too if you turn that on.
- Mark songs with a heart or broken heart, an energy level (low, medium, high), and your own labels,
  which show on the decks and queue too, and can be renamed.
- A queue, and a preview player on every song, to listen in the headphones without loading a deck,
  as the deck will play it: with its EQ and loudness matching.
  A song added to the queue or a playlist twice is still added, but GZJam says so, with Undo.
  Ctrl+L gives the queue the room in the middle, for a night spent reordering a long one.
  Several songs selected in the queue drag together, and the song you're previewing can still go
  in the queue from the preview bar after the list has moved on.
- Playlists: plan a set before the night, in order, saved by name, with songs from anywhere,
  even outside your music folders (they stay out of the library). Drag songs onto one (or add
  the song on a deck, or songs in the queue, from their menu), reorder it, and add it to the queue,
  shuffled if you like, or play it in one step, in place of the queue. The queue can be shuffled
  too, with Undo. The queue or a night in History can be saved as one, or copied
  out as files, in order, to a folder or USB stick.
- Playlists are a source of their own, beside My music, Servers and Files, with the whole column:
  in folders, nested and folded away, and your servers' playlists under their own headings, to
  play, keep on this computer, copy to yours, or send back.
- A song renamed or moved (in a tag editor, say), even to another of your music folders, keeps its
  marks, labels, cues, playlists and plays; one in the queue or on a deck follows it.
- Songs can be dragged straight from the file manager onto a deck or into the queue, even ones
  from outside your music folders (a song on a dancer's USB stick), and onto a playlist.
- Back up your library (hearts, labels, cues, playlists, History and Settings) to one file, and
  restore it, on another computer too, with the music somewhere else (GZJam asks where); GZJam
  also keeps a copy of its own each day it's opened.
- Start over with an empty library whenever you like; the old one is kept, not deleted.
- Album art on the decks and queue (and a library column), from the songs' files or the covers in
  their folders, to see at a glance that the right record is loaded.
- Versions of the same song (a live and a studio take, or two compilations' copies) as one row,
  the others folded under it, and a chip on the deck and in the queue to pick the one to play.
- Artist and title from file names, for old transfers and rips with empty tags but good names, and
  *Fill tags from file name* in song info to keep them, with Undo.

**Your own music server**
- Navidrome, or another server that speaks the Subsonic API, one or several (yours and a
  friend's), at home or over Tailscale: browsed and searched in the library like your own folders,
  offline too. [The guide](docs/GUIDE.md#your-own-music-server) covers setting one up.
- Its songs on the computer before the night (its playlists, and what's starred there, kept in
  step on every sync), so the room never depends on the Wi-Fi; or a song downloaded on the spot
  for the queue or a deck, waiting in its place until it's here. A Downloads window shows every
  song coming down, and why.
- A heart stars the song on the server. Downloads can go by themselves after the night or after 4
  weeks, make room on a small drive, or move to another drive, and songs moved on the server follow
  here. Add songs, or the whole server in the background, to your music for good.
- Send a playlist of yours to the server, in its order, and share a link to it for the setlist the
  next day.

**Decks**
- One deck, two, or four in the same space. One is for playing from a list: the song playing, ⏭
  for the next, and no crossfader. The queue reads as one list: what's played tonight, what's
  playing, what's next. Through the gap, the deck counts down to the next song.
- Double-click a song to put it on the deck that plays next, never the one on air.
- Compact decks for a laptop: smaller decks, so the library and queue show more songs. Or hide
  the decks, for the most songs on screen: they sit at the top of the queue, in the order the room
  will hear them, the song it hears now with its play key and time left, and what you've chosen
  the queue shows of each song, lined up with it. A switch in the top bar
  picks full, compact or hidden in one click (or a key, or the grip under the decks), as often as
  you like during a night. Beside compact decks, MAIN and PHONES lie down, the width of the mixer.
- The deck the room hears has a red on-air bar that fills as the song plays (on full-size decks).
- Tempo with key lock, a waveform of the whole song, one-button fade-out.
- A song with a long or repetitive outro fades out where you set it (*Song ends › Start fade-out
  here*), rather than stopping dead, with auto-play or playing by hand.
- Per-song EQ, with a movable mid band, and EVEN to bring an old recording's quiet and loud
  passages closer together: on a deck, or for any song from its right-click menu while preparing
  a set. GZJam suggests EVEN for the few recordings far more uneven than most, and changes nothing
  unless you choose it.
- A close-up of the song around the playhead, scrolling past beat by beat, to see the end of a
  phrase coming and find the exact spot for a cue or a jump. Zoom with the mouse wheel or a pinch;
  drag it like a record. It glides smoothly, even zoomed in tight.
- Hear a deck's song in the headphones without moving the deck, by its 🎧 or a key; or press Up
  from the queue's first song and Space, to compare the song waiting there with the queue's.
- The time readout blinks in the last 30 seconds of the song the room hears, as on CDJs.
- Protection against loading a new song over one the room is hearing. Once you've crossfaded over,
  the other deck takes the next song while it plays on quietly, with no need to pause it.
- Songs start at their first note: silence (or applause) at either end is found automatically, or
  set by hand.
- Jumps: skip a part, or play one again, at the end of a phrase, without a gap.
- Cue keys: mark up to four points in a song, then tap a numbered key to go there at once, at the
  moment you choose (wait for the end of a phrase, then go to the outro), on air too.
- Drag a song's start and end, its jumps and its cues along the waveform, by finger or mouse, on
  air too.
- A level meter on each deck, before the crossfader, so a song you're cueing is visibly too quiet
  or too loud before the room hears it.
- Nothing on a deck shifts or resizes as it starts or goes on air.
- BPM detection, with easy fixes when it's wrong, and tap tempo: tap along on a deck while you keep
  mixing.

**Mixing and sound**
- The crossfader only affects the room; each deck has its own cue button for the headphones.
- Phones mix: blend the headphones from what's cued to what the room hears, to keep an ear on the
  dancers while previewing the next song.
- Speakers and headphones on separate outputs, mono by default. On a laptop with one output, a
  splitter cable can carry both (*One output for both* in Settings): the room on the left, your
  headphones on the right.
- A booth output, for a monitor speaker at the DJ table: what the room hears, at its own volume.
- Loudness matching, so quiet old transfers and loud remasters play at about the same level, at a
  level you choose: lower leaves more headroom for a mixer or PA that distorts easily. The EQ
  panel says what it does to a song in words (*Loud recording: turned down 3 dB*), not LUFS.
- A room EQ for each venue, on the speakers only: three bands or a 10-band graphic EQ, set while
  the music plays and remembered for each venue, with the venue's own mono and matched level
  beside it. Next time, just choose where you are.
- Keys for the decks (play, CUE, load, preview, fade out), the crossfader, auto-play, MAIN and
  PHONES, search and the rest, all with Ctrl (Cmd on a Mac) or function keys, and your own keys
  for any of them in Settings › Keys, even keys on their own, which work when you're not typing.
- A level meter and a safety limiter for the speakers.
- Nothing GZJam does is heard in the room: its sound processing runs as native code, so the music
  never waits while GZJam tidies its memory; songs play from memory, so a slow drive or an
  unplugged USB stick can't interrupt one; and fades, the crossfader and the end of a song are
  handled by the sound itself, so a busy screen never holds them up. Protection against crackles
  has four levels, and every dropout is written in the activity log. On Windows, GZJam's mixing is
  first in line, in Windows' class for pro audio.
- The waveforms, times and meters show what the room is hearing, not what's still waiting in the
  output's buffers.
- Auto-play through the queue, with a gap of real silence between songs. Through the gap the
  crossfader slides over to the next deck, which counts down to starting. For classes and practice
  nights it can fade each song out after a set time, or wait for you between songs; and it can
  stop at a set time, so the night ends on time, or after this song, for an announcement, with
  the next song ready for when you press play. Repeat sends each song back to the end of the
  queue, so a playlist plays over and over, or plays one song again and again. Load another song
  onto the deck waiting to play, and the one that was there goes back to the top of the queue.
- On Windows the speakers can be GZJam's alone (a switch, for a laptop kept for gigs), so no
  notification sound reaches the room. On Linux a sound card can be used directly, for the same reason.
- Headphones (or the booth) unplugged during a night go quiet, never move to the speakers, and come
  back by themselves when plugged in again. Speakers unplugged mid-song are noticed within a couple
  of seconds, and the music plays through the computer's default output; plugged in again, it
  moves back by itself as soon as nothing is playing to the room.

**During the night**
- A now-playing screen for a second monitor or projector: the song the room hears, large, with its
  album art and the last few songs, for the dancers. Sharing the night with a DJ on another laptop,
  it can step back to the GZJam logo when your music stops.
- History: every night saved as a session, with set lists to export as text or a spreadsheet.
- When the queue ends, beside the clock: the time the music queued runs out, counting the gaps,
  song ends and fades, so you can see whether it reaches the end of the night. A *Plays at* column
  says when each song in the queue starts, from a start time you set to plan a night ahead.
- The room's song from the Windows taskbar or the Mac Dock: pause, fade out (the next song, with
  auto-play) and auto-play, without switching to GZJam.
- GZJam asks before closing while the room is hearing music. Settings has a Quit key too, for Linux
  desktops that draw no title bar.
- If GZJam crashes or the computer restarts mid-dance, the night comes back: the queue and the decks
  as they were, paused. After a normal close they come back too, each deck at the start of its song.
- With two taps to pause or fade out the deck the room hears, a stray tap (even while the screen is frozen)
  never stops the music.
- Touch: everything works by finger, with a touch mode for bigger keys and rows, and grips on the
  dividers between panels. A finger held on a position bar moves the song only when it lets go.
- Fold the library or the queue away into a slim strip, which a tap opens again.
- Full screen with F11 (on a Mac, also Ctrl+Cmd+F), and Settings with Ctrl+, or Ctrl+O (Cmd on a
  Mac). Settings are in plain words, one line each, with a **?** for more.
- On Windows and Mac, GZJam's own bar is the window's title bar, leaving more room for the decks
  and library.
- Installs as each system expects: an installer (or a `.zip`) on Windows, a `.dmg` on Mac, and on
  Linux a `.deb`, an `.rpm` or an Arch package, or a `.tar.gz` for any other.
- GZJam says quietly, at startup, when a new version is out (never during a set), and a
  [user guide](docs/GUIDE.md) covers everything, from your first song to plugging into the venue's
  mixer or PA and a checklist for the night.

**Coming from other players**
- Your iTunes or Music library, as a source of its own and kept up to date: its playlists in the
  Playlists panel, its stars as hearts, its plays in the Played column, its typed BPMs, and its
  names for songs whose files have no tags. iTunes isn't changed.
- From Mixxx: ratings, crates (as labels), playlists, history, locked BPMs and hot cues.
- From MediaMonkey, foobar2000, iTunes and most other players: playlists saved as M3U, or as text
  from iTunes (even ones made on another computer, with the music somewhere else), and the star
  ratings they keep in the song files.
- The other player's files, and your music, are never changed.

Plays MP3, FLAC, WAV, AIFF, OGG Vorbis, Opus and Apple Lossless everywhere, AAC on Windows and Mac, and WMA on Windows.

## Finished, coming in the next release

**In 2.0,** to try now in
[2.0.0-beta.6](https://github.com/GemZombie/GZJam/releases/tag/v2.0.0-beta.6). 2.0 stays in
beta until GZCrate has grown up; 1.12 is the release for your nights until then.

- [History by venue](https://github.com/GemZombie/GZJam/issues/457): each night saved with where it was, and songs
  not played *here* lately a search away
- [Who played](https://github.com/GemZombie/GZJam/issues/458): a DJ's name on their songs in History and on the set
  lists, when several DJs share a laptop
- [Saved searches as smart playlists](https://github.com/GemZombie/GZJam/issues/455): "hearts, 120–140 BPM, not
  played in 3 months", kept by name and up to date by itself
- [A microphone or line input, with talkover](https://github.com/GemZombie/GZJam/issues/121), for a laptop plugged
  straight into a PA with no mixer: a MIC key, and the music dips while you talk
- [GZCrate](https://github.com/GemZombie/GZJam/issues/76), the companion app for your collection,
  a preview in every download beside GZJam, for 2.0. A tag editor like the ones you may know:
  albums with what's wrong with their tags, the selected songs' tags edited together, track
  numbers, MusicBrainz look-ups with covers and each song's own recording year, saved into the
  files with Undo, files renamed from their tags with a pattern, every new name shown first, tags
  read from file and folder names, case fixed, words replaced, junk like web addresses taken out,
  every MP3's tags made one kind (ID3v2.3, without the old ID3v1 and APE tags), covers put into
  songs, saved beside them, or made smaller, GZJam's BPM and hearts written into the files, and
  track numbers written as 01, 02. Every tool works on one album or on the whole collection at
  once, with progress and Stop for the long jobs, and recipes save the tools you use on every new
  album, to run in one go. It backs up GZJam's library before its first change. GZJam
  itself stays as it is.
- [CDs ripped](https://github.com/GemZombie/GZJam/issues/41) in GZCrate: the CD shows beside your
  library, named by MusicBrainz or by the CD itself, and its songs go into your music folder as FLAC
  or MP3, tagged, with the cover, any trouble reading them said plainly
- [A cover from MusicBrainz for any album](https://github.com/GemZombie/GZJam/issues/514) in
  GZCrate: the album's cover and the release's side by side, the new one in place of the old in
  the folder and the songs, with Undo, and bigger than before
- [Old recordings cleaned up](https://github.com/GemZombie/GZJam/issues/275) in GZCrate: the clicks
  and hiss taken out of worn 78s and LPs, heard before and after in the headphones, and saved as a
  copy beside the song
- [Songs you already have trimmed](https://github.com/GemZombie/GZJam/issues/526) in GZCrate: applause,
  talking or silence cut off the start or end, with a fade if you like, saved as a copy beside the song
  with its cues moved to match, and [its heart and labels](https://github.com/GemZombie/GZJam/issues/533)
  moved to it if you like. It's [one picture](https://github.com/GemZombie/GZJam/issues/589) with a START and an END to
  drag, and [an MP3 can be cropped itself](https://github.com/GemZombie/GZJam/issues/590), with no loss of quality and with Undo
- [Recording](https://github.com/GemZombie/GZJam/issues/523) in GZCrate: a turntable, a cassette deck
  or a mixer, and on Windows and Linux the computer's own audio, with a side split into its songs, each
  [trimmed and faded](https://github.com/GemZombie/GZJam/issues/526) as you like, then named, tagged and
  saved like a ripped CD, [one song of an album](https://github.com/GemZombie/GZJam/issues/563) too
- [Folders outside your library](https://github.com/GemZombie/GZJam/issues/515) opened in GZCrate, such as
  Downloads or a USB stick: tidied there with every tool, then moved or copied into your music, every new
  place shown first, with Undo
- [Songs filed into folders by their tags](https://github.com/GemZombie/GZJam/issues/332) in GZCrate, a whole
  collection at once and into any of your music folders, every new place shown first, covers and lyrics
  going along, with Undo
- [Duplicates and missing files](https://github.com/GemZombie/GZJam/issues/490) found across the whole
  collection, in GZCrate: copies of a recording known by their sound and put aside, and songs whose files
  moved pointed to where they are now, hearts and playlists going along, with Undo
- [Covers and lyrics that go along](https://github.com/GemZombie/GZJam/issues/333) when you move songs in
  Organize music or from the queue, with no empty folder left behind, and Undo
- [Grouping and Comments from iTunes or Music](https://github.com/GemZombie/GZJam/issues/488), for songs
  whose files don't have them, shown, sorted and searched like the files' own
- [A new look for GZCrate](https://github.com/GemZombie/GZJam/issues/550), as GZJam's sibling: its panels and keys in slate or
  aluminum, following your computer, and covers in the album list
- [Your library in GZCrate, browsed as in GZJam](https://github.com/GemZombie/GZJam/issues/546): every song in one
  list with GZJam's search, your playlists, smart ones too, and albums as before
- [A player in GZCrate](https://github.com/GemZombie/GZJam/issues/593), to hear song after song and decide where each one
  goes, out loud or in the headphones, while GZJam is closed
- [Hearts, energy, labels and playlists in GZCrate](https://github.com/GemZombie/GZJam/issues/594), for the songs you select or the one you're hearing
- [Quick sort in GZCrate](https://github.com/GemZombie/GZJam/issues/595): number keys that put the song you're hearing in a label, a playlist or a folder with one press
- [Playlists made and changed in GZCrate](https://github.com/GemZombie/GZJam/issues/596): in order, in folders, and smart ones too
- [BPM, filters and versions in GZCrate](https://github.com/GemZombie/GZJam/issues/597): tap a song's BPM as you hear it, find songs by GZJam's filters, and say which version is played first
- [Cues set in GZCrate](https://github.com/GemZombie/GZJam/issues/598): mark places in a song as you listen, ready on GZJam's deck
- [One song's tag given to all the selected songs](https://github.com/GemZombie/GZJam/issues/606) in GZCrate, chosen from a list of what they have
- [One song's cover given to all the selected songs](https://github.com/GemZombie/GZJam/issues/609) in GZCrate, chosen from the covers they have
- [Day mode](https://github.com/GemZombie/GZJam/issues/616): dark text on a light background for daylight and bright rooms, or following the computer
- [An About window in GZCrate](https://github.com/GemZombie/GZJam/issues/614), as GZJam's: the version, the guide, and what it's built with
- [Any folder on the computer in GZCrate](https://github.com/GemZombie/GZJam/issues/547), as a folder tree, in your music or not. A song GZJam has keeps its
  hearts, cues and playlists; of the others, only the file changes
- [Tags saved into the files, or in GZJam's library only](https://github.com/GemZombie/GZJam/issues/548), as you choose
  with two keys above *Save* in GZCrate
- [Songs GZJam doesn't have saved while it's open](https://github.com/GemZombie/GZJam/issues/549), beside ones it has, which are
  marked, and wait until it's closed
- [Songs and folders moved](https://github.com/GemZombie/GZJam/issues/564) in GZCrate: dragged onto a folder, or sent there from any
  list, and folders made and renamed, with hearts, playlists and covers going along, and Undo
- [A picture dropped on the cover](https://github.com/GemZombie/GZJam/issues/568) in GZCrate, from a folder or a web page, goes
  into the songs themselves, with Undo
- [Songs and folders deleted](https://github.com/GemZombie/GZJam/issues/570) in GZCrate, into the Recycle Bin, with GZJam's library
  and playlists following, and Undo
- [Collections](https://github.com/GemZombie/GZJam/issues/573) in GZCrate aren't albums to fix, stay together when they're
  filed, and can be marked in their files so other players keep them together too
- [Save under the tags it saves](https://github.com/GemZombie/GZJam/issues/586) in GZCrate, with *Revert*;
  [three short menus](https://github.com/GemZombie/GZJam/issues/587) in place of *Tools*; and
  [one *Track numbers…* window](https://github.com/GemZombie/GZJam/issues/588) that shows every change first
- [Folders of untagged singles](https://github.com/GemZombie/GZJam/issues/516) in GZCrate are
  mixed folders, not albums to fix, and aren't looked up on MusicBrainz as one record
- [A sound card slow to start](https://github.com/GemZombie/GZJam/issues/521) is no longer logged as
  a dropout
- [Songs on a USB stick](https://github.com/GemZombie/GZJam/issues/557) are read in before they play on Windows too, so
  pulling the stick out doesn't stop the music
- [Replacing an MP3's cover](https://github.com/GemZombie/GZJam/issues/581) in GZCrate leaves its other tags as they were
- [The folder tree](https://github.com/GemZombie/GZJam/issues/583) in GZCrate stays where it was when you open a folder, and
  its [menus](https://github.com/GemZombie/GZJam/issues/584) have room at their left edge
- [GZJam closes cleanly](https://github.com/GemZombie/GZJam/issues/567) when the microphone you chose isn't plugged in
- [Writing tags](https://github.com/GemZombie/GZJam/issues/504) into a song another program has
  open for a moment waits and tries again, instead of saying it couldn't.
- [The Raspberry Pi 5](https://github.com/GemZombie/GZJam/issues/617): GZJam and GZCrate for Linux on 64-bit ARM

## Planned next

**1.12 is out** (10 December 2026): your iTunes or Music library, versions of the same song,
keys without Ctrl, Settings in plain words, and macOS 12. Fixes come as 1.12.1, 1.12.2 and so
on. Found something? Say so in
[Discussions](https://github.com/GemZombie/GZJam/discussions) or
[the Facebook group](https://www.facebook.com/groups/2178840716051629/).

**Next is 2.0**, a big one, in beta now: GZCrate beside GZJam (above), and more in GZJam itself.

Still to come, in GZCrate:
- [The computer's own audio on a Mac](https://github.com/GemZombie/GZJam/issues/523) in *Record*, which has it on Windows and Linux (above)

**After that, 2.1:**
- [One sound card with four outputs](https://github.com/GemZombie/GZJam/issues/536) for both the room and your headphones
- [The night ahead in the queue](https://github.com/GemZombie/GZJam/issues/269): a tempo curve, and quiet marks for the same artist twice, a
  big tempo jump, or the same tempo for too long
- [Songs colored by rules](https://github.com/GemZombie/GZJam/issues/124): BPM ranges, energy, a label, or any search

## Being considered

Requests and ideas, in no particular order. Each links to its discussion; add a 👍 or a comment
to one you'd use.

**Library**
- [Playlists straight from MediaMonkey 5](https://github.com/GemZombie/GZJam/issues/328), with no export, and new ones picked up at the press
  of a button
- [Compact library](https://github.com/GemZombie/GZJam/issues/75), in GZCrate: see what's still kept for songs that are gone, and clean it up
- [Folders in Organize music](https://github.com/GemZombie/GZJam/issues/325): made, renamed and moved there, and lists that notice a USB
  stick by themselves
- [A recording's condition at a glance](https://github.com/GemZombie/GZJam/issues/274): a grade
  from worn to clean, to choose between versions of a song

**Playing**
- [Dance types on songs, for ballroom](https://github.com/GemZombie/GZJam/issues/103): playlists by
  a sequence of dances, or so many of each

**Elsewhere**
- [A visiting or remote DJ](https://github.com/GemZombie/GZJam/issues/204): sign in to your own
  library on a borrowed laptop and leave nothing behind, or play a dance from somewhere else, the
  songs sent ahead to a laptop in the room
- [GZJam in other languages](https://github.com/GemZombie/GZJam/issues/102)
- [A tablet version](https://github.com/GemZombie/GZJam/issues/16), iPad first

## Decided against

- **Streaming services** (Spotify, Apple Music, TIDAL, Beatport): DJ streaming is only open to
  partner companies, and Spotify's terms forbid mixing its music. (Your own music on your own server is
  different: see [#184](https://github.com/GemZombie/GZJam/issues/184).)
- **DJ controllers (MIDI), for now:** they're made for beatmatching, scratching and live effects,
  and GZJam aims to stay simple: choosing the right song and playing it well. A controller's own sound card
  works as an output already. If you'd use one with GZJam, say so in
  [Ideas](https://github.com/GemZombie/GZJam/discussions/categories/ideas).
- **[A now-playing page on dancers' phones](https://github.com/GemZombie/GZJam/issues/456):** venue Wi-Fi often keeps phones and laptops
  apart. The now-playing screen, on a second monitor or projector, shows the song and the last few.
- **[Two rooms, one controlling the other](https://github.com/GemZombie/GZJam/issues/120):** too big for how few need it. Playing a dance
  from somewhere else is still [being considered](https://github.com/GemZombie/GZJam/issues/204).

Everything is tracked in [GitHub issues](https://github.com/GemZombie/GZJam/issues); the reasoning
behind each decision is in [docs/FEATURES.md](docs/FEATURES.md).
