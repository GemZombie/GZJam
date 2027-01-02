# What's new in GZJam

What changed in each release, newest first. Downloads are on the
[Releases page](https://github.com/GemZombie/GZJam/releases).

<!--
Each pull request adds what a DJ would notice to "## Unreleased", under "New", "Changed" and
"Fixed" as needed. Releasing renames it "## <version> (<date>)" and starts a new, empty one. The
release workflow refuses a version that has no section, and uses the section as the release's
notes (tools/release-notes.sh). Bring ROADMAP.md up to date at the same time: it's the big
picture, this is what changed. The whole routine: docs/RELEASING.md.
-->

## Unreleased

Nothing yet since 2.0.0-beta.6.

## 2.0.0-beta.6 (2027-01-02)

A beta of 2.0, with two things DJs asked for: **day mode**, dark text on a light background for a bright room, and
**GZJam on a Raspberry Pi 5**. 1.12 is still the release for your nights while 2.0 is in beta. Try it at home first,
and say what feels wrong.

GZJam, new:

- **Day mode: dark text on a light background** (#616), for playing in daylight or a bright room. Choose *Light* under
  Settings › Screen › *Colors*, or *As the computer* to follow its light or dark mode. Dark stays the default, and the
  now-playing display for the dancers stays dark.
- **GZJam and GZCrate for the Raspberry Pi 5** (#617), and other Linux computers with a 64-bit ARM processor: the same
  packages as for Linux, with names ending `-linux-arm64`, such as a `.deb` for Raspberry Pi OS. New, so play a few hours at home
  before a night. The Pi has no headphone jack: cueing needs a USB sound card.

GZCrate (#76):

- **About GZCrate shows what GZJam's About does** (#614): *Help › About GZCrate* opens a window with the version, who made it,
  links to the user guide and GitHub, and what GZCrate is built with, with the full license texts. Before, it only put a line in the status bar.

## 2.0.0-beta.5 (2027-01-01)

A beta of 2.0, and a big one for **GZCrate**: a new look, your whole library and any folder on your computer to browse,
and a player, so you can listen through your songs and give them hearts, labels, playlists and cues as you go. Move and
delete songs, drop a cover on them, and crop an MP3 with no loss of quality. GZJam itself gets two fixes. 1.12 is still
the release for your nights while 2.0 is in beta. Try it at home first, and say what feels wrong.

GZJam, fixed:

- **Songs on a USB stick are read in first on Windows too** (#557): GZJam listed the stick, but didn't know
  its songs were on it, so they played straight off it, and pulling the stick out stopped the music. A music
  folder that is a whole drive, such as `E:\`, is known by its songs everywhere now, too.
- **GZJam closes cleanly without its microphone** (#567): with the microphone you'd chosen not plugged in, GZJam ended
  with an error as you closed it.

GZCrate (#76):

- **A new look, as GZJam's sibling** (#550): GZJam's panels, keys with lights and sunken fields, in slate when
  your computer is in dark mode and in aluminum when it's in light mode. Albums show their covers in the
  list. One bright key in each window is the one that changes your files. In the song list only the tag you changed is colored, not the whole row, and the track,
  title, artist, album, year and genre come first. With *Touch mode* on in GZJam, GZCrate's keys
  and rows are finger-sized too, from the next time you open it.
- **Listen through your collection** (#593): a player under the songs, in *Library* and in *Files*, with each song's
  waveform to click in. Double-click a song, or press Enter; Space pauses, N goes to the next song, and ← and → go 10
  seconds back or on. With *Play on*, the next song in the list starts by itself. It plays out loud or in the headphones, as you choose with
  *Speakers* and *Phones*, and *Trim*, *Clean up* and the others follow that choice. Tag, rename or
  move a song while you hear it. It works while GZJam is closed, and goes silent the moment GZJam opens.
- **Hearts, energy, labels and playlists in GZCrate** (#594): give them to the songs you select, or to the one you're hearing
  with the keys under the player (H for a heart, X for a broken one, E for energy). They're GZJam's own, kept at once, and
  *Undo* takes each back. The song list shows them too, with when each song was last played and when it arrived, and
  *View › Columns* turns off what you don't need. Drag the columns into the order you like, and they stay so.
- **Quick sort: one press files the song you hear** (#595, #608): in GZCrate, set 1 to 9 under the player to a label,
  a playlist or a folder. One press puts the song there, and the key lights up while it has it. Press it again to take
  the song off a label or playlist. A folder key moves the file, and the song plays on.
- **Make and change playlists in GZCrate** (#596): press *+ New* beside *Playlists* for a playlist, a smart playlist or a folder to
  keep them in. Drag songs onto a playlist to add them, and up or down in it to put them in order. Right-click a playlist to
  rename, move or delete it, or to change what a smart one searches for. *Undo* takes back each change. Close GZJam first.
- **Put a wrong BPM right as you listen** (#597): press **T** along with the song in GZCrate's player, then **Enter**. The *BPM* key
  there also halves or doubles it, takes one you type, or has the song listened for again. For many songs at once, select them and
  right-click › *BPM*.
- **Filter your songs in GZCrate** (#597): *Filter* beside the search box has GZJam's filters: BPM, label, energy, hearts, when you
  played a song, and the year. *Near the song you hear* finds songs of about its BPM.
- **Versions of one song in GZCrate** (#597): right-click a song › *Versions* to hear each one and choose the one GZJam plays
  first. Put together versions GZJam missed, or take one out that isn't. The *Versions* column shows how many a song has.
- **Set cues in GZCrate** (#598): press **C** as you listen, or right-click the waveform, to mark up to four places in a song. They're
  GZJam's cues, so they're on the deck on the night. Drag one to move it, and tap its number to go there.
- **Give all the selected songs one song's tag** (#606): where the songs differ and a tag says *< keep >*, the arrow in its box lists
  what they have, such as the years of an album's songs. Choose one and they all get it. *< keep >* in the list puts each song's own back.
- **Give all the selected songs one song's cover** (#609): when their covers differ, or some have none, press the cover. The covers
  they have are listed as small pictures. Choose one and they all get it, with *Save*. *Undo* brings the old ones back.
- **Browse your library as in GZJam** (#546): *Songs* lists every song, with GZJam's search box, its search words and
  suggestions, and columns to sort by, now with hearts, BPM and length. *Albums* is the list you know, and your
  playlists are there too, smart ones as well. Changes you haven't saved belong to the song, so they're still
  there after another search or in its album, and one Save and one Undo do them all.
- **Any folder on your computer, as a folder tree** (#547): *Files* has your music folders at the top, then
  Downloads, your drives and USB sticks. Choose a folder and its songs are listed, with *Subfolders too* if you
  like. ♪ marks the songs in GZJam's library: when you save, the library follows, with their hearts, cues and
  playlists. The others have only their files changed. A folder can hold both, and one Save and one Undo
  do them all. While GZJam is open, Save does the songs it doesn't have, and the others wait. This replaces the list of
  opened folders; *Add to my music…* works as before. Files works before GZJam has made a library, too.
- **Tags into the files, or in GZJam's library only** (#548): two keys above *Save* choose. *Into the files* works as
  before. *Library only* keeps the tags in GZJam, as its song info does, and leaves the files as they are. A dot
  marks a tag the file doesn't have, and Undo takes back either kind. The box that filters albums is now above their list.
- **See what waits for GZJam** (#549): while GZJam is open, changed songs in its library are marked *Waits*, and a line above the
  songs says so. Close GZJam and press Save for the rest: nothing is written by itself. Closing GZCrate with songs still
  waiting asks first.
- **Move songs and folders** (#564): in *Files*, drag songs or a whole folder onto a folder, by mouse or finger, or use the
  keys under the folders to make, rename and move them. In *Library*, right-click songs or an album and choose *Move to…* (Ctrl+Shift+M). GZCrate
  says what will happen first, and inside your music you can tell it to stop asking. Hearts, cues, plays and playlists
  go along, so do covers and lyrics, nothing is ever written over, and Undo puts it all back.
- **Drop a picture on the cover** (#568): select the songs and drag a picture onto their cover, from a folder or a web page, or
  press the cover to choose or paste one. *Save* puts it into the songs themselves, and Undo brings the old covers back. A single in
  a mixed folder can have a cover of its own. A cover from *Look up* goes into the songs now too, instead of beside them as `folder.jpg`.
- **Delete songs and folders** (#570): right-click and choose *Delete…*, use the *Songs* menu, or press Delete. GZCrate asks
  first, and says how many have a heart or are in your playlists. A file another program has open for a moment is tried again (#576).
  They go to the Recycle Bin (the Trash on a Mac and Linux), never away for
  good, and Undo brings them back with their hearts, cues and playlists.
- **Collections aren't a problem to fix** (#573, #578): an album by many artists says *Collection · 20 artists* in gray and stays
  out of *Only to fix*. One band's album with a few guests and no album artist is still listed there. *Rename files* keeps a
  collection together under *Various Artists* instead of giving each artist a folder. *Tags › Collection by various artists…*
  writes *Various Artists* and the compilation tag into the files, for one album or all of them at once, so other players
  keep them together too. A tick shows what's marked now; choose it again to take the mark off. Undo puts the files back.
- **Save sits under the tags it saves** (#586), with how many songs are changed, where the tags go, and *Revert*, which asks
  first. *Undo* stays at the top, as it also takes back moves, deletes and copies.
- **Three short menus in place of *Tools*** (#587): *Tags*, *Songs* and *Library*, each named for what it works on. The
  shortcuts are the same. *Trim song…* is in the songs' right-click menu too.
- **One *Track numbers…* window** (#588) in place of three menu items and *Number tracks*: number songs as they're listed, from their
  file names, or with two digits, and see every change first.
- **Record one song of an album, or only side B** (#563): GZCrate finds which of the album's songs they are by their lengths,
  or you pick the song from the album's list, and it's saved with its number on the album.
- **Trim a song in one picture** (#589): drag *START* and *END*, look closer at either one, move them by a tenth of a second with
  the arrows, and press *Crop*. Before, there were two pictures of the same song with small grips under them.
- **Crop an MP3 over itself, with no loss of quality** (#590): the MP3 gets shorter and nothing in it is encoded again, so it
  sounds just as it did, fades too if you want them. Its tags, cover, heart and playlists stay, its cues move along, and the MP3 as
  it was goes to the Recycle Bin (the Trash on a Mac and Linux), where Undo gets it back. You can still save a new FLAC beside it
  instead, as for every other kind of file.
- Fixed: years and track numbers sort as numbers, 2 before 10.
- Fixed: a new cover shows after *Save*, and the old one after Undo (#580). Before, GZCrate showed the cover it had first
  found until you opened it again.
- Fixed: replacing an MP3's cover, or making it smaller, wrote its other tags twice, and could cut a long title or album
  name short (#581).
- Fixed: the words in GZCrate's menus have room at the left edge (#584).

## 2.0.0-beta.4 (2026-12-29)

A beta of 2.0: **GZJam gets a microphone**, smart playlists, and History that knows where you
played and who played; **GZCrate** records your records and tapes, trims and cleans up songs,
finds duplicates and missing files, and files your whole collection by its tags. 1.12 is still
the release for your nights while 2.0 is in beta. Try it at home first, and say what feels wrong.

GZJam, new:

- **History knows where you played** (#457): with a venue chosen in the room EQ, the night is saved with its
  name, and *Only nights at* in History's ⋯ menu lists one venue's nights alone. Search for
  `-played-here:30` (or Filter › *Played at* your venue) to leave out what its regulars heard in the last month,
  wherever else you've played since. For nights before this, set the venue from the ⋯ menu.
- **Who played** (#458): when DJs share a laptop, choose who's playing in History's ⋯ menu, and tap
  the DJ key at each handover. History and the set lists, as text or a spreadsheet, show each DJ's songs under
  their name. Right-click songs › *Played by* puts them right.
- **Grouping and Comments from iTunes** (#488): with your iTunes or Music library on, a song whose file
  has no Grouping or comment (a WAV, say) shows the ones iTunes or Music keeps, in the *Grouping* and
  *Comment* columns and in searches such as `grouping:balboa`. They follow what you change there. A
  file's own tags win, and so does anything you type or empty in GZJam.
- **Smart playlists** (#455): keep a search by name and it updates itself. Search or filter My music, say
  `rating:yes bpm:120-140 -played:90` for songs you love, at a medium tempo, that you haven't played in three
  months, then choose Filter › *Save as smart playlist…*. It's listed with your playlists, with a magnifier.
  Open it, play it or add it to the queue, shuffled or not, and it holds whatever matches right then. Sort its
  list by any column and it's played in that order.
- **A microphone or line input** (#121), for a laptop plugged straight into a PA with no mixer. Choose it in
  Settings › Sound, and the mixer gets a **MIC** key (Ctrl+T, Cmd+T on a Mac) and a level. While it's on, the
  room and the booth hear you and the music dips; switch it off and the music comes back. It's never in your
  headphones, the limiter keeps a shout from distorting, and it's always off when GZJam starts. On Windows,
  exclusive mode is off while a microphone is chosen.

GZJam, fixed:

- A search with *either one* and another word, such as `basie OR hootie blues`, found nothing new: the list
  stayed as it was. It works now.
- Adding thousands of songs to the queue at once held the window up for several seconds. Now it's immediate.

GZCrate (#76):

- **Clean up old recordings** (#275): takes the clicks and hiss out of songs from worn 78s and LPs.
  Select songs and choose *Tools › Clean up old recordings…*, listen to each in your headphones
  before and after (C goes from one to the other, at the same moment of the song), and set how
  much hiss to take out. The cleaned song is saved as a FLAC copy beside your file, with its tags
  and cover and "(cleaned)" in its name, and *Undo* takes the copies away. Your own files never
  change. It works while GZJam is closed, on Windows, Mac and Linux.
- **Trim a song you already have** (#526): a live track with a minute of applause, or a long silence at
  the end. Select it and choose *Tools › Trim song…*, drag its start and end in the picture, add a fade in
  or out, and hear both ends just as they'll be saved. The shorter song is saved as a FLAC copy beside
  your file, with its tags and cover and "(trimmed)" in its name; its heart, energy, labels, EQ and BPM go
  along, and its cues and jumps move to the same places in the music. The heart, energy and labels can move
  to the copy instead, so only the copy comes up when you look for songs by them (#533). *Undo* takes the copy away, and your own file
  never changes. It works while GZJam is closed.
- **Record your records and tapes** (#523): *Record* (Ctrl+E) takes a turntable, a cassette deck or a
  mixer, by USB or the line input, and on Windows and Linux what the computer itself is playing. Check
  the level first, then record a whole side: when you stop, it's split into its songs at the gaps, with
  the silence around them left out. Drag a split to move it, press *Play* to hear it, and *Record more*
  goes on with the other side. Trim any song by dragging its start and end, with a fade in or out where
  applause is cut short, and hear both ends just as they'll be saved (#526). Then name the songs, or
  find the album on MusicBrainz, and save them like a ripped CD: as FLAC or MP3, tagged, in your music
  folder and GZJam's library, with a comment that says what they were recorded from. A recording you
  haven't saved is still there if GZCrate closes, or the computer goes down.
- **Folders outside your music** (#515): *Open a folder…* (Ctrl+O), or drag one in, to tidy a download or a
  USB stick before it's in your collection. It's listed above the albums, beside *My music*, until you
  close it, and every tool works on its songs, while GZJam is open too. Then *Add to my music…* (Ctrl+M)
  moves the songs you select into your music folders, or copies them, as you choose (off a USB stick it
  offers to copy), with the names they have or named from their tags. Every new place is shown first,
  nothing is written over, the album's picture goes along, and *Undo* puts them back.
- **File your whole collection by its tags** (#332): *Rename files* with a pattern like
  `%albumartist%/%album%/%track% - %title%` now files songs into folders in any of your music folders, not
  only the one they're in. Select *Whole collection* to do them all at once. Covers, lyrics and cue sheets
  go along, folders left empty are removed, and *Undo* brings it all back. It warns you before an album with
  several artists and no album artist is split up, and remembers your pattern for next time.
- **Find duplicates** (#490): *Tools › Find duplicates…* finds the same recording saved more than once,
  whatever the format or the file's name, by its sound from start to end, so a live take, another
  version or a remaster isn't taken for a copy. Each song's copies are listed with the best one ticked;
  hear any of them in the headphones, at the same moment of the song. A song on two albums stays on
  both unless you say otherwise. The other copies move to a folder outside your music, nothing is
  deleted, and their hearts, cues, playlists and plays go to the one you keep. *Undo* puts it all back.
- **Find missing files** (#490): *Tools › Find missing files…* lists the songs in your playlists and
  History, and the ones you marked, whose files aren't where they were, and finds where they went: moved,
  renamed, or saved in another format. Look in another folder or drive too, or choose the file yourself.
  Their hearts, cues, playlists and plays then go to the file they are now, with *Undo*.

GZJam:

- **Covers and lyrics go along when you move songs** (#333), in Organize music and from the queue to a
  folder. A song takes the lyrics, cue sheet or picture named after it, and the last song out of a folder
  takes the album's cover. A folder left empty is removed, and *Undo* brings it all back. Nothing is
  written over, a folder with anything else in it stays, and so does a cover that would show on other
  albums' songs. Copying a whole album brings its cover too.

Fixed:

- **Editing a song's tags no longer hides the names iTunes gave it** (#488): with your iTunes library on,
  a song with few tags of its own could lose the rest of its names until iTunes was next read.
- **GZCrate remembers how you rip CDs** (#41): the folder, the file names and FLAC or MP3 were
  forgotten each time it was closed.
- **The log no longer shows a dropout that never happened** when GZJam opens the speakers: a sound
  card slow to start could look like the sound stopping for a moment (#521).

## 2.0.0-beta.3 (2026-12-25)

A beta of 2.0: **GZCrate now rips your CDs** into your music folder, and finds better covers for
the albums you have. GZCrate is a preview, and 2.0 stays in beta while it grows; 1.12 is the
release for your nights until then. GZJam itself is as it was in 2.0.0-beta.2. Try a CD or two
first, and say what feels wrong.

GZCrate (#76):

- **Rip a CD** (#41): put one in and *Rip CD* (Ctrl+D) shows it beside your library, with its
  names from MusicBrainz or from the CD itself, to look over and fix first. Choose FLAC, exactly as
  on the CD, or MP3 (320 kbps, or V0, a little smaller), and *Rip* puts the songs in your music
  folder, named by your pattern, with their tags and the cover in them, and in GZJam's library. It
  never replaces a song you have, says so if you may have the album already, and names any song the
  drive had trouble reading. *Stop* leaves no half-made file behind, and the CD comes out when it's
  done, unless you'd rather it stayed in. Like everything that changes your collection, it works
  while GZJam is closed. A Mac reads the CD as macOS shows it, which can't say when a song was hard
  to read, so give an old or scratched CD a listen.
- **A cover from MusicBrainz for any album** (#514): *Look up on MusicBrainz* shows the album's
  cover beside the release's, with each one's size, so a blurry or wrong cover can be swapped for
  the right one. Tick *Use its cover in place of the album's* and *Save* puts it where the old one
  was: the folder's picture and the songs that carry a cover, their other pictures (the back, the
  disc) left as they are, and *Undo* puts the old ones back. Covers come at 1,200 pixels where
  MusicBrainz has them (500 before), no bigger than the size *Covers* makes big ones smaller to.
- **A folder of singles with no album names is a mixed folder** (#516), like one whose songs name
  different albums: listed, never flagged, so *Only albums to fix* no longer shows it with "No
  album name · No track numbers · 12 artists". Songs numbered 1, 2, 3… like one record are still
  an album whose names are missing.
- **Look up on MusicBrainz** isn't offered for a mixed folder (songs from many records): it says to
  look each album up in a folder of its own, since one record's names and cover would be wrong
  for the rest (#516).

## 2.0.0-beta.2 (2026-12-21)

The first beta of 2.0: **GZCrate**, a new companion app for tidying your music collection, in
every download beside GZJam. GZCrate is a preview, and 2.0 stays in beta while it grows. GZJam
itself is as it was in 1.12.0, with two changes to how it writes tags (below). Try GZCrate on a
few albums first, and say what feels wrong.

GZCrate (#76):

- **GZCrate**, new, a preview in every download beside GZJam: the companion app for tidying
  your music collection, so GZJam stays simple for playing. It's a tag editor like the ones you
  may know: albums on the left (one per folder, with what's wrong with its tags in plain words,
  and *Only albums to fix*), the selected songs' tags in the middle (*< keep >* where they
  differ), and the songs in a table. Type a tag once to set it on every selected song, number
  the tracks in order or from the file names, or *Look up on MusicBrainz* and pick the record:
  it fills in the album, album artist, year and track numbers, and offers the cover if the album
  has none. Changes show in amber until *Save* writes them into the files (Ctrl+S), and *Undo*
  puts the last save back. It saves only while GZJam is closed, so a file GZJam might be playing
  never changes. It's soft gray, or graphite when the computer is in dark mode, never GZJam's black.
- *Rename files from tags* (#332) renames the selected songs' files with a pattern, as in Mp3tag
  (`%track% - %title%`, or `%albumartist%/%album%/%track% - %title%` to file them into folders),
  every new name shown first; hearts, cues, playlists and plays go along, and *Undo* puts them back.
- *Fix case* (Ctrl+K) writes ALL CAPS and all-lowercase titles, artists and albums properly
  (*The Kid from Red Bank*), leaving the words you list alone (DJ, AC/DC, McShann), and *Replace in
  tags* (Ctrl+H) changes words in any tag, "Basie, Count" to "Count Basie"; both show every change first.
- *Make MP3 tags the same kind* writes the selected MP3s' tags as ID3v2.3, which everything reads,
  Windows Explorer and old players too (or ID3v2.4), and takes off old ID3v1 and APE tags, keeping
  anything only in them; every file's change shows first, the music is never touched, and *Undo*
  puts the old tags back.
- *Tags from file names* (Ctrl+T) reads tags out of the names, as in Mp3tag: a pattern like
  `%track% - %artist% - %title%` (the one most names fit is offered), or
  `%albumartist%/%album%/%track% - %title%` to read the folders too; every change shows first,
  and it can fill only the tags the songs haven't got.
- *Covers* puts the folder's picture (cover.jpg, folder.jpg) into each song, or saves a song's
  cover as the folder's picture where there's none, or makes big covers smaller (a 3000-pixel
  scan in every song becomes 1,000 pixels, and the files shrink with it); every file shows first,
  only the pictures change, never the music, and *Undo* puts them back.
- *Remove junk* (Ctrl+J) takes out what downloads and rippers leave in tags: web addresses,
  "Downloaded from…" and "Ripped by…" notes, comments that only name the encoder, stand-ins like
  *Unknown Artist* and *Track 01*, extra spaces, and if you tick it, lyrics pasted into comments;
  you choose which kinds and which tags, and every change shows first.
- *BPM and hearts into the files* writes what GZJam knows into the songs' tags, for other players
  and DJ tools: the BPM GZJam plays by (156.5 stays 156.5 in an MP3), and hearts as star ratings,
  ♥ as 5 stars and a broken heart as 1, where MediaMonkey, foobar2000 and Windows read them; a
  song already rated 4 or 5 stars counts as ♥ and stays, every file shows first, and *Undo* puts
  them back.
- *Track numbers as 01, 02 in the files* writes 1 as 01, so players that sort by text put 10 after
  9, and numbers the songs that have none, from the file name or else by their place in file-name
  order, never giving a number twice; every file shows first, and *Undo* puts them back.
- *Look up on MusicBrainz* gives each song its own year where its recording came out before the
  album, so a 1975 collection of Louis Jordan's records tags *Caldonia* 1945, not 1975 (a box to
  untick if you'd rather have the album's year on every song).
- *Whole collection*, at the top of the album list, opens every album listed as one, so the tag
  panel and every tool work on all of them at once: your whole collection, or with *Only albums
  to fix* or a filter on, just those albums. The previews list the files album by album, and a
  big one is worked out while you wait, without the window freezing. A job over many files says
  how far it's got in the status bar, and *Stop* stops it after the file it's on (it stops by
  itself if GZJam opens); the files done stay done, *Undo* puts them back, and doing it again
  goes on from where it stopped. *Number tracks* numbers each album from 1.
- *Recipes* (Tools › Recipes, or *Recipes* in the toolbar) save the tools you use on every new
  album, with their choices, under a name like *Tidy new music*, and run them in one go on the
  selected songs: fix case, take out junk, write track numbers as 01, 02, put the folder's
  picture in, then rename the files. You choose each step in its tool's own window, as you
  always do. A recipe shows every change before it runs, renames last from the tags as the steps
  before made them, and *Undo* puts the whole run back.
- Before GZCrate first changes anything, it makes GZJam's daily copy of the library (in the
  `backups` folder beside it), unless GZJam made today's already; if it can't, it changes nothing
  and says why.
- On Windows it's a part of the installer, to tick; on a Mac, GZCrate.app beside
  GZJam.app in the disk image; on Linux, the `gzcrate` command.

Changed:

- **Writing tags into an MP3 or AAC file** no longer adds an old ID3v1 tag to a file that has none.

Fixed:

- **Writing tags into a song another program has open for a moment** (an antivirus scan, a
  backup) waits and tries again, as moving songs already does, instead of saying it couldn't be
  written (#504).

## 1.12.0 (2026-12-10)

**Your iTunes or Music library**, **versions of the same song** as one row, **keys without Ctrl**,
**write into the files**, **Settings in plain words**, and GZJam on **macOS 12**. There was no
1.11.0: what was tried in 1.11.0-beta.1 is here. It adds to your library's format; older GZJams
still open it. On a Mac, GZJam reads the Music app's library itself, and the Mac asks first
whether it may: say OK.

New:

- **Your iTunes or Music library** (#97), in Settings › Library: keep organizing in iTunes or the
  Mac's Music app, and play in GZJam. On a Mac it's read from the Music app itself; on Windows,
  from the file iTunes shares. It's a source of its own, *iTunes*, beside My music: all its
  songs, wherever they are, and under it its playlists, in their folders, and its own Media
  folder, which comes in by itself. Its playlists are in the Playlists panel too. Its stars
  become hearts (4-5 a ♥, 1-2 a broken heart), its plays are added to the Played column, a BPM
  typed into it becomes the song's, and a song whose file has no tags (a WAV) takes its title,
  artist, album, genre and year. GZJam reads it again each time you change something in iTunes.
  A heart, BPM or tag of your own stays as it is, and iTunes isn't changed. Its songs kept
  anywhere else are counted, and *Add them* adds their folders to My music.
- **Write into the files** (#461), in a song's info, for one song or many: with *Write changes into
  the song files too* on, the tags marked with a dot (changed in GZJam's library only) are written
  into the song files, with Undo.
- **Keys without Ctrl** (#454): in Settings › Keys, a key on its own (a letter, a digit, a comma),
  or with Shift, can be any action's key. It works when you're not typing in a box: in the search
  box it types as usual. Escape in an empty search box now sends the keyboard back to the song
  list. The keys the lists use (Enter, Space, Delete, the arrows) stay theirs.
- **Versions of the same song** (#9): a live and a studio take, or the same song on two
  compilations, are one row in the song list, with a *3 versions* chip. Click it (or press →) to
  see the others under it, again (or ←) to fold them away. The one on the row is the one you've
  played most, or a hearted one. Versions are songs with the same title and artist, give or take
  spelling and notes like *(Live)* or *and His Orchestra*; a cover by someone else is its own
  song. Fix a song's title or artist so it matches, and it joins its song's row at once. In My
  music only: a playlist still shows every song in it.
- **Pick the version at play time** (#9): a song on a deck, until the room hears it, and a song in
  the queue have the *3 versions* chip too. It lists them with album, year, length, BPM, plays and
  heart; pick one and it takes the song's place. Undo puts the other one back.
- **Versions ›** in a song's menu (#9): *Play this version first*, *Not a version of this song*,
  and *Versions of one song* for songs the match missed. Each can be undone.
- **The logo when my music stops** (#482), in Settings › Screen, for sharing the night with a DJ on
  another laptop: a few seconds after GZJam stops (past the gap between songs), the now-playing
  screen shows only the GZJam logo, not your last song, until GZJam plays to the room again.

Changed:

- The now-playing screen, before the first song, shows the GZJam logo large (the waveform G over
  the name), not the small gray name.
- **Settings, in plain words** (#487). Each setting has a short, usual name (*Main output*, *Cue output*,
  *Exclusive mode*, *Buffer size*, *Auto gain*, *Target level*, *BPM range*…) and one line under
  it; the longer explanation is in the **?** beside it. The Library tab is grouped (Folders,
  iTunes, Tags and search, Backup), with *Reset library* set apart at the bottom.
- **Importing has a tab of its own:** Settings › Import, for Mixxx, playlists and ratings from files.
- **Clicking CUE (or MAIN or BOOTH) in the top bar opens that output** in Settings › Sound, its
  list already open, so you don't change the speakers by mistake.
- **GZJam opens on macOS 12 Monterey** (it needed macOS 13 before). A DJ tried it on an Intel
  Mac and it works. Apple no longer updates macOS 12, so it isn't tested before each release.

Fixed:

- **Tags saved while a song is playing reach its file** (#461). Saved with the song on a deck or in
  the preview, they stayed in GZJam's library for good, so other players never saw them. Now the
  file is written once the song is off the deck and the preview. Tags saved that way before this
  version still need *Write into the files*.

## 1.10.0 (2026-12-03)

**One deck**, for DJs who play from a list rather than mixing, and a **now-playing screen** for a
second monitor, for the dancers. Two and four decks work as they did.

New:

- **One deck, for playing from a list** (#462). Settings › Decks › *Decks* now offers one, two
  or four, and GZJam's first run asks: one deck ("I play from a list") or two ("I mix").
  The deck shows the song the room hears, with its waveform, time, EQ, FADE OUT, play key and a
  new ⏭, and the mixer is beside it. There's no crossfader, CUE or deck numbers.
- **With one deck, the queue reads as one list**, top to bottom: tonight's played songs, dimmed (the
  last three, or all of them with *Show all*), then NOW PLAYING, NEXT and the rest. NEXT has its own
  🎧 and EQ. A song dropped on NEXT goes in ahead of it, and a played song dragged back into the
  queue plays again.
- **⏭ plays the next song**: at once if the song is paused or over, otherwise after fading it out
  and the gap. With auto-play off, when a song ends the next one takes the deck, ready for play.
  Through the gap, the deck says ENDED and counts down large (*NEXT SONG IN 3*), so the silence
  never looks like GZJam stopped.
- **A now-playing screen for a second monitor** (#464). Plug in a portable monitor or a projector
  and turn on Settings › Screen › *Now-playing screen*: the song the room hears fills it, with
  its album art, artist, album and year and a slim bar for how far in, and the last three songs
  under it, for the dancers. What's next can show too (off by default). It goes on the screen
  GZJam's window isn't on, never on yours; unplugged mid-night it closes, and comes back when
  plugged in again. Esc on it, or a key you choose, turns it off.

Changed:

- **Compact decks have no on-air bar** (#469): the waveform right under it already shows how far
  into the song it is. Full-size decks keep it.

Fixed:

- **Song times line up on the right again** (#459). After browsing folders of different songs,
  some times in the song list could end a character or three short of the column's edge, left
  where a longer time had been, until GZJam was started again. Times, years, BPMs and play counts
  now always line up on the right.
- **The BPM, Label and Filter buttons' text is centered** (#471); it sat high unless touch mode
  was on.

## 1.9.0 (2026-11-14)

The room's sound, and your own keys. A **room EQ for each venue**, on the speakers only, set as
three bands or ten while the music plays, with the venue's own mono and level beside it. GZJam
**suggests EVEN** for the few recordings whose quiet passages drop far below their loud ones, and
says what loudness matching does in plain words rather than LUFS. **Your own keyboard shortcuts**,
chosen in Settings › Keys. Beside compact decks, MAIN and PHONES lie down. The first time it opens,
GZJam analyzes your library again in the background to find the uneven songs: about 40 minutes for
12,000 songs with nothing playing, longer while music plays, and a song loaded onto a deck is done
at once. Your library gains one column, and 1.8 still opens it.

New:

- **A room EQ for each venue** (#272). Every room sounds different: a hall that booms, a muddy room,
  a packed one that swallows the warmth. The **room EQ key** (a graphic EQ between the crossfader's
  1 and 2) rolls down a panel under the decks: make a venue, set its EQ while the music plays, and
  next time just choose where you are. While it's on, the key lights and the MAIN chip at the top
  says which venue's. Set it as three bands, as on a song (with starting points for a boomy or a
  padded room), or as a 10-band graphic EQ, with the curve the room gets beside it. It's on the
  speakers only, never your headphones or the booth, and GZJam says which venue is loaded when it
  opens. Thanks to Omar for the three-bands-or-ten idea. The crossfader's *1 · LIVE* label made way for the key: the
  side keys' lights show the live side, and pointing at the crossfader says it in words.
- **A venue has its own mono and matched level too** (#440), in its room EQ panel beside its
  EQ, so a venue's sound is all in one place: a lower level where the mixer clips easily, stereo
  where it suits the room. Each starts *As in Settings*: Settings › Sound has the defaults, for no
  venue and every venue that doesn't set its own. Volume and outputs never change with a venue.
- **EVEN suggested for an uneven recording** (#271). As GZJam analyzes a song, it measures how far
  its quiet passages drop below its loud ones. For the few far more uneven than most (about one in
  thirty in a swing library: a quiet piano chorus, then the band), the EQ panel suggests an EVEN
  setting, and **Use it** sets it. Nothing changes unless you choose it, and breaks and stop-time
  never count. GZJam analyzes your library again in the background to measure it, gently while
  music plays.
- **Your own keyboard shortcuts** (#135). Settings › Keys lists everything with a key that works
  from anywhere: each deck's play, CUE, load and preview, the crossfader, auto-play, MAIN and
  PHONES, search, full screen and the rest. Click one, press the new key; one another action had
  moves, and the page says so. Delete for no key, and a way back to the defaults. Each deck's FADE
  OUT can have a key now too, if you want one: it has none at first. Keys need Ctrl (Cmd on a Mac)
  or are function keys, so nothing fires while you type. Tooltips show your keys, and a backup
  carries them. Thanks to the DJs who asked.

Changed:

- **Loudness in words, not LUFS.** The EQ panel says what loudness matching does to a song (*Loud
  recording: turned down 3.5 dB*, *Quiet recording: turned up 6 dB*, *About right: left as it is*)
  rather than its loudness in LUFS. Settings' *Loudness target* is now **Matched level**: *Usual*,
  or 2, 4 or 7 dB lower for more headroom, rather than -16 to -23 LUFS. The same in a venue's room
  EQ panel (LEVEL). The measurements are as before, and the activity log keeps the LUFS.
- **Beside compact decks, MAIN and PHONES lie down** (#441). They were stubs of faders about 40 px
  tall, hard to set or to grab. Now they run the width of the mixer, with the speakers' meter as a
  bar between them and the LIMIT light at the end of MAIN. The room EQ key goes at the end of
  PHONES. Full-size decks keep their upright faders.

## 1.8.0 (2026-11-13)

Quality of life, with ideas from DJs and from Danny Cherry's fork, and everything from the 1.8
betas. **Playlists** are a source of their own, with the whole column, in folders, and your
servers' playlists under their own headings. A start time to plan a night from shows **when each
song in the queue plays**. **Double-click a song in your file manager** and it plays in GZJam, on a
deck, or only in your headphones while a song is on air. The song list keeps its sort and its
column widths, there's one clear selection, and the song waiting on a deck can be heard in the
headphones. The waveforms, times and meters go with the music rather than ahead of it, and GZJam
no longer piles up memory over a night. Your library gains playlist folders, and 1.7 still opens
it, so you can go back at any time.

New:

- **Your servers' playlists in the Playlists panel** (#355, an idea from Danny Cherry's fork). Each
  server has a heading after your own playlists, folding away, with **↻** to read them again. Open
  one, play it, add it to the queue, keep it on this computer, or **copy it to your playlists**. One
  kept on this computer shows once, under its server. Turn on **Playlist folders in names** in a
  server's settings and *WCS/Setlists/Nov 8* shows as folders, as Feishin and Navibeat show it; a
  playlist you send from one of your folders gets its folders in its name. The Servers source's
  tree no longer has *Playlists*: they're all in the panel.
- **Folders for your playlists** (#354). **+ New › Folder…** makes one; folders go inside folders,
  fold away, and say how many playlists they hold. Drag a playlist or folder onto a folder to move
  it, or use **Move to** in its right-click menu (handy by touch). Two playlists can share a name
  in different folders, so *Setlists › Nov 8* and *Practice › Nov 8* can both exist. *Add to
  playlist* shows the folders as submenus, and Settings › Library › Import playlists › **FOLDER…**
  brings in a whole folder of M3U files with its folders. An older GZJam still opens your library:
  it shows the playlists in one list, as before.
- **The song list keeps its sort** (#376, thanks to a DJ moving over from Mixxx). Sort the
  library by BPM, open a playlist, come back: still by BPM. Each playlist keeps its own sort, so a
  planned set opens in its own order until you sort it, and My music, Servers and Files keep one
  each. A third click on a header goes back to the list's own order. Remembered between runs.
- **One clear selection** (#377, thanks to a DJ moving over from Mixxx). Only the list the keys
  act on shows its selection strongly, in a stronger blue that reads on a dim laptop screen; the
  queue's or the song list's, whichever you're in, and the other keeps its selection faintly.
  The open folder or playlist is marked as where you are (a blue bar at its edge, its name in
  blue) rather than looking selected too. Pointing at a row is lighter still.
- **Move songs into My music, not only copy them** (#384). *Add to my music…* from Files has
  **Move them, out of where they are now**: the songs leave the folder they were in, so a folder
  you drop new music into is left with what you didn't keep. Remembered for next time. Hearts,
  cues and plays come along, and a song on a deck keeps playing. On another drive it's copied and
  checked before the original goes, so a problem halfway leaves it where it was. Songs on a USB
  stick are still only copied.
- **Delete songs from Files, to the Recycle Bin** (#385). The songs in your drop folder that
  didn't make the cut can go without leaving GZJam: right-click › *Delete…*, or the Delete key.
  It asks once, and they go to the Recycle Bin (the Trash on a Mac or Linux), so they can be put
  back. On a drive with no Recycle Bin, the question says they'd be deleted for good. A song on
  a deck, in the queue or in a playlist is never deleted, nor anything in My music or on a USB
  stick.
- **Queue the song you're previewing from the preview bar** (#386). Preview a song, move on to
  another folder or search while it plays, and it can still go in the queue: **QUEUE** on the bar
  adds it to the end, its title drags onto the queue, a deck or a playlist, and right-click (or
  **⋯**) has *Play next*, *Load to Deck*, *Add to playlist*, *Song info* and *Show in folder tree*.
  It keeps playing in the headphones throughout. No more going back to find it.
- **Files sorts a folder by when its songs arrived** (#383). For a folder you drop new music
  into and work through later: an *Added* column says when each file arrived on the drive
  ("Today 8:42 PM"), and a click on it puts the newest first (again: oldest first). It's when the
  file was copied, downloaded or unzipped there, not its modified date, which a copied file keeps
  from wherever it came from.
- **Hear the song on a deck in the headphones, without moving the deck** (#378, thanks to a DJ
  moving over from Mixxx). A deck with a song loaded and not playing has a 🎧 beside Eject (four
  decks too), and **Ctrl+Alt+Shift+1 / 2** (Cmd+Option+Shift on a Mac): its
  song plays in the preview from the start, while the deck stays exactly where it was. To compare
  the next song with another, press Space on a song in the list or the queue, then 🎧 again to
  come back. Pressing it again stops the preview.
- **When each song in the queue plays, and a start time to plan a night from** (#297, thanks to
  Danny Cherry, who built it in his fork). Turn on the queue's *Plays at* column (right-click ›
  *Show*) and each song says when it will start: after the song playing, the songs before it with
  their fade-outs and jumps, and auto-play's gaps and *Fade after*. The decks' songs show theirs,
  and the one playing says *now*. The new clock in the queue's header sets when you mean to start
  ("8:30 PM tonight"): until the music starts, the times, and **ENDS** at the top, count from then,
  so a set built in the afternoon shows how far into the evening it goes.
- **Double-click a song in your file manager to play it in GZJam** (#336). Make GZJam the player
  for your song files (right-click a song › *Open with*), and a song double-clicked in Explorer,
  Finder or a Linux file manager plays on a deck when the room is quiet, or, with a song on air,
  in your headphones only, so a double-click never touches the room. A song outside your music
  folders plays as it is, without joining your library. Only one GZJam opens at a time now:
  opening it again while it's open brings it to the front.
- **Up from the queue's first song goes to the next deck** (#404). The deck that plays next is
  shown in the selection's blue, and Space previews its song in the headphones, as on a queued
  song. Hear the song waiting on the deck and the queue's songs one after another, all from the
  keyboard. Down goes back into the queue.

Better:

- **Playlists have the whole column** (#423). **Playlists** is a source now, beside My music, Servers
  and Files: chosen, your playlists, in their folders, and your servers' take the whole library
  column, rather than sharing it with the folder tree under a grip. With none open, the song list
  is My music, to drop songs from onto them; songs dragged from a folder and held over
  **Playlists** open it. The grip, and folding the folders away for more playlists, are gone.
- **Auto-play turns CUE off on the deck it starts** (#412). Listening to the next song in the
  headphones, then letting auto-play start it, used to leave it in the headphones too, until you
  turned CUE off. Now it goes off as the song starts. Pressing play yourself leaves it as it is.
- **The sound is first in line on a busy Windows computer** (#381). GZJam's mixing for the
  speakers now runs in Windows' class for pro audio, as Windows' own sound does, so other
  programs keeping the computer busy can't hold it up for longer than the speakers hold. A
  dropout in the log now also says whether GZJam's mixing had been kept waiting, and for how long.
- **Sending a playlist to a server that has one by that name asks first** (#396, from Danny
  Cherry's fork). A playlist made in Navidrome's web page, another app or GZJam on another computer
  used to get a second one of the same name beside it. Now GZJam asks: **Replace it** (it keeps its
  place, so links and other apps follow it), **Send it as another one**, or Cancel. Someone else's
  playlist, or several of that name, are never replaced.
- **Reading a server's song list again is quick when nothing has changed** (#395, from Danny
  Cherry's fork). Right-click a server › *Read its song list again* now asks the server first, as
  GZJam's start does: if it hasn't read its music since, only its playlists are read again (it says
  so), rather than every song, which took 90 seconds for 18,000 songs over the internet.
- **A deck's buttons fit a narrow window** (#378). On a smaller laptop screen, or a window made
  narrow, Eject was cut short and the BPM and four decks' ⋯ went off the deck's edge. Now what
  doesn't fit moves into a ⋯ menu on the deck: Eject first, then the headphones, then the BPM
  (shown in the menu instead), with the tempo fader narrowing before the BPM goes. Play, CUE,
  FADE OUT and the tempo fader always stay. A full-size window looks as before.
- **The Time column is next to Artist, and in the column menu** (#379). It was the last column,
  so on a laptop it was squeezed to nothing at the right edge, and since it can't be hidden it
  wasn't in the menu where you'd look for it. Now it's beside Artist; the menu lists Title,
  Artist and Time too, ticked and grayed, as always shown; and Year, BPM, Energy, Played and Time
  are a little narrower, so on a 1366-wide laptop screen every column a new library shows fits.
- **The window never waits for the disk to write the activity log, or to look for USB sticks or
  speakers** (#367). Each log line was written to the disk as it happened, mostly from the
  window; a slow disk, or an antivirus watching the folder, made it wait. The log now has a
  writer of its own, and errors still go in at once. The check for USB sticks every couple of
  seconds runs in the background, so a slow card reader can't hold up the window, and the outputs
  are only listed to look for your speakers while GZJam is playing on another output.
- **A big library lists quickly, sorted too** (#368). With 60,000 songs, a sorted song list held
  the screen up for over a tenth of a second each time it changed, longer when you clicked a
  column, because the songs were sorted on the screen's own time. Now they're sorted where the
  library reads them, and the screen only shows them: about a fifth of the time, whatever the
  column. Titles and artists sort as you'd read them (É with the E's), as before. While a new
  library is first read in, the list fills in every few seconds rather than every second and a
  half, since each time reads every song again.
- **The close-up waveform keeps gliding when the computer is busy** (#364). It was drawn by the
  window itself, at every frame, so anything else the window was doing (a long list arriving,
  a menu opening) showed as the waveform stuttering, the most visible thing on the screen. Now
  it's drawn alongside the screen, by the part that puts each frame on it, and the window only
  says when something changes. It also stops moving while the decks are hidden or GZJam is
  minimized, instead of drawing what nobody sees.
- **The decks' readouts do only the work that shows** (#365). Thirty times a second, every
  deck's 22 readouts (time left, the bars, ON AIR and the rest) said they'd changed, for all four
  decks whether shown, loaded or not: about 2,600 updates a second, many asking the sound system
  where the song was. Now each deck's place is read once each time, and a readout is updated only
  when what it shows changed: the time once a second, an empty or paused deck not at all. The
  air line, the preview's time and the night's safety copy do the same.
- **The song's whole-length waveform is drawn only when its playhead moves on screen** (#366).
  It was drawn again 30 times a second for each playing deck, though on a four-minute song the
  playhead moves a pixel or two a second. The speakers' meter, the cue numbers and the jump
  arrows are made once and kept rather than made again at each redraw.
- **First-time analysis goes gently while music plays** (#369). A new DJ's first night is also
  when GZJam first listens to their whole library, which can take hours. It used up to three of
  the computer's cores for it the whole time, and the laptop ran hot. Now, while a deck or the
  headphones play, the library is analyzed on one; with nothing playing it goes as fast as
  before. A song loaded onto a deck is still analyzed at once. That song is now read from the
  copy the deck already holds in memory, not from the disk again, and its close-up waveform
  comes from the same pass. Analysis also makes far less garbage for the computer to tidy away.
- **A dropout in the activity log is one the speakers really had** (#381). The watch that notes
  the sound stopping for a moment (#345) could count one that never happened, when GZJam itself
  was held up for an instant just as it looked. Now it counts only sound that's still missing
  once things have settled, and leaves out a look it knows was held up.
- **The song list remembers its column widths** (#390), as the queue does. Drag a column wider or
  narrower and it stays that way the next time GZJam opens, in My music, playlists, Servers and
  Files, and for the tag columns you've added. Right-click a column header › *Widths as they came*
  puts them back.

Fixed:

- **The Mac Dock menu pauses and fades out on one click** (#435). With two taps chosen to pause
  on air, the Dock icon's menu asked for a second click, but the menu closes after each one, so it
  couldn't pause or fade out the song the room hears at all. Opening the menu is the first click
  now. The Windows taskbar buttons still take two.
- **Moving the folder for server downloads no longer leaves behind a song that just downloaded**
  (#431). GZJam reads a new song for its waveform straight away, and the move used to skip a
  song it found still open. Now it waits a moment for it.
- **Several songs selected in the queue now drag together** (#409). Dragging them onto a playlist
  added only the one you grabbed, because pressing it let go of the others. Now they all go, in
  queue order, onto a playlist, to a folder or to a new place in the queue. Shift-click selects a
  run of songs in the queue, as in the song list.
- **Moving songs within an open playlist** (#425). The line showing where a dragged song would go
  was below the songs it was between, by the height of the bars above the list. Now it's right
  between them, and holding the song near the list's top or bottom edge scrolls it, as the queue
  does, so a song can go anywhere in a long playlist.
- **A playlist just sent to a server stays under it** (#427). If GZJam was reading the server's
  playlists while you sent one (just after adding the server, say), the read could finish with
  the list from before and drop the playlist just sent, until the next read.
- **Closing GZJam while it reads a music folder** (#419, #350) no longer ends in an error on the
  way out, and stops the reading: it used to read on and write the rest of the folder's songs
  into a library that had already closed.
- **The waveform, the times and the meters go with the music** (#417). They ran ahead of it: the
  playhead reached a beat, and the meters and LIMIT light moved, before the room heard them, by
  almost half a second at the usual protection against crackles, and more at High or Highest. They
  showed what GZJam had read and mixed, which waits in the output's buffers before it's played.
  Now they show what's being heard: on the speakers, on GZJam's own output, and on speakers and
  headphones split from one. *At the playhead* in a waveform's menu marks the spot you heard.
- **GZJam no longer piles up memory over a night** (#407). Each time the folder tree's rows were
  made again, as folders opened, closed and scrolled by, the old ones were kept: their menus, their
  arrows and their icons, about 300 MB over an hour and three quarters of a test night. More memory
  to tidy made GZJam's pauses to tidy it longer, up to a third of a second, which showed as the
  screen catching. The icons in the folder tree, the playlists, the song list, the queue, History
  and Organize are drawn in a way that lets go of their row now.
- **Opening a folder by its arrow keeps the folder tree where it was** (#413). Scrolled up from
  the folder you had chosen, opening another by its arrow jumped the tree back down to the chosen
  one, and you had to scroll back to find where you were. Now the tree moves to a folder only
  when you choose it.

## 1.7.0 (2026-11-11)

The first release for everyone since 1.3.0, with everything from the 1.4, 1.5, 1.6 and 1.7 betas.
**No stutters:** nothing GZJam does on screen or on disk should ever be heard in the room, and the
screen no longer freezes. **Your own music server** (Navidrome, or another that speaks the Subsonic
API) in the library, with its songs on the computer before the night so the room never depends on
the Wi-Fi. **The library's sources**, My music, Servers and Files, so a request on a USB stick plays
without leaving GZJam. And **Organize music**, for copying and moving songs between your music, the
computer's folders and USB sticks. Moving is the first time GZJam changes where your files are, so
it always asks first and can be undone: GZJam never changes your music files unless you ask it to.
It adds a few things to your library; 1.3.0 can still open it, so you can go back at any time.
[The guide](docs/GUIDE.md#your-own-music-server) shows how to set up a server.

New:

- **Nothing GZJam does can make the music stutter** (#344, #343). GZJam's own sound processing
  (each output's volume, mono and limiter, the meters, a deck's jumps) now runs as native code, so
  the music never waits while GZJam tidies its memory, which is what made it stutter at Hot Jam.
  In a test on real speakers, half-second tidying pauses stopped the music for 1.4 seconds before,
  and not at all now. Browsing the library makes far less to tidy: three minutes of browsing a
  12,700-song library stopped GZJam for 35 seconds in all before, and 2 seconds now.
- **Songs play from memory, not from the disk** (#346). GZJam reads the whole file when it's
  loaded, so a slow or sleeping drive, an antivirus scan or an unplugged USB stick can't interrupt
  a song that's playing. The next songs in the queue, and a song you start dragging, are read
  ahead. Files over 300 MB (a long DJ mix) still play from the disk.
- **Fades, the crossfader and the end of a song are handled by the sound itself** (#359), not by
  the screen, so a busy moment can't leave a fade halfway, the room between two decks, or a song
  playing on past the end you set. Auto-play's limit on each song fades at its point every time.
  A deck's meter now shows its fade-out going down.
- **The speakers come back by themselves** (#338). When the speakers' sound card is plugged in
  again, or wasn't plugged in when GZJam started, the music moves back to it as soon as nothing is
  playing to the room, with the headphones as you had them.
- **Every dropout is written in the activity log** (#345), with how long the sound stopped and
  whether GZJam had just stopped to tidy its memory, however the speakers are set up. Closing
  GZJam says how many there were, so a stutter you heard can be found in the log.
- **The library's sources: My music, Servers and Files** (#318). The top of the library column
  lists them; click one to see all of it, and the folder tree shows its folders alone. A search
  covers the source you're in, and a line under it says what another has, a click away: *Also: 4
  on synology · Show*. Each song in the queue, History and a playlist has a small icon saying
  where it's from.
- **Files: the computer's own places and drives, and any USB stick** (#318), so a one-off song (a
  request, a first dance) plays without leaving GZJam or dragging it in. A stick shows as soon as
  it's plugged in. **A song from a USB stick is read into GZJam when it's loaded or queued**, so
  pulling the stick out never stops the room.
- **Add to my music** (#318, #324): right-click songs from a server, Files or a USB stick, or a
  whole folder, to copy them into your music with their hearts and cues. You choose the folder,
  from My music's folders or a *New folder*; it opens on the last one you chose, so *Add* alone
  puts them where they went last time.
- **Organize music: copying and moving songs without leaving GZJam** (#325). Two sides, each My
  music or Files, with every combination between them. Drag songs across, or use the *Move* and
  *Copy* buttons, which say what will happen. A move keeps a song's hearts, cues and playlists,
  and can be undone. Songs on a deck stay put, and a song never replaces another. Open it with
  **Organize** at the top of the library column, or right-click a folder: it takes the place of
  the library and queue, with the decks still above it and playing, and **Done** brings them back.
  Space previews the song selected, and the headphone player is under the two sides.
- **Drag a song from the queue to a folder in My music** (#335), or right-click it in the queue.
  A window says what will happen and lets you change the folder before anything moves. A song on
  the computer moves there, with Undo; one from a USB stick or a server is copied. Its hearts,
  cues, labels and playlists go with it, and its place in the queue follows.
- **Your own music server, in Settings › Servers** (#184): sign in to Navidrome, or another server
  that speaks the Subsonic API, at home or over Tailscale, your own and a friend's. GZJam says what
  it found: how many songs, and whether your account may download them (if not, they're for the
  headphones only, never the room). The password is kept in the computer's keychain, never in
  GZJam's settings or a backup.
- **Your server in the library** (#290): each server sits under Servers with its own folders, as
  they are on the server. GZJam keeps its song list, so it's browsed and searched as fast as your
  own folders, offline too, with filters such as `year:` and `bpm:`, and reads it again at most
  twice a day, and only if the server's music changed. Songs not on this computer are dimmed, with a cloud by the title:
  preview them in the headphones as usual, and a double-click, a load onto a deck or *Add to queue*
  downloads the song first (it goes on a deck only once it's here, and never onto the deck the room
  hears). Album art comes from the server too. The server's playlists are under *Playlists*, under
  the server.
- **A server's songs on the computer before the night** (#283): right-click the server › *Keep on
  this computer…*: its playlists and what's starred there, then *Sync now*. The original files come
  down into *GZJam from servers* in your Music folder, and each playlist becomes one of yours,
  following the server's on every sync. A song you already have isn't downloaded again. Settings ›
  Servers shows how much is downloaded and the room left, sets a limit, and can sync each server
  when GZJam starts (pausing once the room hears music).
- **When a server can't be reached** (#290): its folders and songs still show, and everything
  already on the computer plays as usual. The server and its songs get a crossed-out cloud, and
  *Only on this computer* turns on by itself to show what can be played tonight. GZJam asks again
  every couple of minutes, and when the network changes.
- **A server's song in the queue waits in its place** (#290): *Downloading…*, then the song itself;
  *Waiting for synology* while the server can't be reached; a failed download says why, with *Try
  again*. It can't go on a deck until it's here, and auto-play plays the next song that's here
  rather than waiting in silence. The queue's songs come down two at a time, in its order.
- **Downloads window** (#304): click the downloads' progress in the top bar to see every song coming
  down from your servers, what it's for and how far along it is, and why a failed one failed. Stop
  one song or all of them, retry the failed ones.
- **Hearts back to the server** (#286): a ♥ on a song from your server stars it there, so
  Navidrome's own app and web page show the same favorites, and taking it off takes the star off.
- **Downloaded songs that go by themselves** (#286): Settings › Servers › *Keep downloaded songs*:
  until you remove them (the default), for 4 weeks after they were last played, or for the night
  only. The songs of kept playlists always stay, and so does anything on a deck, in the queue or
  played tonight.
- **Free up space, for a small drive** (#290): right-click downloaded songs › *Remove from this
  computer*, or the server › *Free up space…*: what was downloaded on the spot for the last night,
  what hasn't been played in 4 weeks, or everything, with what each frees. They stay on the server.
  **Move the downloaded songs to another drive** in Settings › Servers, with their hearts, cues and
  history, the queue following them.
- **Songs moved or renamed on the server** follow it here, with their hearts, cues, labels,
  playlists and plays, rather than being downloaded again (#286).
- **Add a server's songs to my music** (#285), to bring a library home a bit at a time: songs, a
  folder or a playlist from a server go into your music for good, laid out as on the server. A
  server's song that's in your music already shows as yours and isn't downloaded again. **Add the
  whole server to my music** brings every song in the background, waiting while the room hears
  music, at a speed you set so it leaves room on the home connection.
- **Send a playlist of yours to your server, and share it** (#303, thanks to Danny for asking):
  right-click a playlist › *Send to synology* makes it on the server in its order, for your setlist
  the next day; sending it again updates it. *Share a link…* makes a link anyone can open and
  listen to (Navidrome needs *EnableSharing* turned on).
- **Artist and title from file names** (#273): a song with no title or artist tag shows what its
  file name says, in italics: `1924 Ma Rainey - Lucky Rock Blues.mp3` reads as *Lucky Rock Blues*
  by *Ma Rainey*. In a song's info, **Fill tags from file name…** fills them for good, for one song
  or many, showing what each gives before anything changes, with Undo.
- **The guide's [Your own music server](docs/GUIDE.md#your-own-music-server)**: adding a server,
  browsing it, songs on the computer before the night, hearts, room on a small drive, and setting
  up Navidrome on a Synology, with Tailscale, and a friend's server.

Changed:

- **Protection against crackles has four levels** (#347, Settings › Sound): Low, Normal, High and
  Highest, instead of a switch. New installs, and anyone who had the switch off, get Normal: a
  little more protection than before, with play and the crossfader heard about a third of a second
  later. Had it on? You're on High, the same as before.
- GZJam's promise about your files now reads: **GZJam never changes your music files unless you
  ask it to.**

Fixed:

- **Loading a song no longer freezes the screen** (#361), even from a slow or sleeping drive, a
  network share or a USB disk.
- **A song counting as played no longer freezes the screen** (#360). With a few years of nights,
  or History brought over from Mixxx, the screen froze for seconds in the middle of every song.
  A 60-song night now takes 3 ms rather than 5 seconds.
- **Saving no longer holds up the screen** (#362): a rating, a cue or an EQ change no longer waits
  for the disk, and an EQ fader you hold is heard as it moves and saved once, when you let go.
- **The waveforms no longer make work as the night goes on** (#363), which could make the screen
  stutter later in a night.
- **Speakers unplugged mid-song are noticed, however they're set up** (#353). With the speakers
  shared with other programs (the usual way), a USB sound card that dropped out left GZJam silent,
  still showing the song playing. Now, within a couple of seconds, GZJam says so and plays through
  the computer's default output instead.
- **Auto-play: a song replaced on a deck that isn't playing goes back to the top of the queue,**
  wherever the crossfader is (#337). On the crossfader's side it was lost, with no notice.
- **The song list stays sorted by the column you chose** when you search or pick another folder.
- **The library's folder tree no longer leaves gaps or goes blank as you scroll** a long list, and
  only makes rows for the folders in view.
- **Moving a song no longer fails because another program has it open for a moment** (an antivirus
  scanning it, say): GZJam waits a moment and tries again.
- **A folder's right-click menu is its own size** on Windows, not the size of a bigger one opened
  before it.

## 1.3.0 (2026-11-06)

Running the night: a song faded out where you choose, the room's song from the taskbar or the
Dock, stopping after this song for an announcement, and when the queue ends, at a glance. It adds
one small thing to your library (where a song starts to fade); 1.2.0 can still open it, so you can
go back at any time. New on Windows: buttons under GZJam's taskbar button; on a Mac, a menu on its
Dock icon.

New:

- **Fade a song out where you choose:** for a song with a long or repetitive outro, right-click
  the waveform › *Song ends* › *Start fade-out here* (or *at the playhead*, found by ear). The
  song plays on from there, fading out over your fade-out length (Settings › Decks), rather than
  stopping dead; auto-play's gap comes after the fade. The waveform shows the fade as a slope after
  the song's end, and the time left counts to the end of the fade. Remembered for the song, like
  its start and end.
- **The room's song from the taskbar (Windows) or the Dock (Mac):** pause or play the song the
  room hears, fade it out (with auto-play on, that's the next song), and turn auto-play on or off,
  without switching to GZJam. On Windows, point at GZJam's taskbar button: the three buttons are
  under its preview. On a Mac, right-click (or Control-click) GZJam's Dock icon. With two taps to
  pause on air (Settings › Decks), these take two clicks too, and say so.
- **Stop after this song:** for an announcement, a birthday jam or the band setting up, turn on
  *Stop after this song* in auto-play's ⋯ options. The deck playing says *ON AIR · LAST SONG*;
  when the song ends, the room goes quiet and the next song waits, ready, on the other deck. Press
  play when you're done talking and auto-play carries on. Just this once: it turns itself off.
- **When the queue ends:** beside the clock, **ENDS** says when the music queued runs out, as a
  time of day, while a song plays. It counts what's left of the song playing, the songs ready on
  the decks and in the queue (from where each starts to where it ends, with its fade and jumps),
  and auto-play's gaps; when *Stop at* or *Stop after this song* comes first, it's when auto-play
  stops (its tip says which). So you can see at a glance whether the queue reaches the end of the
  night, or how much to add.

## 1.2.0 (2026-11-05)

Your songs' tags: every tag in your song files, shown and searched, and a song's info in one
window, where its tags can be edited, for one song or many at once. The first time it opens your
library, GZJam adds what 1.2 needs and reads every song again, once; 1.1.0 can still open the
library after that, so you can go back to it at any time. Writing tag edits into your song files
is off unless you turn it on.

New:

- **Every tag in your songs:** GZJam reads all the tags in your song files now, not only the usual
  ones: the composer, a mood, the dance in a tag of your own. Right-click a column header to show
  any of them as a column (under *Tags in your songs*), and search them: `composer:ellington`,
  `dance:waltz`, or just type the words. The first scan after updating reads every song again, once.
- **Song info:** right-click a song › *Song info…*, or press Ctrl+I (Cmd+I on a Mac), to see
  everything about it in one window: its tags, every other tag in the file, the file itself (where
  it is, MP3 or FLAC, the bitrate, the length) and what GZJam knows (BPM, rating, energy, labels,
  plays, cues, EQ, loudness, the playlists it's in). *Show all tags* adds the ones only other
  programs use, like MusicBrainz IDs and ReplayGain. In the song list, the queue and History.
- **Edit your songs' tags:** in a song's info, type over the title, artist, genre, BPM or any other
  tag, add one (a Dance tag of your own), change its rating, energy and labels, and *Save*. Select
  several songs first to change them all at once: what they share shows, a field where they differ
  says *(several)* and stays as each song has it unless you type over it. A search and *Select all*
  fixes an artist's spelling everywhere. GZJam says how many songs before changing them, and
  *Undo* puts everything back. Your edits are kept in GZJam's library, searched and backed up,
  and your files aren't changed, unless you turn on *Write tag edits into the song files*
  (Settings › Library, or in the window), so other players see them too. Only the tags are
  written, never the audio, and never while the song is on a deck.

## 1.1.0 (2026-11-04)

Playing music for a class, a practice night or between sets got easier: a playlist played in one
step, shuffled if you like, and Repeat. It reads the same library as 1.0.0, so you can go back to
1.0.0 at any time.

New:

- **Play a playlist shuffled:** a playlist's right-click menu (and the ⋯ beside *Add to queue*) has
  *Add to queue shuffled*, and the queue's menu has *Shuffle queue*, with Undo. The songs go into
  the queue in a random order, so you still see what's next and can change it.
- **Repeat:** a new auto-play option (the ⋯ beside the gap). *The queue*: each song goes back to
  the end of the queue as it's loaded, so a playlist plays over and over, for a class, a practice
  night or music between sets. *This song*: the song playing plays again and again, and the queue
  waits for when you switch back. Like *Wait for me* and *Stop at*, it's for tonight only.
- **Play a playlist:** *Play* (and *Play shuffled*) on a playlist puts it in place of the queue and
  turns auto-play on, in one step. A song playing finishes first. Undo puts the queue back.
- **Double-click a song** to put it on the deck that plays next, never the one on air. With
  auto-play on, the song that was ready there goes back to the top of the queue.

Changed:

- **With auto-play on, changing the very next song keeps the one you had ready:** load another song
  onto the deck waiting to play and the song that was there goes back to the top of the queue,
  with Undo.

## 1.0.0 (2026-11-02)

GZJam is 1.0: ready for your next dance, on Windows, Mac and Linux. From here on, fixes come as
1.0.1, 1.0.2 and so on, and new features as 1.1. What's next:
[the roadmap](https://github.com/GemZombie/GZJam/blob/main/ROADMAP.md).

New:

- **Linux packages:** each release now has a `.deb` (Ubuntu, Mint, Debian), an `.rpm` (Fedora,
  openSUSE) and an Arch package (Arch, Manjaro), alongside the `.tar.gz`. Install it as your system
  installs any package, and remove it the same way; your settings and library stay. Installing a
  newer one over it upgrades GZJam. If you used `./install.sh` before, run `./install.sh --uninstall`
  from that folder first, so the menu has one GZJam.

Fixed:

- **On a new Linux account, GZJam keeps its library where it belongs:** if `~/.local/share` didn't
  exist yet, GZJam kept its library, settings and log in a `GZJam` folder wherever it was started
  from, and could seem to lose them the next time. Now it makes the usual folders.

## 0.9.14 (2026-11-01)

New:

- **Search the file name:** `file:` finds words in the file name alone. File names were already
  searched along with everything else; the guide now says so.
- **Words in quotes find a phrase:** `"duke ellington"` finds those words together, not one in
  the title and the other in a comment. Works in field filters too: `artist:"count basie"`.
- **Search filters you don't have to memorize:** start typing a filter's name and the search box
  suggests it; after `label:`, `artist:`, `genre:` and others it lists what's in your library, with
  how many songs each. A new **Filter** button beside BPM and Label taps in energy, hearts, when
  the room heard a song, the decade, or which field to search (*Search only in* › Artist). And the
  **?** in the empty search box shows how to search.
- **"Did you mean...?"** When a typo finds nothing (`duke elington`), the empty list offers the
  search corrected from words really in your library, with how many songs it finds. One tap
  searches that. Searching itself stays exact, so results never fill with near-misses.
- **OR in a search:** `label:balboa OR label:charleston` finds songs with either label;
  `basie OR webb`, `energy:high OR rating:yes` work too. Type it in capitals: a lowercase "or"
  is still an ordinary word.
- **Playlists take songs from anywhere:** drop songs onto a playlist from your file manager, even
  from outside your music folders. They join the
  playlist, not your library, so your collection stays as you've curated it. Importing playlists
  brings those songs along too, when they're on this computer. A song whose file has been moved
  or deleted stays in the playlist, shown as missing, rather than disappearing.

Changed:

- **Best matches first:** a search with words in it lists the songs whose title or artist has
  them first, then the ones that have them somewhere else, and last the ones that only mention
  them in a comment, so "worked with Duke Ellington" no longer sits among Ellington's own songs.
  Each group is in folder order, as before. A search by filters alone (`bpm:130-150`) and a
  playlist keep their order.
- **A check for played tonight, gray for missing:** songs played tonight were grayed out, which
  looked like a missing file. Now they have a green check before the title, and gray (with a "!"
  mark) means the file is missing.

Fixed:

- **A button's tooltip no longer gets in the way of clicking it:** near the bottom of the screen
  (*+ New* under PLAYLISTS, say), a tooltip could move up over the pointer, so a click closed the
  tooltip instead of pressing the button, and it took two or three tries. Now a button's tooltip
  sits just below it, or just above it where there's no room below.

## 0.9.12 (2026-10-31)

Fixed:

- **Right-click menus really no longer come out cut off:** 0.9.11's fix for this didn't reach the
  cause. On Windows the menu's window could take its size before the menu had worked out how wide
  it needed to be, and keep it, so the first right-click after starting (or after a new kind of
  menu, such as the first one in a playlist) cut off the right edge. Now a menu that comes out too
  small opens again straight away, the right size.

## 0.9.11 (2026-10-31)

New:

- **WMA files play on Windows:** GZJam left `.wma` files out of the library altogether. Now they
  appear and play on Windows, with their tags, and **Ratings in the song files** reads the stars
  Windows Media Player and MediaMonkey keep in them. On a Mac or Linux they're listed, and say
  they play only on Windows. A WMA bought online years ago may be copy-protected: GZJam says so,
  since only the player it was bought for can play it.

- **Drag songs from your file manager onto a playlist:** files and whole folders from Explorer,
  Finder or a Linux file manager went onto a deck or into the queue, but not onto a playlist. Now
  they can go onto a playlist's name, or into an open playlist where the line shows. A playlist
  holds songs from your music folders, so one from elsewhere (a USB stick) is left out, and GZJam
  says so.

Fixed:

- **Right-click menus no longer come out cut off:** the first time the song list's menu opened
  (in a playlist, say), its right edge could be cut off, hiding key hints such as *Del* and the
  arrows of its submenus. Opening it again showed it right. Now it's right the first time.

## 0.9.10 (2026-10-30)

Changed:

- **Load the next song onto the deck you've crossfaded away from:** GZJam protects the deck the
  room hears, so a song isn't loaded over it by accident. It protected a deck playing OFF AIR too,
  so after crossfading over you had to pause the old deck first. Now only the deck on air is
  protected: the other one takes the next song straight away, while it plays on quietly. In a
  blend, both decks are on air, so both stay protected.

Fixed:

- **A damaged .m4a no longer freezes GZJam:** when the start of an .m4a file is damaged, the
  part of GZJam that plays sound spent over two minutes trying to read it, and everything else
  waited: GZJam stopped responding, as if it had crashed. Now GZJam sees the damage at once and
  says so ("the file is damaged") when you load or preview the song.

## 0.9.9 (2026-10-30)

New:

- **iTunes playlists saved as text import too:** iTunes' *File › Library › Export Playlist* saves
  plain text unless you choose M3U. Settings › Library › **Import playlists** (renamed from
  *Import playlists (M3U)*) now takes those `.txt` files as well, including ones from another
  computer.

Fixed:

- **MP3s with a damaged tag play:** some MP3s have a broken block of tag data (often the album
  art) in front of the music. GZJam said it couldn't play them and listed them by file name only,
  with a length of 0:00. They now play, with their title and artist, and their length once
  they've been analyzed. The first time this version looks through your music it reads the tags
  again, once.
- **Playlists from another computer, more of their songs found:** a song moved deeper than the
  rest of its folder (`Music\Blues` now `Music\Archive\Blues`) is found, the counts before
  importing are right when two files have the same name, and playlists made on Windows work on a
  Mac or Linux.
- **The startup screen's logo is twice the size,** so it can be read.

## 0.9.8 (2026-10-30)

New:

- **Add a song to a playlist from a deck or the queue:** right-click the song on a deck (or open
  its ⋯ menu with four decks), or right-click songs in the queue, › *Add to playlist*. No more
  finding the song again in the library first.

Changed:

- **Other music programs keep playing while GZJam is open (Windows), on new installs:**
  *Speakers for GZJam alone* is now off to start with. On, it keeps notification sounds out of
  the room, but it also stops a music player or editor using the same speakers, with only a
  puzzling error there. Turn it on in Settings › Sound for a laptop kept for gigs. If you already
  have GZJam, your setting stays as it is.

Fixed:

- **The playlists stay where you scrolled them:** adding a song to a playlist sent the list of
  playlists back to the top, and with a playlist open, the song list too. Now both stay put, so
  adding songs to several playlists one after another is easy.
- **BPMs of 0 or 1 are gone:** some songs carry a junk BPM in their tags, and GZJam showed it
  instead of the BPM it detected. Those tags are now ignored. The first time this version looks
  through your music it reads the tags again, once, so the right BPMs appear.

## 0.9.7 (2026-10-29)

New:

- **Playlists from another computer import with their songs:** an M3U made where the music was
  somewhere else (`D:\Music\Swing` then, `C:\Music\Swing` now, or an old laptop's playlists from
  years ago) used to find none of its songs. GZJam now finds each one by its file name and the
  folder it's in, and says where it found them before importing. There's nothing to edit in the
  playlist files, and a song whose name only matches another album's is left out, not guessed.

## 0.9.6 (2026-10-29)

Fixed:

- **Resizing the queue's columns works:** dragging the line beside album, genre, year, played, BPM
  or time didn't follow the mouse. The column grew the other way, and the line was nowhere to be
  seen. Now each one shows a thin line, lit when the mouse is over it, on the side toward the
  title (before the column, unless you've moved it in front of the title), and it stays under the
  mouse as you drag. A column also stops short of pushing others out of sight.

## 0.9.5 (2026-10-28)

New:

- **EQ a song without loading it:** right-click it in the song list, a playlist, the queue or
  History › *EQ…*. The same EQ panel as a deck's opens beside it, with *Preview in headphones* to
  hear it while you set it. It's used when the song is loaded later, and a deck already holding
  it follows at once.
- **Export a playlist, the queue or a night as files:** right-click a playlist, the queue › *Export
  as files…*, or a History night's ⋯. Pick where (a USB stick, say): the songs are copied there in
  order into a new folder, as *01 - Artist - Title.mp3*, with a playlist file beside them that plays
  from wherever the folder goes. A spare copy of the night's set, or one to hand to another DJ.
  GZJam says first how many songs, how big, and the room there. It only copies: your files are
  never moved or changed, and nothing is overwritten.
- **Restore a backup on another computer, with the music somewhere else:** a new laptop, another
  drive, or from Windows to Linux. If the backup's music folders aren't there, GZJam asks where
  each one is now, offering the likeliest (a folder of the same name with the songs in it) and
  saying how many of its songs it found. Everything you gave your songs comes along.
- **With the decks hidden, their rows atop the queue show what the queue shows:** labels, the ♥,
  energy, album and the rest, as you've chosen in the queue's menu › *Show*, lined up with the
  queue's. The BPM is the one the room hears, with the deck's pitch.
- **Column names over the queue:** drag a name to put its column elsewhere (BPM before the title,
  say), and drag the line after album, genre, year, played, BPM or time to make it wider or
  narrower. Remembered, and the decks' rows atop the queue follow. They don't sort: the queue's
  order is the running order. Switch them off, or put the columns back as they came, from the
  queue's menu › *Show*.

Changed:

- **The headphone preview plays a song as a deck will:** with its EQ, its evening out and loudness
  matching. Before, previews played every file as it was.

Fixed:

- **Narrow song list columns keep their names and their text.** A column made thin lost its name
  long before it had to (BPM and Year went blank at about 50 pixels) and showed only a digit or two
  of the BPM. Now the name and the text show while they fit, and end in "…" when they don't.
- **A narrow queue no longer overlaps.** With the queue panel made thin, a song's title ran over its
  number and the BPM and time ran off the edge. Now what the queue shows gives way a part at a time,
  album first and BPM and time last, and the title and artist shorten with "…". The auto-play row
  and the Queue and History tabs fit too.

## 0.9.4 (2026-10-27)

New:

- **A queue as big as the song list: Ctrl+L** (Cmd+L on a Mac), or the arrow beside the queue's
  fold arrow. The queue takes the room in the middle, with the song list narrowed beside it, for
  nights spent reordering a long queue. The same key gives the song list the room back, and each
  way keeps its divider where you left it.
- **Choose what the queue shows:** right-click the queue › *Show*. Album, genre, year and when a
  song was last played can join the title, artist, BPM and time, and album art, the ♥, energy and
  labels can be left out. Remembered.
- **Grouping and Comment columns** in the song list (right-click a header to show them), read from
  the song files, where iTunes, Music and many other players keep them: the dance, the feel, the
  era. Long text is cut off, and the whole of it shows when you point at it. Grouping is searchable
  too, by plain words or `grouping:balboa`. The first scan after updating reads every song again,
  once, which takes a few minutes in a big library.

Changed:

- **Hidden decks sit at the top of the queue,** in the order the room will hear them: the deck it
  hears now, with its play key, time left and filling red bar, then the other deck, then the queue,
  so the running order is in one column. Drop a song on a deck's row to load it. With the queue
  folded away or History showing, the line under the top bar stands in for them as before.

Fixed:

- **The Energy column resizes** like the others: the line between Energy and Played wouldn't move.

## 0.9.3 (2026-10-27)

New:

- **A key for Settings: Ctrl+,** (the usual one, Cmd+, on a Mac) **or Ctrl+O,** O for Options.
  The same key again, or Escape, closes it.
- **The red on-air bar fills up as the song plays,** along the top of the deck the room hears:
  bright for what's played, dim for what's left, on every size of deck. It's full when the time
  left reaches 0:00.
- **Hide the decks** for the most songs on screen. One line under the top bar takes their place: the
  song the room hears with its play key, time left and on-air bar, and what's next.
- **A deck-size switch in the top bar:** full, compact or hidden, one click each, the size now lit.
  Also Ctrl+D (compact) and Ctrl+Shift+D (hidden), Cmd on a Mac, Settings › Decks › *Deck size*,
  and the grip under the decks: a little up for compact, further for hidden.
- **Fold the library or the queue panel away** with the arrow in its header, or by dragging its
  divider almost to the edge. It becomes a slim strip with its name, and a tap anywhere on the strip
  opens it again: no hunting for a divider at the screen's edge, where touch screens take swipes for
  themselves. The panels' widths are remembered too.
- **More room for playlists:** the arrow beside LIBRARY folds the folders down to your music folder,
  and the playlists take the rest of the column. Or drag the grip on the PLAYLISTS header to make
  the list longer or shorter. Both are remembered.

## 0.9.2 (2026-10-26)

New:

- **Full screen: F11,** and F11 again to go back (on a Mac, also Ctrl+Cmd+F). While it's on, a key
  at the right end of the top bar leaves it too, for a touch screen with no keyboard. Next time
  GZJam opens, it's maximized rather than full screen.
- **Keys for the decks, the crossfader and auto-play** (Cmd instead of Ctrl on a Mac):
  **Ctrl+1 / 2** play or pause a deck (two presses on air, if you've chosen two taps), **Ctrl+Shift+1 / 2**
  its CUE, **Ctrl+Alt+1 / 2** load the selected song onto it (protected as always),
  **Ctrl+← / →** glide the crossfader, **Ctrl+P** auto-play on or off. With four decks, 3 and 4 too.
  The buttons' tooltips say their keys. FADE OUT has no key on purpose. If a key doesn't work on your
  keyboard (a Mac, or a layout other than US English), please say so.

Changed:

- **Tapping or dragging along a position bar moves the song when you let go,** in the preview bar
  and on a deck's whole-song waveform. Until then it plays on, and the playhead follows your finger.
  A finger held on the bar made the sound stutter, since every tiny movement moved the song.

## 0.9.1 (2026-10-26)

New:

- **QUIT GZJAM in Settings,** at the bottom of the side column: a way to close GZJam on Linux
  desktops that draw no title bar (Hyprland), so no close button. It asks first while the room hears
  music.
- **A song added to the queue or a playlist it's in already** still goes in, but the top bar says
  so (*"Shiny Stockings" is in the queue already (5th)*), with **Undo** to take the new copy out
  again.
- **MAIN and PHONES volume from the keyboard:** Ctrl+↑ and Ctrl+↓ (Cmd on a Mac) turn MAIN up or
  down a little each press; with Shift, PHONES. They work from anywhere, the search box too.
- **Choose the loudness target:** Settings › Sound › *Loudness target*, under *Match loudness*.
  -16 LUFS as before, or -18, -20 or -23 for more headroom on a mixer or PA that clips easily (turn
  its channel up to make up for it). Quiet, peaky old transfers also come up closer to the rest.
- **The user guide: plugging into the venue's sound** (under *At a gig*): which input and cable,
  why mono, setting the levels so nothing distorts or hisses, a powered speaker with no mixer, and
  what to try for hum.
- **Auto-play can fade each song out after a set time** (1:00 to 5:00), for classes and practice
  nights: in auto-play's new **⋯** key, beside the gap. Each song fades out, then the gap, then the
  next; the deck's time counts down to the end of the fade. Songs shorter than that play to their
  end. What's set in the **⋯** key shows under AUTO-PLAY.
- **Auto-play can wait for you after each song** (in the **⋯** key): the next song is lined up and
  the crossfader moves over, but it waits for you (or the teacher) to press play.
- **Auto-play can stop at a set time** (in the **⋯** key): the song playing then is the last, and
  auto-play turns itself off. Waiting and the stop time are for tonight: they're off again the next
  time you open GZJam.

Changed:

- **New installs: the deck the room hears takes two taps to pause or fade out,** so a stray touch
  or click can't stop the dance. The first tap says *Tap again to pause* (or *to fade out*) and
  lights the key red. If you already use GZJam, your setting stays as it is; to switch, choose *Tap
  twice* in Settings › Decks › *Pausing or fading out the live deck*.
- **The top bar says the analysis of your songs is a one-time job.** On a new library it says
  *First-time analysis…*, then roughly how long is left; pointing at it explains what's happening
  and that GZJam is fine to use meanwhile. The Mixxx import says so too: the import takes seconds,
  the analysis after it is separate.

## 0.9.0 (2026-10-26)

New:

- **Compact decks,** for laptops: smaller decks so the library and queue show more songs. Switch
  with the arrows beside the gear, Ctrl+D (Cmd+D), or the grip under the mixer, as often as you like
  during a night.
- **Import playlists (M3U)** from MediaMonkey, foobar2000, iTunes, VirtualDJ and most other
  players: Settings › Library. Each file becomes a playlist of the same name, in order.
- **Ratings saved in the song files** (by MediaMonkey, foobar2000, Windows Media Player and
  others) come over as hearts for your unrated songs: 4-5 stars ♥, 1-2 a broken heart. Settings ›
  Library › *Ratings in the song files*. The files are only read.

Changed:

- **Fade out on air takes two taps too,** when you've chosen two taps to pause the deck the room
  hears (Settings › Decks › *Pausing or fading out the live deck*): a fade ends the dance as surely
  as a pause.
- **Space previews in the queue too,** as in the library.
- **The decks come back after a normal close too,** not just the queue: each with its song, tempo
  and cue button, paused at the start of the song. Closing GZJam no longer loses what was loaded.
  After a crash they still come back exactly where they were.
- **American spelling throughout:** *color*, *center*, *gray*, *license* and the rest, in GZJam
  itself (*Full license texts*, *Maximize*) and in the guide.

Fixed:

- **Delete in the queue** left nothing selected, so the arrow keys stopped working until you
  clicked in the queue again. The next song is selected now.
- **A song deleted beside a copy of itself** (same size and date) could be taken as moved onto
  the copy, which then got its hearts, cues and playlist places. With more than one music folder only.
- **Settings › About's links say where they go:** *User guide · GZJam on GitHub*. The project's
  address beside *User guide* read as the guide's own address, so it was clicked instead.

## 0.8.0 (2026-10-25)

New:

- **GZJam says when a new version is out.** At startup it asks GitHub for the newest release, and
  if there's one, says so quietly in the top bar, with a link to what's new and the downloads.
  Never during a set: it goes as soon as the room hears music. Close it and that version isn't
  mentioned again. Nothing about you or your music is sent, and nothing is downloaded or installed
  by itself. Don't want it? Settings › About › *Tell me when a new version is out*; off, GZJam
  never goes online by itself. To look whenever you like, even with it off: Settings › About ›
  *Check now*.

- **The night comes back after a crash.** If GZJam closes without warning, or the laptop dies or
  restarts mid-dance, the next start puts back the queue and the decks as they were: each song
  paused where it was, at its tempo, with its cue button. Nothing plays until you press play, and
  auto-play stays off until you turn it on. A song that's gone since (a drive not plugged in) is
  left out, with a note.
- **The queue is still there the next time you open GZJam,** after a normal close too, so it can
  be built ahead of a night. The decks start empty.
- **Back up your library, and restore it** (Settings › Library): hearts, labels, cues, trims,
  EQ, BPMs, playlists, History and your Settings, in one file to keep on a USB stick or in a
  cloud folder (your music files aren't in it). Restoring says what's in the backup and asks
  first, then GZJam opens again with it; the library it replaces is kept, not deleted. A backup
  from a newer GZJam is refused. GZJam also keeps a copy of its own, once a day it's opened, the
  last five beside the library.
- **A user guide:** getting started, the outputs, the decks, the library, auto-play, History,
  Settings, a checklist for the night and what to do if the sound stops. In
  [the user guide](https://github.com/GemZombie/GZJam/blob/main/docs/GUIDE.md), and linked from Settings › About.

Fixed:

- **Headphones unplugged during a night go quiet, and come back by themselves** when plugged in
  again, with no trip to Settings. The preview never moves to the speakers or anywhere else, and
  the room plays on untouched. A notice says so both ways, and CUE in the top bar says *Unplugged*
  meanwhile. The booth does the same.
- **With two taps to pause, a quick tap while the screen is frozen no longer pauses the room.**
  If the screen stalled for a moment during a tap, the tap could count as a press-and-hold and
  pause the deck on one tap. GZJam now goes by when the tap really started and ended.
- **A song moved to another music folder keeps its marks** (hearts, labels, cues, playlists,
  plays), as a song renamed within one folder already did.
- **A song in the queue or on a deck follows when it's renamed or moved:** it loads from its new
  name, and a deck that's playing plays on.
- **Settings › Sound warns about headphones on *Default*,** which follows the computer's own choice:
  unplugged, the computer may move the preview to another output, even the room's.

## 0.7.3 (2026-10-24)

New:

- **Play a song straight from the file manager.** Drag a file from Explorer, Finder or your Linux
  file manager onto a deck, or any number of files and folders into the queue. A song from
  outside your music folders, say one a dancer brings on a USB stick, plays like any other and
  shows in History, without joining your library. A song from your library keeps its marks.
- **Start over with an empty library:** Settings › Library › *Start over…*. GZJam closes and opens
  again with no music folders, for a fresh start or to add your music again from scratch. Your
  music files aren't touched and your Settings stay; the old library isn't deleted, but kept in
  a "previous libraries" folder beside it.

Fixed:

- **On a Mac, the menu bar says GZJam,** not "Avalonia Application".
- **The activity log says what the library is doing:** each scan of a music folder (songs found,
  read, added and removed, how long it took, and any error) and each time the library's list is
  rebuilt. On one Mac, adding a large folder left the library empty until GZJam was restarted;
  the log will now show why, if it happens again.

## 0.7.2 (2026-10-24)

Changed:

- **One output for both is a switch of its own,** easy to find: Settings › Sound › *One output for
  both (splitter cable)*, which says what to plug in. On, the Speakers and Headphones rows say
  which side each is on, and the top bar starts with *Left* and *Right*, where a long output name
  used to hide it. It used to be an entry in the Headphones list.

## 0.7.1 (2026-10-24)

Changed:

- **GZJam says who it's for:** Settings › About, and the app menu on Linux, now call it a simple
  DJ app for social dance nights.

Nothing else a DJ would notice. This is the release to try with the new
[testing checklist](https://github.com/GemZombie/GZJam/blob/main/docs/TESTING.md), on Windows, a
Mac or Linux.

## 0.7.0 (2026-10-24)

New:

- **Playlists: plan a set before the night.** Under the folder tree, *+ New* makes one; drag songs
  onto its name, or right-click songs › *Add to playlist*. Tap a playlist to open it in the song
  list, numbered, in its order: drag rows to reorder them, and Delete (or right-click) takes a song
  out of it, never out of your library. A song can be in a playlist twice. *Add to queue* puts
  the whole playlist on the end of the queue (right-click a song for *Add to queue from here*),
  and auto-play can run it. The queue's menu and a night in History can each be saved as a
  playlist too. Import from Mixxx brings your Mixxx playlists across, in their order.
- **A booth output:** a monitor speaker for you at the DJ table, for a big room where the
  speakers face away from you. Choose it in Settings › Sound › Booth: it plays what the room
  hears, at its own volume, and never the headphones' preview. Off unless you choose one.
- **Speakers and headphones from one output,** for a laptop with only a headphone socket: with a
  splitter cable, the room plays from the left side and your headphones from the right, each in
  mono. Choose it in Settings › Sound › Headphones › *Speakers' output, right side*.

Changed:

- **Menus stand out from the panels behind them:** a step lighter, with a brighter edge, so on a
  dim screen it's clear where a menu ends and the song list begins.
- **Faster searches in very large libraries.** With 100,000+ songs, the whole library lists about
  a third faster, BPM searches about a third faster, and `rating:`, `energy:` and `played:` are
  instant. Smaller libraries are a little faster too.

Fixed:

- **A song renamed or moved keeps its heart, energy, labels, cues and the rest.** Renaming a
  file (or its folder), in a tag editor or anywhere else, used to make GZJam treat it as a new
  song: its marks were lost from view, it dropped out of your playlists, and its Played column
  started over. Now they all go with it, whether GZJam was open or not, as long as it stays in
  the same music folder you added.
- **The BPM and Label menus by the search open with their choices again.** A click opened them
  empty, just a thin gray line under the button. A compact deck's ⋯ menu (with four decks) had
  the same fault.
- **A library a newer GZJam has updated no longer makes GZJam close without a word.** Going back
  to an older GZJam (or from a test build) used to make it vanish as it started; now it says
  your library is from a newer GZJam, and offers the newest one. Nothing is changed or lost.
  And from this version on, an older GZJam opens a library a newer one has updated, as long as
  the newer one only added to it (as most updates do).

## 0.6.0 (2026-10-24)

New:

- **Album art on the decks and queue,** small, to see at a glance that the right record is on the
  right deck. It's the picture in the song's file, or failing that the cover in its folder
  (`cover.jpg`, `folder.jpg`, `front.jpg`, or the folder's only picture). A song without one shows
  a dim record in the deck's color. The library has an Art column too, hidden to start with
  (right-click a column heading to show it): an album's songs all share one picture, so in a long
  list it doesn't tell them apart. GZJam keeps small copies of the pictures in its own folder;
  your music files are never changed, and nothing is downloaded.
- **Even out a recording.** For an old record whose quiet passages are hard to hear and loud ones
  too loud: the EVEN fader in a deck's EQ panel brings them closer together (a compressor). It
  works around the song's own loudness, so the same setting suits a quiet transfer and a loud
  one; at the top, passages 20 dB apart end up about 7 dB apart. Off at the bottom, and
  remembered for the song with its EQ.
- **Move the mid band.** Under the MID fader, the arrows move the band a third of an octave at a
  time, from 200 Hz to 5 kHz, to find just the frequency that's boomy or harsh. Tap the
  frequency for 1 kHz again. Remembered for the song.
- **Auto-play's gap shows what's coming.** Through the gap of silence between songs, the
  crossfader slides over to the next deck (the room is silent, so nobody hears it move) and that
  deck says *STARTS IN 3*, counting down, its light blinking, where ON AIR shows. Grab the
  crossfader during the gap and it's yours: auto-play leaves it where you put it.
- **The time readout blinks in a song's last 30 seconds,** as on CDJs: on the deck the room
  hears, counted to where its music ends (after trimmed silence, with the tempo and armed jumps
  taken into account). Time to have the next song ready.

Changed:

- **The dividers between the folders, library and queue have a grip** to show where to drag
  them, and in touch mode a finger needn't land exactly in the gap.
- **A deck's number is printed above its title,** as *DECK 1* in the deck's color, with ON AIR
  beside it while the room hears it, rather than in a colored square beside the title. The album
  art has the corner instead, and the title and artist have more room. With four decks it's just
  the number, and ON AIR sits just before the EQ key.
- **The close-up scrolls more smoothly zoomed in tight.** A deck reports where it is in uneven
  steps; the close-up used to make each small correction in one frame, a visible jerk when a
  couple of seconds fill the screen. Now each is spread over the next moments, and no single
  report can pull it far, so the music glides past (about five times steadier, measured), and
  it stays as close to what the room hears. Zoomed right in, the shape is smoother too.
- **Flat** in the EQ panel now puts everything back: the bands and gain at 0 dB, the mid at
  1 kHz, and evening out off.

## 0.5.0 (2026-10-23)

New:

- **A close-up of the song on each deck.** Above the whole song, a few seconds around the
  playhead scroll past it, beat by beat, so you can see the end of a phrase coming before you tap
  a cue key, and find the exact spot for a cue, a jump or where a song starts. The box on the whole
  song shows what the close-up covers. The mouse wheel or a pinch shows more or less (2 to 30
  seconds; 8 to start with). On a deck the room can't hear, drag the close-up to move through the
  song like a record, or click a spot to go there. Right-click or long-press it for the same menu
  as the whole song, with "here" just where you pressed. With four decks there's no room for both:
  the mouse wheel or a pinch on a deck's waveform zooms it in, and out again.
- **Drag the markers.** A song's start and end, either end of a jump, and its cues can be dragged
  along the close-up (for precision) or the whole song (for big moves), by mouse or finger. Let go
  and it's saved for the song. It works on air too, since moving a point changes nothing the room
  hears until the music gets there; somewhere a point can't go (a cue on top of another, say), it
  goes back and says why. A deck waiting at its start follows the start when you move it.
- **Tap tempo.** For a song whose BPM is wrong: on a deck, BPM menu › *Tap tempo…*, then tap the
  pad (or press Space) along to the beat. The BPM shows after four taps and settles the longer you
  tap; stop for two seconds to start again. SET makes it the song's BPM, saved in GZJam, not the
  file. With the deck's tempo changed, you tap what you hear and it works out the song's own BPM.
  It covers only that deck's waveform, so you can keep mixing while you tap a song in your
  headphones.
- **Labels on the decks and queue, and renaming them.** A song's labels now show after the artist
  on its deck and its queue row, as in the library, in whatever room the title and artist leave.
  Rename a label from Labels › *Rename a label* (right-click songs) or the Label button by the
  search; a search for it follows the new name. Rename it to another label's name and the two
  become one.
- **Choose how near `~bpm:` searches reach.** Settings › Library › *Near a BPM*: ±8% to start with
  (as far as the tempo slider goes), from ±1% to ±20%. The BPM button's *Near Deck* choices follow
  it. For one search, type `~bpm:140/5`.
- **A startup screen.** The logo shows the moment GZJam starts, just where its window will be,
  while it opens your library and outputs; then the decks appear. It's there only as long as that
  takes (about a second), never longer. On Windows and Mac; on Linux GZJam starts as before, for now.

Changed:

- **GZJam is ready about a second sooner** from when you start it: the downloads now come
  compiled ahead of time, rather than compiling as GZJam starts.
- **A new logo and app icon:** a waveform wrapped into a G, and the name in letters cut into bars
  like a waveform. It's in the top bar and on Settings › About too.

Fixed:

- **A hint or the "Analyzing…" label never makes a deck taller.** With four decks in touch mode,
  they used to push the deck down a few pixels while they showed.

## 0.4.0 (2026-10-23)

New:

- **A level meter on each deck,** along its edge beside the mixer. It shows the deck's level
  before the crossfader, so you can see a deck you're cueing is too quiet or too loud before the
  room hears it. The top light means as loud as the speakers go.
- **Cue keys: go to a point in the song at a tap.** Right-click (or long-press) the waveform ›
  *Cue 1 here* or *at the playhead*, up to four per song. A numbered key for each appears over the
  waveform, and a numbered flag marks the spot: tap the key and the deck carries on from there at
  once, on air too, at the moment you choose (wait for the end of a phrase, then go to the outro).
  With four decks, they're in the deck's ⋯ menu. Saved for the song in GZJam, never in the file.
  Import from Mixxx brings over your hot cues 1 to 4 as cue keys 1 to 4, for songs that don't have
  cues in GZJam yet.
- **Phones mix: hear the room in the headphones too.** A new fader under MAIN and PHONES blends
  what the headphones hear, from what's cued (CUE, where it starts: as before) to what the room
  hears (MAIN), with both at full in the middle. Keep one ear on the dancers while you preview
  the next song.

Changed:

- **One bar at the top on Windows and Mac:** GZJam's top bar is now also the window's title bar,
  giving the decks and library about 50 more pixels. Drag its empty space to move the window, and
  double-click it to maximize; minimize, maximize and close sit at its end. Linux keeps its own
  title bar where it has one.

Fixed:

- **Nothing on a deck moves when it starts or goes on air.** The ON AIR line used to appear above
  the title and push it, the waveform and (with four decks) the title down or sideways; its space
  is now kept.
- **The JUMP key fits a four-deck waveform** in touch mode, instead of making that deck taller.
- **With four decks, all four are the same height,** lined up with the mixer beside them. In
  touch mode the upper decks used to be taller than the lower ones.

## 0.3.0 (2026-10-22)

New:

- **Windows: the speakers are GZJam's alone.** While GZJam is open, no other program's sound (a
  notification, a browser) can reach the room through the speaker output. Settings › Sound ›
  *Speakers for GZJam alone*, on by default, for an output chosen by name (not *Default*). The
  headphones stay shared. If the card is unplugged mid-set, the music moves to the computer's
  default output and GZJam says so. When those speakers are also Windows' default output, Settings
  says other programs may refuse to play, and how to avoid it.
- **GZJam asks before closing while the room is hearing music**, so a stray click on the close
  button can't stop the set. *Keep playing* is the default (Enter and Escape choose it). Music only
  in the headphones doesn't count, and GZJam never holds up the computer shutting down.
- **Extra protection against crackles** (Settings › Sound): for a computer where the sound crackles
  or drops out. Play and the crossfader respond a little later. The activity log notes when the
  speakers' sound runs dry, and the README has a short troubleshooting list.
- **Read all tags again** (right-click a music folder in the library): for tags edited with a
  program set to keep the file's date, which GZJam wouldn't otherwise notice. GZJam also rereads
  every song by itself whenever it gets better at reading tags.

Fixed:

- **The speakers always open, even if the headphones can't** (they're silent, and GZJam says why).
  Before, both stayed shut and the decks played to nothing.
- **Headphones never end up in the room after an unplug.** When the speakers fall back to the
  computer's default output and that's where the headphones are (a laptop taken off its dock), the
  headphones are switched off, with a notice.
- **BPMs over 1000** (Pink Panther Theme showed 1180) for songs whose tags store the BPM ten times
  over, in libraries first scanned before 0.2.1. They're corrected once when GZJam starts, in the
  library and in History.

## 0.2.1 (2026-10-22)

The first public release. (0.2.0 was never released: a test failed on the Linux build machine.)

- **Your music folders as the library:** a folder tree, search that covers everything under the
  folder you pick, and filters like `bpm:130-150`, `~bpm:140`, `artist:`, `year:`, `label:`,
  `rating:`, `energy:` and `played:`.
- **Two or four decks:** tempo with key lock, one-button fade-out, waveforms, and protection against
  loading over a song the room is hearing.
- **Queue and auto-play** with a gap of real silence between songs (silence at the start and end of
  each file is found automatically).
- **Headphones:** a cue button per deck and a preview player on every song. The crossfader only
  affects the room.
- **Sound:** mono for speakers and headphones (on by default), loudness matching, per-song EQ,
  speaker and headphone volume, a level meter and a safety limiter.
- **Marking songs:** a heart or broken-heart rating, an energy mark, and labels.
- **History:** every night saved as a session, with set lists to export as text or a spreadsheet.
- **Track prep:** BPM detection with easy fixes, start and end points set by hand, and jumps (skip
  ahead or repeat a part at the end of a phrase).
- **Import from Mixxx:** ratings, crates (as labels), history and locked BPMs. Mixxx's own files are
  never changed.
- **Touch:** everything works by finger, with a touch mode for bigger keys and rows.
- **Outputs:** speakers and headphones on separate outputs. On Linux, a sound card can be used
  directly so other programs can't reach the PA, and outputs have clear names ("Built-in: HDMI 1",
  "Cable Creation (USB)").
- **Settings** in one place, by section: Sound, Decks, Screen, Library and About.

Plays MP3, FLAC, WAV, AIFF, OGG Vorbis, Opus and Apple Lossless everywhere, and AAC on Windows and
Mac.
