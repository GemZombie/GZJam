# Testing GZJam on a real computer

The automated tests check a great deal, but not real sound cards, real speakers, a trackpad, an
unsigned download, or a whole night. This is the list to go through by hand on each computer
before 1.0, and again before a release that changes sound or packaging.

Do **Every computer** on each one, then that system's own section. A full pass takes about two
hours, most of it the night of auto-play, which can run while you do something else.

## Before you start

**You'll need:**
- Speakers or a powered monitor on a **USB sound card**, and **headphones** on the computer's own
  socket.
- A **splitter cable** (one stereo plug to two sockets, sold as a "DJ splitter" or "Y cable").
- A second speaker to act as the **booth**, if you can: any third output will do.
- A **music folder** with a few hundred songs, including MP3s, FLACs and a few M4As (AAC, and
  Apple Lossless if you have any).
- Optionally, a **Mixxx library** to import.

**Write down:** the date, the computer (make, model, Windows/macOS/Linux version), the sound card,
and the GZJam version (Settings › About).

**Report** each failure as a comment on that system's issue (Windows: a new issue; Mac: #18;
Linux: #19), with what you did, what happened, and the activity log attached:

| System | Activity log |
|---|---|
| Windows | `%LOCALAPPDATA%\GZJam\logs` |
| macOS | `~/Library/Application Support/GZJam/logs` |
| Linux | `~/.local/share/GZJam/logs` |

To leave your own library alone while trying a test build, start GZJam with the environment
variable `GZJAM_DATA_DIR` set to an empty folder: it keeps its library and settings there instead.
For a release you'd use at a dance, test your real library.

## Every computer

### Installing
- [ ] Download the release from GitHub and install it (see your system's section).
- [ ] The startup screen shows the logo, then the main window opens where it was last time.
- [ ] **Upgrading:** installed over the previous version, your library, marks, playlists, History
      and Settings are all still there.

### Library
- [ ] Add your music folder (*+ Folder*). The first scan fills the folder tree and the song list,
      with a progress line while it runs.
- [ ] Search by title, artist and folder name; try `bpm:120-140`, `~bpm:130`, `rating:yes`,
      `energy:high`, `label:`, `played:7` and `-played:7`.
- [ ] Mark songs ♥ and broken heart, set energy, add and rename a label.
- [ ] **The folder watcher:** while GZJam is open, copy a new song into the music folder. It shows
      up within a few seconds. Delete it: it goes.
- [ ] **A rename:** give a song a ♥, a label and a cue, and add it to a playlist. Rename the file
      in the file manager. After a few seconds it still has all of them.
- [ ] **Back up and restore** (Settings › Library): *Back up…* to a USB stick; it says when.
      Then change something (a heart, a playlist), *Restore…* the backup: it says what's in it and
      asks, GZJam opens again, and the change is undone. The library it replaced is in the
      "previous libraries" folder beside it. The next day, an automatic copy is in `backups`.
- [ ] Album art shows on the decks and queue for songs that have it.
- [ ] Every format plays: MP3, FLAC, WAV, OGG, M4A (AAC; on Linux an AAC song says why it can't).
- [ ] Optional: **Import from Mixxx** (Settings › Library) brings ratings, crates as labels,
      playlists, History, locked BPMs and hot cues.

### Decks
- [ ] Load songs by dragging to a deck, and by right-click › *Load to Deck 1*.
- [ ] Play, pause, the waveform and close-up scroll smoothly; zoom the close-up (wheel or pinch).
- [ ] Tempo with key lock: the song speeds up without the pitch rising.
- [ ] Set a start and end, a jump, and a cue key; drag them along the waveform. Tap a cue key on
      air.
- [ ] EQ, EVEN and the mid band change the sound, and are remembered when the song is loaded again.
- [ ] Tap tempo and the BPM menu fix a wrong BPM.
- [ ] **From the file manager:** drag a song from Explorer, Finder or the file manager onto a
      deck (it loads; one from outside your music folders too, without joining the library), and
      several songs or a folder into the queue. A file that isn't a song says so.
- [ ] Loading over a deck the room is hearing is refused (or asks, as set in Settings › Decks).
- [ ] Four decks (Settings › Decks): all four play, and the crossfader sides are 1+3 and 2+4.

### Sound and outputs
- [ ] **Speakers and headphones on separate outputs:** the room hears only the deck the crossfader
      is on; the headphones hear only cued decks and the preview. A preview is *never* heard in
      the speakers.
- [ ] **Phones mix:** turning it toward MAIN brings the room into the headphones.
- [ ] **Mono** (on by default): a song with an instrument on one side plays it on both.
- [ ] Two loud songs blended light the **LIMIT** light, and the sound doesn't distort.
- [ ] Moving the crossfader, the tempo and the volumes makes **no crackles**. If it does, set
      *Buffer size* higher and try again.
- [ ] **Splitter cable:** turn on *Split output*, with the speakers and
      headphones on the splitter. The room plays only from the left plug, the preview only from
      the right. The top bar says "Left · …" and "Right · …". If they're swapped, note which way
      round the cable was.
- [ ] **Booth** (Settings › Sound › Booth output): it plays what the room hears, follows the crossfader,
      never plays the preview, and *Booth volume* works. Choosing the speakers' own output for it
      is refused with a notice.

### Unplugging
Do each while a song is playing to the room.
- [ ] **The speakers' sound card:** within a couple of seconds GZJam says so and falls back to
      another output (never the headphones' own). Plug it back in: with a song on air, a notice
      says it switches when nothing is playing, and it does at the next gap; with nothing on air,
      within a couple of seconds ("Speakers are back on …"). Once shared (*Exclusive mode* off, the default), and once
      GZJam's alone (Windows). The log says "Speaker output stopped", with how long there was no
      sound.
- [ ] **The headphones,** while previewing a song: a notice says they're unplugged, CUE in the
      top bar says *Unplugged* with an amber light, and the preview is heard nowhere else (not the
      room, not the laptop's speakers). Plug them back in: within a few seconds "Headphones are
      back." and the preview plays in them again, with no trip to Settings. Once with a laptop
      whose jack is its own output, and once with one whose jack shares the built-in speakers, if
      there's one to hand (there the sound chip may move it to the speakers by itself: note it).
- [ ] **The booth:** the room keeps playing; the booth says *Unplugged*, and comes back by itself
      when plugged in again.
- [ ] Start GZJam with the speakers' sound card unplugged: it says so and uses another output.
      Settings › Sound lists the card first, *(not plugged in)*. Change the headphones, then plug
      the card in: MAIN switches to it by itself (the headphones change didn't forget it).

### A night
- [ ] Fill the queue (and a playlist, added to the queue) and turn on **Auto-play** for an hour or
      more, with a gap between songs. Every song starts and ends cleanly, with real silence in the
      gap, and the next deck counts down.
- [ ] Meanwhile, use the computer a little (a browser, a notification) and listen for sounds
      reaching the speakers.
- [ ] **History** shows the night as a session; export the set list as text and as a spreadsheet.
- [ ] Closing GZJam while the room hears music asks first, with *Keep playing* as the default.
- [ ] Reopen: the night continues as the same session if it's within three hours, and the queue
      is back as it was, and the decks with their songs, paused at the start, at their tempo and cue.
- [ ] **A crash:** with songs queued and a deck playing to the room, end GZJam without closing it
      (Windows: Task Manager › End task; Mac: Activity Monitor › Force Quit; Linux: `kill -9`).
      Open it again: "GZJam didn't close normally", the queue as it was, and the decks with their
      songs, paused where they were, at their tempo and cue. Nothing plays until you press play.
- [ ] Afterward, read the activity log for `ERROR` lines.

### Screen and input
- [ ] At the computer's usual scaling (and at 150% or more on a high-resolution screen), nothing
      is cut off or blurry, and the time readouts line up.
- [ ] Trackpad and mouse on the faders, crossfader and waveforms.
- [ ] On a touch screen: **Touch mode** (Settings › Screen); drag songs to decks and the queue by
      finger; the faders never jump to where you touch.
- [ ] Keyboard in the song list: Enter adds to the queue, Shift+Enter plays next, Space previews.

## Windows

- [ ] **The installer** (`…-windows-x64-setup.exe`): "Windows protected your PC" › *More info* ›
      *Run anyway*. It installs without asking for an administrator.
- [ ] **The portable `.zip`:** unpacked anywhere, `GZJam.exe` runs.
- [ ] **Exclusive mode** (Settings › Sound, on by default) with a USB sound card chosen
      by name: a notification or a browser video makes **no sound** in the speakers while GZJam is
      open; after closing GZJam they play there again.
- [ ] The same with the **splitter cable**: still GZJam's alone.
- [ ] With the speakers also Windows' default output, Settings › Sound says other programs may
      refuse to play while GZJam is open; check that's what happens, and that choosing another
      default in Windows' Sound settings lets them play again.
- [ ] The title bar: GZJam's own top bar moves the window, double-click maximizes, and the
      minimize, maximize and close keys work.
- [ ] **Uninstall** (Settings › Apps): GZJam goes, and reinstalling finds your library still there.

## macOS

- [ ] **The disk image:** the right one for the Mac (`arm64` for Apple Silicon M1 and later, `x64`
      for Intel). Drag GZJam to Applications.
- [ ] **First launch:** the warning that it can't be checked › System Settings › Privacy &
      Security › *Open Anyway*. The next launch opens without asking.
- [ ] If the music is in Music, Desktop, Documents or Downloads, macOS asks to allow access: allow
      it, and the scan finds the songs. Note if it never asks and finds nothing.
- [ ] **AAC and Apple Lossless** (`.m4a`) play.
- [ ] **Outputs:** the Mac's own output and a USB sound card are both listed with clear names, and
      a preview never reaches the speakers.
- [ ] **Trackpad:** two-finger scrolling in the lists, pinch to zoom the close-up, and dragging the
      faders.
- [ ] **Cmd** (not Ctrl) for the shortcuts that use it. Cmd+Q, like the close key, should ask
      first while the room hears music.
- [ ] The title bar: the traffic lights work, and GZJam's top bar moves the window.
- [ ] Sleep: close the lid mid-song, open it again, and play resumes or can be restarted.

## Linux

- [ ] **The package for the system** (`.deb`, `.rpm` or Arch's `.pkg.tar.zst`): it installs, GZJam
      appears in the app menu with its icon, and `gzjam` starts it. Removing the package removes
      GZJam, and keeps its settings and library.
- [ ] **The tarball:** unpack, `./install.sh`, and GZJam appears in the app menu with its icon and
      description. `./install.sh --uninstall` removes it.
- [ ] **Outputs** (Settings › Sound): "Default" (through PipeWire or PulseAudio), "Built-in: …"
      for the computer's own outputs, and USB cards by name.
- [ ] **A sound card directly:** choose the USB card's own entry as the speakers. Desktop sounds (a
      notification, a browser) stay **out** of it.
- [ ] Switching the speakers between outputs lets go of the old one (another program can use it).
- [ ] **The library watcher** on a large library: songs added while open still show up. If not,
      the inotify watch limit may need raising (`fs.inotify.max_user_watches`).
- [ ] **The window:** under a tiling compositor (Hyprland) and a regular desktop (GNOME or KDE).
      Closing it with no title bar (#55).
- [ ] **Fonts:** the readouts fall back to DejaVu Sans Mono and still line up.
- [ ] AAC songs are listed and say why they can't play.

## GZCrate: Files

On each system.
- [ ] The tree has your music folders, Downloads, the drives (on Windows) and a USB stick, which comes and goes as you
      plug it in and pull it out. Go to a folder with *File › Open a folder…*, and to another by dragging it in.
- [ ] In a music folder every song has a ♪. Copy a new song in while GZJam is closed: it has none.
- [ ] Change a tag on both kinds together, *Save*, then *Undo*. Do it again and open GZJam: hearts and cues are as they were.
- [ ] With GZJam open and playing: change tags on both kinds and save. The one without ♪ is saved, the other
      is marked *Waits*. Close GZJam: the mark goes in a moment, and *Save* writes it.
- [ ] *Add to my music…* from the stick offers to copy, from Downloads to move. The songs show in GZJam by
      themselves, open or closed.
- [ ] Move an album from another drive (not the one your music is on), then *Undo*: every song is back.
- [ ] Pull the stick out while copying: GZCrate says which songs couldn't be, and no `.partial` file is left.
- [ ] Close GZCrate and open it again: *Files* opens where it was, and a stick that's gone says so.
- [ ] **macOS:** if it asks to allow access to Downloads or the stick, allow it: the songs are listed.

## GZCrate: listening

On each system, with GZJam closed, and a main output and headphones chosen in its settings.
- [ ] Double-click songs in *Library* and *Files*: each starts within a moment, with its waveform, and nothing stutters while
      you search, scroll and save tags.
- [ ] *Speakers* and *Phones* change over while a song plays, and it goes on from the same place. Unplug the headphones: *Phones* says so, and nothing
      sounds from the speakers. Unplug the main output: *Speakers* plays through the computer's own.
- [ ] Let a song end with *Play on* lit: the next one starts, and its tags show. Type in a tag as a song ends: what you type stays.
- [ ] Rename, move and delete the song that's playing. *Undo* brings it back.
- [ ] Open GZJam while a song plays: it goes silent at once, and GZJam plays normally, with exclusive mode on too (**Windows**).
- [ ] By finger: the waveform, the keys and the volume.

## GZCrate: hearts, labels and playlists

On each system, with a copy of your library (`GZJAM_DATA_DIR`), and GZJam closed.
- [ ] Listen through ten songs and give them hearts, energy, labels and playlists, by key, mouse and finger. Nothing stutters, and *Undo* takes each back.
- [ ] Open GZJam: they're all there. In GZCrate the keys are off while it's open.
- [ ] Select some hundred songs and put a label on them: it takes a moment at most.
- [ ] Drag columns and turn some off, and open GZCrate again: they're as you left them, in *Library* and in *Files*.

## GZCrate: playlists

On each system, with a copy of your library (`GZJAM_DATA_DIR`), and GZJam closed.
- [ ] Make a folder, a playlist in it and a smart playlist from a search. Fill the playlist by dragging songs onto it.
- [ ] Put a playlist of some fifty songs in order by dragging, by mouse and by finger. The list scrolls near its top and bottom, and stays put when you let go.
- [ ] Press **Delete** in a playlist: the song is out of it, and its file is still there.
- [ ] Delete the folder, then *Undo*. Open GZJam: it's all as it was, in the same order.

## GZCrate: BPM, filters and versions

On each system, with a copy of your library (`GZJAM_DATA_DIR`), and GZJam closed.
- [ ] Open *Labels*, *Playlists*, *Filter*, *+* and *Listen again*, and right-click a song and a Quick sort key: each menu is whole, the first time too.
- [ ] Play a song through the speakers and tap along with **T**, then on the pad by finger. It's within 1 BPM of GZJam's for a steady song.
- [ ] Select an album and listen for its BPM again in a range. The music plays on without a stutter. Open GZJam meanwhile: it stops.
- [ ] *Undo* it. Open GZJam: the BPMs are as they were.
- [ ] Choose a version to play first. In GZJam it's the one on the song's row.

## GZCrate: cues

On each system, with a copy of your library (`GZJAM_DATA_DIR`), and GZJam closed.
- [ ] Mark four cues in a song: with **C**, *+ Cue* and the waveform's menu, by mouse and by holding a finger on it. Go to each: the music goes on from there.
- [ ] Drag a flag, by mouse and by finger. The song doesn't jump.
- [ ] Open GZJam and load the song: its cues are at the same places.

## GZCrate: Quick sort

On each system, with a copy of your music and library, and GZJam closed.
- [ ] Set keys to two labels, a playlist and a folder, and sort twenty songs with them and **N**, with the keyboard only, the number pad too. Is it faster than the menus?
- [ ] Do it again by finger, and hold a key to change what it does.
- [ ] In *Files*, go through a folder of downloads with a folder key: each song moves and plays on, and **N** goes on with the folder.

## GZCrate: moving songs and folders

With a copy of a few albums as the music folder, and GZJam closed:

- [ ] In *Files*, drag two songs onto another folder, by mouse and by finger. A closed folder opens when rested on, and the folders scroll near the
      top and bottom. Open GZJam: the hearts, cues and playlists are as they were.
- [ ] Drag a folder with a cover and folders in it onto another, then *Undo*.
- [ ] Move a big folder to another drive, and press *Stop* halfway: every song is whole, in one place or the other. *Undo*.
- [ ] Have a song of the folder open in another program, and move the folder: GZCrate says why it stayed.
- [ ] Rename a folder, changing only its capitals.
- [ ] In *Library*, search, right-click two songs, *Move to…*, and find the folder by typing. By finger: hold a song, let go, and the menu opens.

## GZCrate: deleting songs and folders

On each system, with a copy of a few albums as the music folder, and GZJam closed:

- [ ] Delete two songs: they're in the Recycle Bin or Trash. *Undo*: they're back, and gone from the bin. Open GZJam: hearts and playlists are as they were.
- [ ] **macOS:** *Undo* takes them out of the Trash. If macOS doesn't allow it, GZCrate says to take them out yourself.
- [ ] Delete a folder, and put it back from the bin by hand.
- [ ] Delete a song on a USB stick: GZCrate says there's no Recycle Bin, and it stays.
- [ ] **Windows:** in the Recycle Bin's properties choose *Don't move files to the Recycle Bin*: GZCrate deletes nothing, and says why.

## GZCrate: a picture on the cover

On each system, with copies of songs:

- [ ] Drag a picture from a folder onto the cover: it's outlined, then shows the picture. *Save*, and another player shows it.
- [ ] Drag one from a web page, in Chrome or Edge, in Firefox, and in Safari on a Mac.
- [ ] Copy a picture in a browser, press the cover, *Paste a picture*. By finger: tap the cover and choose one.
- [ ] *Undo*: the other player shows the old cover again.
- [ ] *Save*: the new cover still shows, beside the tags and in the album list. *Undo*: the old one is back.

## GZCrate: collections

- [ ] In *Albums*, an album by many artists says *Collection* in gray, and *Only to fix* doesn't list it.
- [ ] Copy one to a test folder and mark it (*Tags › Collection by various artists…*): iTunes, Music or MediaMonkey
      shows one album by Various Artists, not one for each artist. *Undo* in GZCrate takes it back.
- [ ] Mark it again: *Tags* now has a tick beside it. Choose it once more, and the mark comes off.

## GZCrate: where a save goes

- [ ] In *Library*, choose *Library only*, change a genre and *Save*. GZJam shows the new genre, with a dot in the song's
      info, and another player still shows the old one. *Undo* in GZCrate, with GZJam closed, takes it back.
- [ ] Change it again with *Into the files* on: the other player shows it, and the dot is gone.
- [ ] Close GZCrate with *Library only* on and open it again: it's still on.

## A microphone or line input

On each system, with the speakers turned low at first.
- [ ] Choose a USB microphone in Settings › Sound: the bar moves as you speak, and nothing is heard until MIC is on.
- [ ] MIC on while a song plays: the music dips as you start, and comes back when you switch it off, with no click.
      Nothing in the headphones.
- [ ] Talk over a song: is the delay easy to live with? Note what Settings says it is.
- [ ] Leave it on for ten minutes: no crackles in the voice or the music, and no more delay than at first.
- [ ] Unplug it while it's on: the music comes back, and GZJam says so. Plug it in: MIC works again, and is off.
- [ ] Unplug the speakers' sound card with MIC on: the music and the voice move to the other output.
- [ ] With the booth, and with split output: the voice is in the room's side only.
- [ ] **Windows:** with exclusive mode on, choosing a microphone shares the output, and *None* takes it back.
- [ ] **macOS:** it asks for the microphone once, and after an update says whether it asks again.
- [ ] **Linux:** the card's own input, and *The desktop's usual input*.

## GZCrate: duplicates and missing files

On each system, with GZJam closed.
- [ ] Copy an album's folder inside your music, and convert one of its songs to another format: *Find duplicates…*
      lists them all. *Play* sounds, and going to the other copy keeps the moment.
- [ ] Put them aside, open GZJam: the songs kept have the hearts and playlists. Close it, and *Undo* in GZCrate.
- [ ] Rename a folder and change a song's tags in another program with GZJam closed: *Find missing files…* finds
      what was in a playlist, and the playlist plays in GZJam again.
- [ ] Unplug a drive with a music folder on it: its songs are said to be not connected, not missing.

## GZCrate: ripping a CD

On each system with a CD drive, with GZJam closed.
- [ ] Put a CD in: *Rip CD* shows it, with its songs and names. Nothing comes up by itself.
- [ ] Rip a whole CD as FLAC, another as MP3: the songs play to their ends in GZJam, with their tags
      and cover, and the CD comes out when it's done.
- [ ] **A scratched CD:** songs with trouble are named, and the rest are ripped.
- [ ] *Stop* halfway, and take the CD out halfway: no `.partial` file is left, and GZCrate says why.
- [ ] **Linux:** the drive is found without extra rights (some systems want you in the `cdrom` or
      `optical` group).
- [ ] **macOS:** the CD in the Finder is the one GZCrate shows, with the right number of songs, and
      the artist too where the CD names one. If macOS asks to allow access to the CD, allow it.

## GZCrate: recording

On each system, with GZJam closed.
- [ ] Plug a USB turntable or mixer in with *Record* open: it shows in the list by itself. Choose it and
      its level moves. Unplug it: GZCrate says so.
- [ ] Record a side of a record: the songs are split at the gaps, and none starts late or ends early.
      *Record more* goes on with the other side.
- [ ] Unplug it while recording: what was recorded before that is there.
- [ ] *Play* sounds in the headphones chosen in GZJam, from the split chosen.
- [ ] Drag a song's start and its end by their grips, by mouse and by finger, and give it a fade out: *Play
      end* stops where the grip is, with the fade, and the saved song ends the same way.
- [ ] Save the songs: they play in GZJam to their ends, with names, cover and the comment.
- [ ] Record one song from the middle of an album and find the album with *Search by name…*: it's named and
      numbered as that song, or GZCrate asks which it is. Pick another with ▾, by finger too.
- [ ] Close GZCrate without saving: the recording is there the next time.
- [ ] Open GZJam while recording: it stops, and what was recorded is kept.
- [ ] **Windows and Linux:** record the computer's own audio for a few minutes, with a pause in it, and
      compare it by ear with the original. The pause is as long as it was.
- [ ] **macOS:** it asks for the microphone once, and after an update says whether it asks again. With *Don't
      Allow*, GZCrate says there's no sound and why that may be.

## GZCrate: trimming a song

On each system, with GZJam closed.
- [ ] Give a live song two cues in GZJam, one in the applause at its end. In GZCrate, *Songs › Trim song…*: drag
      START and END, by mouse and by finger, then close up with *Look at*. It says the cue in the applause goes.
- [ ] *Play start* and *Play end* play where *Speakers* or *Phones* says, and sound clean, with and without fades.
- [ ] *Over the MP3*, *Crop*: the song is shorter, plays cleanly to its end in GZJam and in another player, and has its tags, cover
      and heart. The old one is in the Recycle Bin (Trash), and *Undo* brings it back. On a USB stick with no bin,
      only the FLAC is offered.
- [ ] *As a new FLAC*, *Crop*, then open GZJam: the copy is another version of the song, and its cue is at the same note.
      *Undo* in GZCrate takes the copy away.
- [ ] Open GZJam while it plays: it goes silent, and GZJam plays normally.

## GZCrate: cleaning up old recordings

On each system, with GZJam closed, headphones chosen in its settings, and *Phones* lit under the songs.
- [ ] Select a few old songs, *Songs › Clean up old recordings…*: Space plays in the headphones, not
      the speakers. C goes between original and cleaned with no gap or click.
- [ ] Moving the slider while it plays changes the hiss a moment later.
- [ ] Unplug the headphones: *Play* says they aren't plugged in, and nothing sounds.
- [ ] Open GZJam while it plays: it goes silent, and GZJam plays normally.
- [ ] *Save copies*: they play in GZJam to their ends, with tags and cover. *Undo* takes them away.
