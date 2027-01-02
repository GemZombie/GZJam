# GZJam user guide

GZJam is a free DJ app for social dance nights: swing, West Coast, blues, ballroom and more. You
play whole songs, choose them for the floor, and keep the music going without surprises. This
guide covers everything GZJam does, from your first song to what to do if the sound stops.

![GZJam during a set: Deck 1 on air, Deck 2 cued in the headphones, a search of the library, and the queue](images/main-screen.png)

**Contents**

1. [Getting started](#getting-started)
2. [The screen](#the-screen)
3. [Outputs: speakers, headphones and booth](#outputs-speakers-headphones-and-booth)
4. [Decks](#decks)
5. [The mixer](#the-mixer)
6. [The library](#the-library)
7. [GZCrate](#gzcrate)
8. [Your own music server](#your-own-music-server)
9. [The queue and auto-play](#the-queue-and-auto-play)
10. [History and set lists](#history-and-set-lists)
11. [Settings](#settings)
12. [At a gig](#at-a-gig)
13. [Problems](#problems)
14. [Keys and gestures](#keys-and-gestures)

---

## Getting started

1. **Install GZJam.** [Download the latest release](https://github.com/GemZombie/GZJam/releases/latest)
   and pick the file for your computer (see the [README](../README.md#download)). The first time
   you open it, Windows or macOS may ask you to confirm, since GZJam isn't signed with a paid
   certificate.
   On a **Raspberry Pi 5** (or another Linux computer with a 64-bit ARM processor), pick the file
   ending `-linux-arm64`: on Raspberry Pi OS, the `.deb`. Start the Pi from an SSD rather than an SD card
   if you can (GZJam's library lives on the drive it starts from), and plug in a USB sound card: the Pi has no
   headphone jack, so cueing needs one. The Pi is new for GZJam, so play a few hours at home with
   it before a night.
2. **Add your music.** Click **+ Folder** above the folder tree and pick your music folder. GZJam
   lists its songs in a few seconds (13,000 songs take about 3), then keeps watching it: songs you
   add, rename or delete later show up by themselves. You can add more than one folder.
   **GZJam never changes your music files unless you ask it to,** by moving songs in Organize music,
   or by dragging one from the queue to a folder and saying yes. Hearts, labels, cues and everything
   else you give your songs live in GZJam's own library.
3. **Choose your outputs.** Click **MAIN** in the top bar (or the gear, then *Sound*). Pick the
   **Main output** (what the room hears) and the **Cue output** (your headphones). Choose them by
   name rather than *Default*. Only one output? See [one output for both](#one-output-for-both-a-splitter-cable).
4. **Load a song.** Drag it from the list onto Deck 1, or right-click it › *Load to Deck 1*.
5. **Play it to the room.** The crossfader decides which side the room hears. Tap **1** under the
   crossfader, then press play on Deck 1: the deck says **ON AIR**.
6. **Cue the next song.** Load a song onto Deck 2 and press its **CUE** key: you hear it in the
   headphones while the room hears Deck 1. Or tap the 🎧 icon on any row in the list to preview it
   without loading it at all.
7. **Change over.** When Deck 1's song ends, press play on Deck 2 and tap **2** under the
   crossfader (it glides over in a moment). Or let [auto-play](#the-queue-and-auto-play) do it.

While GZJam works through your library the first time, the top bar says *First-time analysis…*:
it's listening to each song once, start to finish, to find where it really starts and ends, its BPM,
its loudness and its waveform. On a big library this takes a while (an hour or two for 12,000 songs,
depending on the laptop); once enough songs are done, the top bar says roughly how long is left, and
pointing at it says how many are done. It's done once: after that, only songs new to your music
folders are analyzed. You can play right away; a song you load or queue is analyzed first.

Now and then a new version of GZJam analyzes songs better, and listens to each one again, once: the
top bar then says *Updating analysis…*.

---

## The screen

- **Top bar:** the clock, what's happening in the background (scanning, analyzing), short notices,
  and your outputs: **MAIN** (the speakers), **CUE** (the headphones) and **BOOTH** once you've
  chosen one. A green light means it's playing; red or amber means it isn't connected. Click one to
  open Settings › Sound with its output picked out and its list open. The gear opens Settings.
- **Decks** along the top, with the **mixer** between them.
- **The library** below: the folder tree and playlists on the left, the song list in the middle.
- **The queue and History** on the right, with **AUTO-PLAY** and the **GAP** above them.

The dividers between the panels can be dragged to give one more room. To give the song list the
whole width, fold the library or the queue away with the arrow at the right of its header (or drag
its divider almost to the edge): it becomes a slim strip with its name, and a tap anywhere on the
strip opens it again. GZJam remembers the panels' widths, and which are folded.

**A long queue:** press **Ctrl+L** (Cmd+L on a Mac), or the arrow beside the queue's fold arrow, to
give the queue the room in the middle, with the song list narrowed beside it: handy on a night
spent reordering a queue of a hundred songs. The same key gives the song list the room back. Each
way keeps its own divider, where you last dragged it.

**Full screen:** **F11** (on a Mac, also **Ctrl+Cmd+F** or the green window button), and F11 again
to go back. In full screen, a key at the right end of the top bar leaves it too, for a touch screen
with no keyboard. Escape doesn't leave it, since Escape does other things in GZJam. Next time GZJam
opens, it's maximized rather than full screen. On tiling Linux desktops such as Hyprland, use the
desktop's own full-screen key.

---

## Outputs: speakers, headphones and booth

GZJam is the mixer: it sends the room's music to one output and your headphones to another.

- **Speakers:** what the room hears.
- **Headphones:** what you're cueing and previewing. **Never the room's output**: GZJam never sends
  the headphones to the speakers, even if something is unplugged.
- **Booth:** an optional monitor speaker at the DJ table, for big rooms where the speakers face
  away from you. It plays what the room hears (never your previews), at its own volume (*Booth
  volume*, under it in Settings).

A USB sound card for the speakers and the laptop's own jack for the headphones is the usual setup.

### One output for both (a splitter cable)

A laptop with one headphone jack and no sound card can still cue: turn on **Split output** in Settings › Sound, and plug a DJ splitter cable into the jack (one stereo
plug to two mono sockets). The room plays from the left plug, your headphones from the right, both
in mono. Hearing it the wrong way round? Swap the two plugs. The top bar shows *Left ·* and
*Right ·* before the output's name.

### Exclusive mode (Windows)

Off by default. On, while GZJam is open, other programs' sounds (a notification, a browser) can't
reach the room. Other music programs can't use those speakers either: a player or an editor
refuses to play, or says the sound card can't be used, until GZJam closes. So turn it on for a
laptop kept for gigs, and leave it off on a computer where you edit or play music in other
programs too. It works for speakers chosen by name, not *Default*. If the speakers are also
Windows' default output, every other program may refuse to play while GZJam is open: Settings
says so, and how to avoid it (choose another output as Windows' default).

(Before 0.9.8 it was on by default. Settings saved by an older GZJam keep what they had.)

### A microphone or line input

For announcements when the laptop is plugged straight into the PA. If there's a mixer in between, plug
the microphone into that instead: it's simpler, and there's no delay at all.

1. Plug the microphone in: a USB microphone, or one into a sound card. The laptop's own works too, for a
   quick try.
2. In Settings › Sound, choose it under *Microphone or line input*. Speak, and set its level so that the bar
   reaches about three quarters. *Music while you talk* is how far the music dips.
3. On the mixer, press **MIC** (or **Ctrl+T**, Cmd+T on a Mac). Its light is red while the room hears you.
   Press it again when you're done, and the music comes back.

The microphone goes to the speakers and the booth, never to your headphones, and through a limiter, so a
shout can't distort. It follows **MAIN**, as the music does. MIC is always off when GZJam starts, and goes off
if the microphone is unplugged. With compact decks MIC is at the end of MAIN, and with hidden decks it's
in the top bar.

- **It howls:** that's feedback, the microphone hearing the speakers. Stand behind the speakers, hold the
  microphone close, and turn its level down.
- **You hear yourself late:** Settings says by how much, usually under a tenth of a second. Talk without
  listening to the room. On Windows, choose the main output by name rather than *Default*: it's quicker.
- **Exclusive mode** (Windows) is off while a microphone is chosen, as your voice would be late with it. Choose
  *None* on nights without one.
- **Nothing comes in:** on Windows, see Windows' own Settings › Privacy & security › Microphone, and let
  desktop apps use it. A Mac asks once whether GZJam may use the microphone: click **OK**. It counts every sound
  input as one, and it may ask again after an update.

### When something is unplugged

- **The speakers' sound card:** within a couple of seconds GZJam says so and plays through the
  computer's default output instead, never the headphones' own. Plug it back in and GZJam switches
  back to it by itself, as soon as nothing is playing to the room (between songs with auto-play),
  with the headphones as you had them. The same if it wasn't plugged in when GZJam started. To
  stay on the other output instead, choose it in Settings › Sound, where your speakers are listed
  as *not plugged in* meanwhile.
- **The headphones:** they go quiet, and nothing moves anywhere else. The top bar's CUE says
  *Unplugged* with an amber light. Plug them back in and within a few seconds they're back, with a
  notice, without a trip to Settings. The booth does the same.
- **Headphones on *Default*:** Settings warns you, because *Default* follows the computer's own
  choice, and when the headphones are unplugged the computer may move your preview to another
  output, even the room's. Choose the headphones by name.
- **A laptop whose headphone jack and built-in speakers are one output** (common with Realtek
  sound): the sound chip itself switches to the built-in speakers when you unplug, and GZJam can't
  tell. Test it before a night: preview a song and pull the plug.

---

## Decks

Two decks to start with, unless you chose one the first time GZJam opened (it asks, beside adding
your music). Settings › Decks › *Decks* offers one, two or four (four: Deck 3 under Deck 1, Deck 4
under Deck 2, each half height).

**One deck**, if you play from a list rather than mixing: the deck shows the song the room hears,
with the mixer beside it, and the queue is your list. The song that plays next is at its top,
marked **NEXT**, with its 🎧 to hear it in the headphones and its own EQ. Double-click a song, or
drag it onto NEXT, to make it next; the queue and auto-play feed it as usual. There's no
crossfader, CUE, deck numbers or deck meter (MAIN's shows the same). **⏭** on the deck plays the next song: at once if the song
playing is paused or over; while it plays, it fades it out and the next starts after the gap, as
auto-play would, whether auto-play is on or not (two taps, if you chose two taps to pause).
With auto-play off, when a song ends the next one takes the deck, ready: press play to start it.
With auto-play on, through the gap, the song that ended stays on the deck, marked *ENDED*, and the deck counts down
where its time was (*NEXT SONG IN 3*), its light blinking and a bar along its top draining, until
the next one starts. Dropping a song on NEXT puts it in ahead: the song that was next moves down
to the top of the queue. The song playing is in the list too, as **NOW PLAYING**, between NEXT
and **PLAYED TONIGHT**, the songs already played,
dimmed, so the night reads top to bottom: the last three, or all of them with *Show all*. 🎧
previews one, right-click gives History's menu, and dragging one back into the queue plays it
again (a double-click does nothing there, so a played song isn't made next by mistake). The tempo,
rarely needed this way, is in the deck's **⋯** menu. Compact and hidden decks work as with two, their rows saying NOW PLAYING and
NEXT. Underneath it's two players, so the next song is read ahead and starts without a blip.

**Deck size:** on a laptop, the decks can be made smaller so the library and queue show more songs.
The switch beside the gear in the top bar has three keys: **full** decks, **compact** decks, and
**hidden** decks; the lit one is the size now. Or press **Ctrl+D** (Cmd+D on a Mac) for compact and
back, or drag the small grip under the mixer: a little up for compact, further up for hidden, down
again for bigger (a tap on it switches compact). Settings › Decks › *Deck size* has the same three.
Switch as often as you like during a night: nothing playing is affected.

**Compact decks** keep the title, time, waveform, play, CUE, FADE OUT and tempo, with the rest in
each deck's ⋯ menu. In the mixer, MAIN and PHONES lie down, the width of the mixer, with the
speakers' meter as a bar between them and the LIMIT light at the end of MAIN; the room EQ key sits
at the end of PHONES, and the crossfader under them (PHONES MIX is hidden but still applies). With
four decks, compact decks also leave out the waveforms. GZJam remembers the choice.

**In a narrow window** (a small laptop screen), a deck's row of buttons gives up what doesn't fit to
a ⋯ menu at its end: Eject first, then the 🎧, then the BPM. Play, CUE, FADE OUT and tempo always stay.

**Hidden decks**, for the most songs on screen (the switch's third key, or **Ctrl+Shift+D**,
Cmd+Shift+D on a Mac), fold the decks and mixer away. They sit at the top of the queue instead, in
the order the room will hear them: first the deck the room hears, with its play key (two taps on
air, if you've chosen two taps), its song, the time left and the red bar filling as it plays; then
the other deck; then the queue. So the whole running order is in one column. Drop a song on a
deck's row to load it, protected as on the deck itself. With the queue folded away or History
showing, one line under the top bar stands in for the decks: the same play key, song and time
left, then what's next. Everything carries on as before: auto-play, the keys, the music. The
switch, the same key, the arrows at the end of the line, a tap on the grip or a drag down bring
the decks back.

![Two decks: Deck 1 on air with cue keys 1 and 2, Deck 2 cued in the headphones with a jump set, and a song previewing under the list](images/guide/decks.png)

### Loading and playing

- **Load:** drag a song onto a deck, or right-click it › *Load to Deck N*. Songs dragged in from
  Explorer, Finder or your Linux file manager load too, even from outside your music folders (a song
  a dancer brings on a USB stick).
- **Double-click a song** (in the song list, a playlist, the queue or History) and it goes on the
  deck that plays next, never the one on air:
  - Auto-play off: the deck the room isn't hearing, ready to cue and play; with nothing playing,
    the deck the room will hear when you press play.
  - Auto-play on: the deck waiting to play. The song that was ready there goes back to the top of
    the queue (see *Changing the very next song* under the queue). If that deck is busy (playing
    in the headphones, say), the song goes first in the queue instead.
- **The deck on air is protected:** by default GZJam won't load a song over the one the room hears.
  The deck shows a "not allowed" outline as you drag over it, and the menu says *(on air)*. Change it
  in Settings › Decks › *Load into playing deck*. Once you've crossfaded over, the other deck (OFF
  AIR, still playing quietly) takes the next song straight away, with no need to pause it. In a
  blend, both decks are on air, so both are protected.
- **Play/pause:** the round key. **ON AIR** (red) means the room hears this deck; **OFF AIR** means
  it's playing but the crossfader is on the other side.
- **The red bar along the top** of the deck the room hears fills up as the song plays, so you can
  see at a glance how far in you are. It's full when the time left reaches 0:00 (where the music
  ends, not the file).
- **Eject** empties a deck that isn't playing.
- **🎧 beside Eject** plays the deck's song in the headphones' preview, from the start, without
  touching the deck: to compare the next song with another one, then press Space on a song in the
  list or the queue to switch to it, and 🎧 again to come back. The deck stays where it was, ready
  to play. **Ctrl+Alt+Shift+1 / 2** does the same (Cmd+Option+Shift on a Mac). Not on a deck
  that's playing: use CUE to hear that.
- **One song per side:** with four decks, Decks 1 and 3 share the crossfader's left side and 2 and
  4 the right. GZJam won't start a deck the room would hear while the other deck on its side is on
  air ("Deck 1 is playing. Fade it out first").

### The readout

The big number is the time left, counting down to where the music ends (not the end of the file).
Tap it for time elapsed, then the BPM, then back. In the last 30 seconds of the song the room is
hearing it blinks slowly. When auto-play is about to start this deck, the status line says
*STARTS IN n*.

### The waveform

- **Two decks:** a close-up on top, the whole song underneath. The close-up scrolls past a fixed
  playhead; the box on the whole song shows what the close-up covers. Zoom with the mouse wheel or a
  pinch (2 to 30 seconds across).
- **Four decks:** the whole song; the mouse wheel or a pinch zooms that deck in.
- **Moving around:** off air, click or tap the whole song to go there, or drag the close-up like a
  record. Dragging along the whole song, the music plays on and the playhead follows you; it moves
  when you let go. **On air it's locked**, so a stray touch can't jump the music; tapping it says how to
  unlock it (move the crossfader off that deck). Cue keys and jumps still work on air.
- **The colors:** red is bass, green mids, blue highs. The shaded parts at either end are silence
  GZJam skips.

### Where a song starts and ends

GZJam finds where the music really starts and ends, so a 3-second gap is 3 seconds of real
silence every time. To set it yourself (after applause on a live recording, say), right-click (or
press and hold) the waveform › **Song starts** or **Song ends** › *Here*, *At the playhead* (find
the spot in the headphones first) or *Automatic*. A point you set gets a purple flag. You can also
drag the start and end markers.

**Fade out where you choose:** a song whose outro goes on too long, or repeats until it wears
thin, can fade rather than stop: **Song ends** › *Start fade-out here* (or *at the playhead*). From
there the song plays on, fading out over the fade-out length in Settings › Decks, and it's over
when the fade is: auto-play's gap comes after it. The waveform shows the fade as a slope after
the end flag, and the time left counts to the end of the fade. Dragging the end keeps its fade;
*Here*, *At the playhead* or *Automatic* make it stop there again.

### Cue keys

Mark up to four spots in a song to jump to at the moment you choose (wait for the end of a phrase,
then go to the outro): right-click the waveform › **Cue** › *Cue 1 here* or *at the playhead*. A
numbered key appears on the close-up; tap it to go there at once, on air or not. *Remove cue N* in
the same menu. With four decks, they're in the deck's ⋯ menu (*Go to cue N*). Cues can be dragged.

### Jumps

A jump leaves at the end of one phrase and lands at another, seamlessly: forward skips a part
(a long song's third chorus), backward plays one again (stretching a tune to fit a dance). Up to two
per song.

1. Right-click the waveform where it should leave › **Jump** › *Jump from here* (or *from the
   playhead*).
2. Right-click where it should land › *Land the jump here*.

The **JUMP** key over the waveform lights green when the song will jump. Each jump happens once;
tap JUMP to arm it again, or to cancel it for this play. The time left counts armed jumps.

### Tempo

The pitch fader changes the tempo up to ±8% without changing the key. Drag it (pressing beside the
cap never jumps the tempo), double-tap for 0, or use the mouse wheel or arrow keys for 0.1%. The BPM
under it is the song's BPM as the room hears it.

### BPM

GZJam detects every song's BPM (or uses the tag's). If it's wrong, right-click the BPM on a deck,
or songs in the list › **BPM**:

- **Detect in a range:** *Slow (60-110)*, *Medium (100-160)*, *Up-tempo (140-220)*, *Fast
  (200-320)*. GZJam listens again for the strongest tempo in that range, which fixes half- and
  double-time mistakes. Select a whole album to set them all at once.
- **Type the BPM…** if you know it.
- **Tap tempo…** (on a deck): tap along with the song on the TAP pad, then SET.
- **Automatic** goes back to what the tag or detection says.

### Hearts, energy and labels

The heart and energy bars beside the artist mark the song while it plays: tap to cycle. Labels
show as small chips. See [the library](#the-library) for what they're for.

### EQ, gain and evening out

![Four decks, with Deck 3's EQ panel open](images/guide/eq-four-decks.png)

The **EQ** chip opens a panel for fixing a recording, set once per song and remembered whenever it's
loaded: **low**, **mid** (◀ ▶ moves its frequency) and **high**, from -24 to +6 dB; **GAIN** on top of
loudness matching (the line under the faders says what matching does to the song: *Loud
recording: turned down 3 dB*); and **EVEN**, which brings quiet passages up and loud ones down for an old,
uneven transfer. *Less hiss* turns the treble down 6 dB to start with; *Flat* resets it all. The chip
lights when a song has EQ. The room and the headphones hear it alike.

GZJam finds the uneven songs for you. As it analyzes a song, it measures how far its quiet
passages drop below its loud ones (a quiet piano chorus before the band comes in, say). For one far
more uneven than most, about one song in thirty, the EQ panel says *Uneven recording: EVEN 50
suggested*: **Use it** sets EVEN to that, to hear and adjust. It's only a suggestion: nothing
changes until you choose it, and a song whose EVEN you've set keeps yours. Breaks and stop-time are
silence, so they never make a song look uneven, and EVEN leaves them silent.

It's for the recording, not the room: a song's EQ goes with it to every venue. A muddy or boomy
room is fixed with the **room EQ** (under *The mixer*) or on the venue's mixer, so the songs still
sound right in the next one.

### Fade out

**FADE OUT** fades the deck out over 5 seconds (Settings › Decks › *Fade-out length*). It counts as
the song ending: auto-play waits the gap and starts the next one.

### Pausing or fading out a deck the room hears

So a stray touch or click can't stop the dance, the deck the room hears takes **two taps** to pause
or fade out: the first tap on the play key says *Tap again to pause*, and the first on FADE OUT
says *Tap again to fade out*; the key turns red for a few seconds, waiting for the second. Pressing
and holding the play key pauses too. A deck the room can't hear pauses and fades on one tap. To
pause and fade the live deck on one tap as well, choose **Tap** in Settings › Decks › *Pause live deck*.

### From the taskbar or the Dock

With another program in front (an email, a playlist on the web), the song the room hears can
still be paused or faded without switching to GZJam:

- **Windows:** point at GZJam's button on the taskbar. Under its preview are three buttons:
  **play/pause**, **fade out** and **auto-play**.
- **Mac:** right-click (or Control-click) GZJam's icon in the Dock: the same three are in its menu.

They act on the deck the room hears (or, with nothing playing, the one ready on the crossfader's
side), as its own keys do. With two taps to pause on air, the taskbar's buttons take two clicks
too, and the button's tip says *Click again to pause*. The Dock menu takes one: opening it is
already the first click, and a stray click on the icon only opens it. With auto-play on, fade out is the next
song: the song fades, the gap, and the next one starts. There's no stop button: pause and fade
out are GZJam's stop. Linux desktops have no such place, so there's nothing there.

---

## The mixer

- **The meter** shows what the speakers play: one column in mono, two in stereo.
- **LIMIT** lights when the speakers are too loud and the limiter is holding them down. Turn a deck
  or the main volume down. Nothing GZJam plays can distort.
- **MAIN** and **PHONES** are the speakers' and headphones' volumes. From the keyboard: **Ctrl+↑/↓**
  (Cmd on Mac) turns MAIN up or down a little, and with **Shift**, PHONES.
- **MIC,** once a microphone is chosen in Settings: on, the room hears you and the music dips. The fader beside it
  is its level. See [A microphone or line input](#a-microphone-or-line-input).
- **PHONES MIX:** what the headphones hear. At **CUE** (the left), the decks you've cued and the
  preview; at **MAIN** (the right), what the room hears; in the middle, both.
- **The crossfader** fades the room between the decks: left is Deck 1 (and 3), right is Deck 2 (and
  4). Tap **1** or **2** to glide all the way over. It only decides what the room hears: the
  headphones are set per deck with **CUE**.
- **Each deck's own meter** (the slim column beside it) shows its level before the crossfader, so a
  deck the room can't hear shows its level too.
- **The room EQ key** (a graphic EQ, between **1** and **2** under the crossfader): the venue
  you're at, and its EQ on the speakers (below). Its light is on while the speakers get one, and
  the **MAIN** chip at the top then says which venue's (*MAIN Speakers · ROOM EQ Hot Jam*).

### Room EQ for each venue

Every room sounds different. A hall with a hard floor booms; a low room with bare walls turns
everything muddy; a packed room swallows the warmth. The room EQ fixes the room, for the speakers
only, and remembers it for each venue, so next time you just choose where you are.

1. Press the **room EQ key** (the graphic EQ between **1** and **2**; beside compact decks, at the
   end of PHONES): a panel rolls down under the decks. Press it again (or **✕**) to put it away;
   the EQ stays on.
2. **New venue…**, and give it a name (*DC*, *The Grand Hall*). It starts flat.
3. With music playing, set it while you listen in the room. It's heard at once, mid-song.

Two ways to set it, one EQ:

- **Simple:** **low**, **mid** (◀ ▶ moves its frequency) and **high**, as on a song. The starting
  points are here: **Boomy 1** and **2** take the bass and low mids down, for a hall that booms or
  a muddy room (the mid at 250 Hz, where the mud builds up); **Padded 1** and **2** add a little
  warmth and air, for a damped room full of people; **Neutral** is flat.
- **Advanced:** a 10-band graphic EQ, one fader per octave from 31 Hz to 16 kHz, as on a venue's
  rack. It starts shaped like the three bands, so switching changes nothing you hear.

The curve beside the faders shows what the room gets, in either view. Cuts go to -12 dB and boosts
to +6: a boost lights LIMIT sooner, and taking away what's too much usually works better than
adding. Once you've changed the bands in Advanced, Simple says *Set in Advanced*; **Switch to 3
bands** goes back to the 3-band settings you had before.

Choose another venue in the list and its EQ is heard straight away; **No venue** is flat. GZJam
opens with the venue you had and says which at startup; while its EQ is on, the key's light is on
and the MAIN chip shows its name, so last week's room never follows you into a new one unnoticed.
The room EQ is never in your headphones or the booth: cueing still sounds like the song.

A venue also has its own **MONO** and **LEVEL** (the matched level), on the row under the curve,
so everything about a venue's sound is in one place. Each starts at *As in Settings*, which
follows the default in Settings › Sound and says what it is; choose a value for this venue instead:
a lower level where the mixer clips easily, stereo where one pair of speakers stands close
together. Settings › Sound holds the defaults, for **No venue** and every venue left *As in
Settings*; when the venue loaded has its own, Settings says so above them. Volume and outputs
aren't part of a venue, so choosing one never makes the room louder or moves the music to other
speakers.

---

## The library

The song list shows your music; the folder tree shows it as it is on disk.

To tidy many songs at once (tags and covers for whole albums, filing files into folders,
duplicates, CDs), use [GZCrate](#gzcrate), GZJam's companion app.

### Sources

The top of the library column lists where songs come from, each kept apart from the others:

- **My music:** your music folders, and every song you add to them from a server.
- **Servers** (once you've added one): each of your music servers, with its folders and playlists
  under it. Songs downloaded for the nights are the server's: they show under it, never in My
  music. See *Your own music server*.
- **Files:** the computer's own places (Desktop, Downloads, Music) and drives, and any USB stick
  as soon as it's plugged in, as plain folders. See *Files and USB sticks*.

Click a source to see all of it; the folder tree below shows its folders, and a search covers it
alone. The queue, History and playlists mix sources (a set is a set), so each of their songs has
its source's small icon by its title: a record for My music, a cloud for a server, a folder for the
computer's files, a stick for a USB stick. Point at it to see which. Under a search, a line says what the other source has, a click away: *Also: 4 on synology ·
Show* under a search of My music, *Also: 12 in My music · Show* under one of the servers.

### Files and USB sticks

For a one-off song (a request, a first dance, a dancer's edit on a stick) without leaving GZJam or
dragging it in. Click **Files**: *This computer* has your Desktop, Downloads and Music folders (and,
on Windows, your drives), and a USB stick shows under it as soon as it's plugged in, gone when it's
pulled out. Open a folder to see its songs (only music files show); the search box filters them by
name, as Files is never searched as a whole (a computer is too big to read at the moment you need a
song).

**Added** says when each song arrived on the drive: copied, downloaded or unzipped there (not when
the file was last changed, which a copy keeps from wherever it came from). Click it to put the
newest first, again for oldest first: for a folder you drop new music into and work through later.

A song there plays as one of your own: preview it, load it, queue it, or give it a heart. Its BPM
and waveform come from analyzing it when it's loaded. **A song from a USB stick is read into GZJam
when it's loaded or queued** (or added to a playlist), so pulling the stick out never stops the
room; it's the song you see in Files from then on, with what you gave it.

**Add to my music** (right-click songs, or a folder or stick in the tree) copies them into your
music. Usually that's under *Added* and the folder they came from (*Music › Added › Gig Nov 14*), so
a stick's requests stay together, but you choose: see *Choosing the folder*, below. The originals
stay where they are; the copies are yours, with their hearts and cues, and show in My music. A stick is never added as a music folder: it comes and goes.

**Move them, out of where they are now** (in the same dialog) moves the songs instead of copying
them: handy for a folder you drop new music into, which is then left with what you didn't keep.
GZJam remembers your choice. A song on a deck or in the queue stays there, and keeps playing.
Songs on a USB stick are always copied: GZJam never changes a stick.
Songs that are in My music already (a folder of your music, seen in Files) say *Already in My
music* there instead.

**Delete…** (right-click, or the Delete key) removes songs in Files that didn't make the cut. It
asks first, and they go to the Recycle Bin (the Trash on a Mac or Linux), so they can be put back
from there; on a drive that has none, it says they'd be deleted for good. A song on a deck, in the
queue or in a playlist is never deleted, and nothing in My music or on a USB stick can be.

### Organize music

For copying and moving songs around, without leaving GZJam: **Organize** at the top of the library
column, or right-click a folder › *Organize music…*. It takes the place of the library, song list
and queue, with the decks still above it and playing, and **Done** (or Esc) brings them back. Each
side opens where it was last time.

Each side shows My music or Files (the computer's places and drives, and USB sticks), as one list
with the folders on top. Double-click a folder to go in, and click the path above the list to go back
(or Backspace); *Find in this folder* narrows a long one. Select songs as you do in the song list,
and **drag them across**: they go to the folder the other side is in, or onto any folder you drop
them on. A plain drag moves, and holding Ctrl copies. Or use **Move** and **Copy** between the sides,
whose arrows show the way the songs will go and whose small print says what happens to them. Press
Space or the headphones to hear a song first, with the same player as under the song list. Songs
that just arrived are lit.

GZJam does what your file manager would, and the library shows where the files ended up:

- Into My music, the songs join it. Out of it, moved, they leave it. Between two folders outside My
  music, the library isn't affected.
- **A move never loses what you gave a song.** Hearts, cues, labels, BPM, EQ and plays go with it,
  its playlists and its place in the queue follow it, and **Undo** puts it back. Moved out of My
  music, they also stay at the old place, so a file put back in your file manager finds them.
- **Covers and lyrics go along.** Lyrics, a cue sheet or a picture with a song's name go with that song.
  The album's cover (`cover`, `folder` or `front`, as a picture) goes with the last song out of its
  folder, and the folder is removed if nothing's left in it. Undo brings both back. A file GZJam doesn't
  recognize stays, with its folder, and a cover stays where it is if the new folder has other albums'
  songs, since it would show on those too. A music folder or a drive is never removed.
- A copy has what the original has, and copying every song in a folder brings its cover. A song never
  replaces another: it gets a number instead.
- A song on a deck can be copied, and moved once it's off the deck. The servers' downloads can be
  copied from, but they're GZJam's to look after, so they can't be moved or sent to.

Other apps that know your files (MediaMonkey, iTunes, foobar2000) lose track of files moved here,
as they do with any move, and GZJam says so the first time.

### From the queue to a folder

Open the folder in My music, and drag songs from the queue onto the song list: they go to the folder
it's showing. Or drag them onto a folder in the tree, or onto *My music* at the top of the library
column (handy when a server or Files is showing). Or right-click them › *Move to a folder in My
music…* (*Add to my music…* for a server's song or one from a USB stick). Nothing moves yet: a window
says what will happen and lets you change the folder, and one more press does it.

- A song in My music moves there, and one elsewhere on the computer moves there and joins My music.
- A song from a USB stick is copied, and the stick keeps its song. A server's song is copied too,
  downloaded first if it isn't here yet, and the server's song isn't touched.
- Its hearts, cues, labels and playlists go with it, and its place in the queue follows. A move has
  an **Undo**. A song on a deck stays where it is until it's off the deck.
- Covers and lyrics go along with a moved song, as in *Organize music*, and a folder left empty is removed.

### Choosing the folder

*Add to my music…* asks where the songs go, from a server, Files or a USB stick, showing My music's
folders. It opens on the last folder you chose, or on the usual place if you haven't chosen one, so
*Add* on its own puts them where they usually go (*Back to the usual place* returns to it). Pick a
folder and the songs go straight into it; tick *Keep their folders inside it* to bring the folders
they're in as well. *+ New folder* makes one inside the folder selected.

### Folders and search

![A search for songs near 180 BPM that aren't broken-hearted, in one folder](images/guide/search.png)

- **Choosing a folder** narrows the list (and searches) to everything beneath it. Click it again to
  close it; the chip above the list shows the scope, and its ✕ goes back to all of the source.
- **Search** as you type, across titles, artists, albums, comments, Grouping, the other tags in
  your songs, folder names and file names (`balboa` finds songs in a *Balboa* folder). The best matches come first: songs whose
  title or artist has your words, then songs that have them somewhere else, and last, songs that
  only mention them in a comment. Put words in quotes to find them together: `"duke ellington"`.
  If a typo finds nothing, the empty list offers the search corrected (*Did you mean duke
  ellington?*), with how many songs it finds; tap it to search that.
  Ctrl+F (Cmd+F on a Mac) jumps to the search box; Escape clears it.
- **Filters** you can type:

  | Type | For |
  |---|---|
  | `bpm:140`, `bpm:130-150`, `bpm:>200` | a BPM, or a range |
  | `~bpm:140` | songs that can be pitched to 140 (within 8%; `~bpm:140/5` for 5%) |
  | `artist:basie`, `title:`, `album:`, `genre:`, `comment:`, `grouping:`, `folder:`, `file:` | one field (`artist:"count basie"` for words together; `file:` is the file name) |
  | `composer:ellington`, `dance:waltz` | any other tag in your songs, by its name: its letters and digits (`bandleader:` for a *Band leader* tag) |
  | `year:1938`, `year:1935-1940`, `year:<1950` | the year |
  | `rating:yes`, `rating:no`, `rating:none` | hearts |
  | `energy:high`, `energy:2-3` | energy |
  | `label:lindy`, `label:none` | labels |
  | `played:7`, `played:never`, `-played:7` | played in the last 7 days, never, or not this week |
  | `played-here:30`, `played-here:never`, `-played-here:30` | the same, at the venue chosen in the room EQ: what its regulars have heard |
  | `-live` | leave out a word or a filter |
  | `label:balboa OR label:charleston` | either one, words or filters (`OR` in capitals; `jump label:balboa OR label:charleston` is *jump*, and either label) |

- **Suggestions as you type:** start a filter's name (`ar`) and the box offers `artist:`; after
  one, it lists what's in your library: your labels after `label:`, the artists after `artist:`
  (with how many songs each), the genres after `genre:`, a tag's values after its name
  (`dance:`), the choices after `energy:`, `rating:` and `played:`. Tap one, or press ↓ and Enter. Escape closes the list; just keep typing to ignore it.
- **The BPM button** beside the search box fills in a BPM filter by tap: *Near Deck 1* (the deck's
  tempo as the room hears it), a tempo range, or *Any BPM*. **The Label button** does the same for
  labels, and **the Filter button** for energy, hearts, when the room heard a song, and the
  decade. Its *Search only in* puts the words you've typed into one field (`basie` becomes
  `artist:basie`), or back to everywhere. Each button writes its filter into the search box, so the
  box always shows the whole search, and lights up while one of its filters is there.
- **The ? in the empty search box** shows how to search, with the filters; tap one to try it.
- **Columns:** Title, Artist and Time (each song's length) always show. Right-click a column
  header to show or hide ♥, Album, Genre, Grouping, Comment, Year, BPM, Energy, Played and Art, and, under *Tags in your songs*, any other tag your songs have
  (Composer, Mood, a Dance tag of your own: the ones most songs have first, the rest under *More
  tags*). Click a header to sort, again to reverse it, and a third time for the list's own
  order. My music keeps its sort as you search and pick folders, and so do Servers and Files, each
  their own. **Each playlist keeps its own sort**: it opens in its own order, your planned set,
  until you sort it, and sorting it leaves the library and other playlists as they were. GZJam
  remembers them all for next time. A sorted playlist can't be reordered by dragging: click the
  header until its arrow goes. Long text is cut off with "…"; point at it (or hold a finger on
  it) for the whole text.
- **Column widths:** drag the line after a column's name to make it wider or narrower. GZJam
  remembers each column's width for next time, in My music, playlists, Servers and Files alike,
  tag columns too. Right-click a header › *Widths as they came* puts them all back.

### Marking songs

- **♥ (rating):** tap to cycle: a heart (I'd play this for a dance), a broken heart (I wouldn't),
  or nothing.
- **Energy:** low, medium or high (the three bars).
- **Labels** cut across your folders: "Lindy", "Balboa", "Female vocals", "Requests". Right-click
  songs › **Labels** › tick a label, or *New label…*. *Rename a label* is there too.
- **Played** shows when the room last heard a song ("3 days", "2 wk"). Songs played tonight have
  a green check before the title, everywhere. A grayed-out song with a ring and "!" is one whose
  file is missing (hover it to see where GZJam last saw it).

Select several songs to mark them all at once from the menu. None of this is written into your
music files.

### Versions of the same song

A live and a studio take, or the same recording on two compilations, are one row in My music,
with a **3 versions** chip by the title. Tap the chip (or press →) to see the others under it, and
again (or ←) to fold them away. GZJam groups songs with the same title and artist, give or take
spelling, a leading *The*, notes like *(Live)* or *[Remastered]*, and *and His Orchestra*. The
same song by another band is a cover, and its own song. A playlist shows every song in it.

The version on the row is the one you've played most, then a hearted one. It's the one that loads,
queues and drags from the row. A song with versions on a deck, until the room hears it, or in the
queue, has the chip too: it lists them with album, year, length, BPM, plays and heart, and the
one you pick takes its place.

Right-click a song › **Versions** for the say over it (each can be undone from the notice):

- **Play this version first:** this one on the row, whatever you've played most.
- **Not a version of this song:** its own song, whatever its title says.
- **Versions of one song:** for songs GZJam didn't match (a misspelled title, the band credited
  another way). Select them all, then this. Each brings its versions along.

Fix a song's title or artist so it matches, and it joins its song's row at once.

### Previewing

Tap the 🎧 icon on any row (or press Space) to hear the song in the headphones without loading it.
The preview bar under the song list has its own position bar and STOP. Tap or drag along it:
the song plays on while your finger is down, and moves there when you let go.

The bar keeps the song while you look elsewhere: open another folder or search, and when you
decide it's the one, **QUEUE** on the bar adds it to the end of the queue. Or drag it by its title
onto the queue (at any place), a deck or a playlist, or right-click the bar (or tap **⋯**) for
*Play next*, *Load to Deck*, *Add to playlist*, *Song info* and *Show in folder tree* (to go back
to where it is). It keeps playing in the headphones all the while.

### Songs opened from your file manager

GZJam can be the player for your song files, so a song double-clicked in Explorer, Finder or your
Linux file manager plays in GZJam:

- **With nothing playing to the room,** it plays on a deck: the one a double-click in the library
  would pick (with auto-play on, the deck that plays next). GZJam opens first if it isn't open.
- **With a song on air,** it plays in your headphones only, and the room hears no change. Your
  window stays where it is, with a note saying what's playing. Opening it again starts it again.
- **Songs outside your music folders** play as they are, without joining your library.
- **Several songs at once:** the first plays, and GZJam says the rest were left.

To make GZJam the player for a kind of song file:

- **Windows:** right-click a song › *Open with* › *Choose another app* › **GZJam**, with *Always*
  ticked. Or Settings › Apps › Default apps. GZJam's installer adds it to *Open with* for every
  kind of song it plays, but never takes over the default: Windows leaves that to you.
- **Mac:** select a song in Finder › File › Get Info › *Open with* › **GZJam** › *Change All…*.
- **Linux:** right-click a song › *Open With* (or Properties › *Open With*) › **GZJam**, and set it
  as the default.

Only one GZJam opens at a time on your library: opening GZJam again while it's open brings it to
the front.

### Playlists

Plan a set before the night. Click **Playlists** in the library's sources: your playlists take the
whole column, and with none open the song list is My music, to search and drag songs from.
**+ New** makes a playlist; drag songs onto its name, or right-click songs › **Add to playlist**
(from anywhere). Dragging songs from a folder? Hold them over **Playlists** in the sources for a
moment: it opens, the folder's songs staying in view, and you drop them onto a playlist. Songs and folders dragged from your file manager
go onto a playlist too, **even from outside your music folders**: they
join the playlist, not your library, so your collection stays as you've curated it. A song whose
file has been moved or deleted stays in the playlist, grayed out as missing, and is left out when
the playlist goes into the queue. Open it to see it in order: drag to reorder,
Delete to take a song out (the file isn't touched). **Add to queue** puts the whole playlist in the
queue; right-click a song › *Add to queue from here* puts the rest. For a random order, a
playlist's right-click menu (or the ⋯ beside *Add to queue*) has **Add to queue shuffled**. The queue's menu has *Save queue
as playlist…*, and History's ⋯ has *Save as playlist…*.

**Play** (beside *Add to queue*, or a playlist's right-click menu) plays the playlist, for a class
or a practice night: it takes the queue's place and auto-play turns on. A song playing finishes
first, then the playlist follows; the song that was ready next makes way for it. **Undo** in the top
bar puts back the queue and that song. **Play shuffled** (in the same menus) plays it in a random
order. Playing a playlist turns off *Repeat › This song*; *Repeat › The queue* stays on, so the
playlist goes round.

**Smart playlists** are searches kept by name, and they update themselves. Search or filter My music
until the list is what you want, then choose Filter › **Save as smart playlist…** (or Playlists ›
**+ New › Smart playlist…**) and name it. For songs with a heart, from 120 to 140 BPM, that you haven't
played in 90 days, search for `rating:yes bpm:120-140 -played:90`. A smart playlist is listed among your
playlists with a magnifier, and opens, plays and goes into the queue as they do, with the songs that match
right then: play one and it drops out of a *not played* search the next time you open it.

- **Where it looks:** in all of My music, or only in the folder you had open when you saved it. One saved
  from iTunes looks in iTunes.
- **Its order:** sort its list by a column (BPM, say) and it stays that way, and is played, queued and
  exported in that order. Unsorted, it's in the order a search is. *Play shuffled* mixes it up.
- **To change it:** the ⋯ in its bar, or its right-click menu › *Change its search…*. Searching while it's
  open narrows it, and can be saved as another one.
- Its songs come from the search, so you can't add, remove or reorder them by hand. For a set list, open
  it, select the songs you want and right-click › *Add to playlist*.

A label you rename is renamed in its search too. An older GZJam shows smart playlists as empty ones, and
leaves their searches as they are.

**Folders of playlists:** **+ New › Folder…** makes one, for setlists, practice lists or other
DJs' lists. Right-click a folder for *New playlist here*, *New folder here*, *Rename* and *Delete*;
folders go inside folders as deep as you like. Click a folder (or its arrow) to open or close it;
GZJam remembers which are open, and each folder says how many playlists it holds. To move a
playlist or folder, drag it onto a folder, or onto the PLAYLISTS header to put it back at the top;
by touch, right-click (or hold) › **Move to**. Two playlists can have the same name in different
folders. **+ New › Playlist…**, *Save queue as playlist* and the like put the new playlist in the
folder you last clicked, or the open playlist's. *Add to playlist* shows each folder as a submenu.
Deleting a folder asks first, says how many playlists are in it, and deletes them with it; their
songs stay in your library. An older GZJam still opens your library, showing the playlists in one
list.

Opening a playlist from anywhere (making one, say) shows the Playlists source; clicking a folder,
or another source, shows its folders again. GZJam remembers which source you left open.

### Renamed and moved songs

Rename or move songs in your file manager whenever you like: a song keeps its hearts, labels, cues,
playlists and plays, even moved to another of your music folders, and a song in the queue or on a
deck follows it. Right-click a folder › *Read all tags again* if you've edited tags with a program
that keeps the file's date.

### Importing from Mixxx

Settings › Import › **Mixxx** brings over ratings (4-5 stars as ♥, 1-2 as a broken
heart), crates as labels, playlists, History, locked BPMs and hot cues 1 to 4. It shows what would
come over first, only fills gaps (your GZJam marks stay), and never changes Mixxx.

### Your iTunes library

If you keep your music in iTunes (Windows) or the Music app (Mac), keep organizing it there and
play it in GZJam: turn on Settings › Library › **iTunes library**. It isn't a one-time
import. GZJam reads it again each time it starts and each time you change something in iTunes,
and never changes iTunes or Music.

- **It's a source of its own** in the library, under My music: **iTunes** (on a Mac too, for
  the Music app's library). Choose it for all its songs, wherever they are, and search them as
  you would My music. Under it in the tree are its playlists, in their folders as in iTunes, and
  its own *Media* folder.
  That folder isn't in My music, as the servers' downloads aren't; songs of yours that iTunes also
  has stay in My music and show under iTunes too.
- **Its playlists** are also in the Playlists panel, in a folder called *iTunes*, with smart
  playlists as the songs they hold now. Open, queue and play them like any other. They follow
  iTunes: rename one there, or add a song, and it changes here too.
  A change you make to one in GZJam lasts only until the next change in iTunes, so make it there,
  or copy the playlist into one of your own.
- **Stars become hearts:** 4 or 5 stars a ♥, 1 or 2 a broken heart, 3 nothing (stars iTunes
  worked out from the album's rating don't count). Change the stars in iTunes and the heart
  follows. A heart you set or take off in GZJam stays as you set it. On a Mac, that's Music's
  *Rating* (View › Show View Options › Rating), not the star of *Favorite*: Apple doesn't share
  Favorites with other programs.
- **Plays:** iTunes' play count and last played date are added to GZJam's own in the *Played*
  column and in `played:` searches. They aren't added to History, and a song you played in iTunes
  today isn't marked as played tonight.
- **A BPM typed into iTunes** becomes the song's BPM, unless you've set one in GZJam.
- **Its names for songs with no tags:** a file with no title, artist, album, genre or year of
  its own (WAV files usually have none) shows the ones iTunes keeps, and is found by them, rather
  than a guess from its file name in italics. A file's own tags always win.
- **Grouping and Comments** are usually in the song files already, and GZJam reads them there. A file
  without them shows the ones iTunes keeps, and they follow what you change in iTunes. Show the
  *Grouping* and *Comment* columns (right-click a column's header), and search them
  (`grouping:balboa`).
- **A tag you edit in GZJam stays yours,** even one you empty: iTunes' doesn't come back over it. To
  have iTunes' again, use *Use the files' tags* in Song info.

Where GZJam reads it from:

- **Music on a Mac:** the Music app's library itself, as other DJ programs do. The first time,
  the Mac asks whether GZJam may see your media library: say OK. If you said no, allow it in
  System Settings › Privacy & Security › *Media & Apple Music*, then turn the setting off and on.
- **iTunes on Windows:** the file iTunes shares, `iTunes Library.xml` in Music › iTunes. iTunes
  only writes it with Edit › Preferences › Advanced › *Share iTunes Library XML with other
  applications* turned on. If GZJam doesn't find it, it asks for the file.

Its own *Media* folder (*iTunes Media* on Windows, *Music › Media* on a Mac) comes in by itself.
Songs it has anywhere else must be in your music folders to play: Settings says how many aren't,
and **ADD THEM** adds their folders to My music. Apple Music streams and songs only in iCloud can't be played: download them in iTunes
first. Copy-protected purchases from before 2009 (`.m4p`) can't be played outside iTunes.

Turn it off and its source, playlists and plays go, and its Media folder joins My music. The
hearts and BPMs it gave stay, as your own.
**FILE…** picks a library file instead: another `iTunes Library.xml`, or one exported from Music
(File › Library › *Export Library…*), which is read again each time you export it over the same
file.

### Importing from other players

- **Playlists:** Settings › Import › **Playlists**. Save your playlists as `.m3u`
  or `.m3u8` files from MediaMonkey, foobar2000, iTunes / Music (*File › Library › Export
  Playlist*, as M3U or as text), VirtualDJ or most other players, then pick them (several at
  once is fine). Each becomes a playlist of the same name, in order. GZJam says first how many
  songs it found, and where the ones it didn't are (add that folder with **+ Folder**, then import
  again). A playlist GZJam already has by that name is left alone, so importing again adds
  nothing twice. **FOLDER…** imports a whole folder of `.m3u` and `.m3u8` files instead, and
  keeps its folders as folders of playlists (a folder GZJam has of that name gets them).
  **Playlists from another computer** work too, even old ones where the music was on another
  drive (`D:\Music\Swing` then, `C:\Music\Swing` now): GZJam finds each song by its file name
  and the folder it's in, and says where it found them before importing. There's nothing to edit
  in the playlist files.
- **Ratings saved in the song files:** Settings › Import › **Ratings from files**.
  MediaMonkey, foobar2000 (when it's set to write ratings to the files), Windows Media Player and
  others can keep a star rating inside each song file. GZJam reads them for your unrated songs
  and shows what it found: 4-5 stars become ♥, 1-2 stars a broken heart, 3 stay unrated. Songs
  you've rated in GZJam keep their rating. In a big library reading takes a few minutes. iTunes /
  Music keeps its ratings in its own library rather than the files: see
  [Your iTunes library](#your-itunes-library).
  WMA files' ratings are read too.
- **Grouping and Comments,** as iTunes, Music and many other players keep them, are usually in the song
  files themselves, so GZJam reads them without any import: show the *Grouping* and *Comment*
  columns, and search them (`grouping:balboa`). Handy if you sort your music by dance, feel or era
  in those fields. (iTunes ratings and play counts aren't in the files: see
  [Your iTunes library](#your-itunes-library).)
- **Any other tag** in your song files is read the same way: the composer, the conductor, a mood,
  the key, the dance or band leader in a tag of your own (foobar2000's and Mp3tag's custom fields,
  MediaMonkey's, iTunes'), whichever kind of file it's in. Show it as a column and search it
  (`dance:waltz`). Tags only other programs use (MusicBrainz IDs, ReplayGain, the encoder) and long
  ones like lyrics are left out.
- **Song info:** right-click a song › *Song info…* (in the song list, the queue or History), or
  select it and press **Ctrl+I** (Cmd+I on a Mac), for everything about it in one window: its tags,
  every other tag in the file, the file itself (where it is, MP3 or FLAC, the bitrate, the sample
  rate, the length, the size) and what GZJam knows about it (its BPM and where that came from,
  rating, energy, labels, how often and when it was played, cues, EQ, loudness, the playlists
  it's in). Tick *Show all tags* to see the ones only other programs use as well (MusicBrainz IDs,
  ReplayGain, sort names, the encoder); GZJam remembers. The window isn't in the way of the decks:
  click back to GZJam while it's open. Escape closes it. Any text in it can be selected and copied.
- **Edit tags** right there: type over the title, the artist, the genre, the BPM or any other tag,
  and press *Save* (or Enter). Empty a field to take that tag off. *Add a tag* gives the songs one
  they haven't got, like a Dance tag of your own. The rating, energy and labels change there too.
  *Cancel* puts the fields back; after saving, *Undo* puts the songs back as they were (the notice
  in GZJam's top bar has one too).
- **Several songs at once:** select them (a search, then Ctrl+A, finds every song by an artist
  spelled one way) and open their info. A field they all share shows its value; one where they
  differ says *(several)* and is left as each song has it, unless you type over it. To take such a
  tag off all of them, click its ✕. GZJam says how many songs before it changes them.
- **Tags from file names:** a song with no title or artist tag shows what its file name says,
  in italics (`1924 Ma Rainey - Lucky Rock Blues.mp3` reads as *Lucky Rock Blues* by *Ma Rainey*),
  in the song list, the queue, the decks, History and set lists. To make it stick, select the
  songs, open their info, and click **Fill tags from file name…**: GZJam guesses how the names
  are laid out (`{year} {artist} - {title}`, `{artist} - {track} - {title}`…), shows what each
  name gives, and fills the empty tags (untick *Only tags that are empty* to fill over the others
  too), each song its own. Change the pattern if the guess is wrong: `{artist}`, `{title}`,
  `{year}`, `{track}` and `{album}` where they are, `{skip}` for a part to leave out. Undo puts
  them back.
- **Kept in GZJam, or written into the files:** at first, your edits are kept in GZJam's library
  only. GZJam shows and searches them, a backup keeps them, and they last even if the file's tags
  change later. A dot beside a tag's name marks one of these edits; *Use the files' tags* forgets
  them. Turn on **Write tags to files** (Settings › Library, or the box in the
  window) to write them into the files as well, so MediaMonkey, foobar2000, iTunes and other
  players see them. Only the tags are written, never the audio. A song on a deck or in the preview
  has its file written once it's off both. A file that can't be written (read-only, or on a drive
  that can't be written to) keeps the edit in GZJam's library instead, and the window says so.
  *Write into the files* writes the edits marked with a dot, for one song or all the ones selected.

Unless you turn on writing tag edits, the files are only read, never changed.

---

## GZCrate

GZCrate is GZJam's companion app, the workshop for your collection. GZJam is for getting ready and playing;
GZCrate is for the work that touches many songs at once: tags and covers for whole albums, filing and renaming
files, finding duplicates, ripping CDs, recording records and tapes, and trimming or cleaning up songs. Keeping
that out of GZJam keeps GZJam simple on the night. GZCrate comes with GZJam 2.0 (in beta).

### Opening GZCrate

- **Windows:** in the installer, tick *GZCrate*. It then has its own shortcut in the Start menu.
- **Mac:** GZCrate.app is in the disk image beside GZJam.app. Drag it to Applications too.
- **Linux:** it comes with GZJam, and is in your apps as GZCrate.

It works on GZJam's own library, so hearts, cues, labels, playlists and plays are the same in both apps. If GZJam
is new on this computer, or just updated, open GZJam once before GZCrate.

### While GZJam is open

GZCrate looks after the music GZJam might be playing:

- **Close GZJam first** for anything that changes songs in its library: saving tags into their files, hearts,
  cues and playlists, moving, renaming and deleting, ripping, saving a recording, trimming and cleaning up. GZCrate says
  so when GZJam is open.
- **You can still look,** search and get changes ready. *Save* writes the songs GZJam doesn't have, such as new
  downloads in *Files*, and the rest wait, marked *Waits*, until you close GZJam and save again.
- **It plays nothing while GZJam is open,** so the sound is GZJam's alone. With GZJam closed, GZCrate plays
  through the outputs you chose in GZJam, and stops the moment GZJam opens.
- Before it first changes anything each day, GZCrate makes a copy of the library, as GZJam does
  (see [Backing up your library](#backing-up-your-library)).

### Finding and tagging

#### Finding songs to tidy

GZCrate's left side has two keys. **Library** is GZJam's library, and **Files** is any folder on your computer
(below). In Library:

- **Songs** lists every song. The search box works as GZJam's does, with the same words (`artist:basie`,
  `bpm:120-140`, `-played:90`) and suggestions as you type. Ctrl+F goes to it, and a click on a column sorts.
- **Albums** lists your albums, one for each folder, with what's wrong in their tags. *Only to fix* shows just
  those. An album by many artists says *Collection* in gray: that's nothing to fix.
- **Playlists** are the ones you made in GZJam, smart ones too, each in its own order. Songs go in and out of them
  here too (below), all but the smart ones, which fill themselves.

Select the songs, then change their tags or use a tool. In *Songs* and playlists nothing is selected until you
choose (Ctrl+A selects all). A change belongs to the song: search for something else, or open its album,
and it's still there, waiting for **Save**. One Save does them all, and one **Undo** puts them back. After a
save the list stays as it was, even if a song's new tags don't fit the search any more.

With several songs selected, a tag they don't share says *< keep >*: each song keeps its own. Type over it to give them
all the same, or press the **▾** in the box (**Alt+↓** from the keyboard) for a list of what the songs have, and how many have each.
Choose one and every selected song gets it: the right year for the one song that has it wrong, say. Until you save, the list still has
them all, so you can choose another, or *< keep >* to put each song's own back.

**Save** is under the tags, with how many songs are changed and not saved yet. **Revert** forgets those changes. The two
keys above Save choose where the tags go, and the line at the bottom says which:

- **Into the files** writes them into the songs' files, so every player sees them, and GZJam's library follows.
- **Library only** keeps them in GZJam, as its song info does with *Write tags to files* off, and leaves the files as
  they are. It works for songs on a drive that isn't plugged in, too. A dot beside a tag's name marks one the file
  doesn't have. GZJam's song info can go back to the file's tag, or write yours into it.

*Library only* is for tags. Covers, file names, recipes and the tools that write into the files still do, and
in *Files* a save always writes the files.

#### Finding songs with filters

**Filter**, beside the search box in *Library*, finds songs by BPM, label, energy, heart, when you played them, or year. Each choice is
written in the search box, such as `energy:high`, so you can see it, change it or take it out. Choose from several to narrow it down.
The key is lit while a filter is in the box.

- **BPM › Near the song you hear** finds songs of about the same BPM as the one in the player.
- **Save as smart playlist…** keeps the search as a playlist that fills itself.

#### Any folder, in Files

**Files** shows the folders on your computer: your music folders at the top, then Downloads and the like, your drives,
and USB sticks as you plug them in. Click a folder to list its songs, and its arrow to see the folders in it. *File ›
Open a folder…* (Ctrl+O) goes straight to a folder, and so does dragging one onto GZCrate.

- A folder lists its own songs. **Subfolders too** adds the songs in the folders below it.
- **♪** marks a song that's in GZJam's library. When you save or rename it, the library follows, so its hearts, cues
  and playlists stay with it.
- A song without the ♪ isn't in GZJam's library, so only its file changes.
- Every tool works on both kinds together, with one **Undo**. A change you haven't saved shows in *Library* too: it's the
  same song.

While GZJam is open, **Save** writes the songs GZJam doesn't have. The others are marked *Waits*, and a line above the
songs says so: close GZJam, then save again. GZCrate asks before closing with changes that aren't saved.

#### Numbering songs

Select the songs and choose **Tags › Track numbers…**. There are three ways, and each shows every change before anything happens:

- **1, 2, 3… in the order the songs are listed now.** Sort them first with a click on a column. Each folder starts from 1.
- **From the start of the file names,** so “03 Splanky.mp3” gets a 3.
- **Keep the numbers, and write them with two digits,** for players that would put 10 before 2. Songs with no number can
  get one too.

The first two are changes to check, and **Save**. Two digits go into the files at once, with GZJam closed, and **Undo** puts
them back.

#### Giving songs a cover

Select the songs, then drag a picture onto the cover above their tags: from a folder, or straight from a web page. Or press
the cover, and choose *Choose a picture…* or *Paste a picture*. With no song selected in an open album, it's for the whole album.

- The new cover shows at once, and the line beside it says how many songs it's for. **Save** puts it into the songs' files, and
  **Undo** brings the old covers back.
- It takes the place of the front cover. Pictures of the back or the disc stay in the song.
- A picture bigger than 1000 pixels is made smaller. To keep it as it was, press the cover and choose *Keep it full size*.
- To change your mind before saving, press the cover and choose *Forget the new cover*.
- When every song in a folder has the new cover, a picture that was already in the folder (`cover.jpg`, `folder.jpg`) is
  replaced too, so no player shows the old one. GZCrate doesn't put a new one there.

**To give one song's cover to the others,** select them all, with the song that has the right one. When their covers differ, or some have
none, there's an arrow on the cover. Press it, and choose from the covers the songs have. Each shows how many songs have it, and its
size. *< keep >* puts each song's own back, until you save. (It's for up to 500 songs at once.)

A cover you take with *Look up* goes into the songs the same way.

#### Marking collections

GZCrate knows an album by many artists for a collection by itself, but other players and servers go by the
tags. Without them, they may show such an album as twenty, one for each artist.

1. Close GZJam. In *Albums*, right-click the album, or open **Tags**. **Collection by various artists…** has a tick
   if the album is marked now.
2. Choose it, then click **Mark**. Each song's file gets the album artist *Various Artists* and the compilation tag,
   the one iTunes calls *Album is a compilation of songs by various artists*. The songs keep their own artists.
3. To take the mark off, choose it again and click **Take it off**. The compilation tag goes, and so does the album
   artist if it's *Various Artists*. Any other album artist stays.

To do many at once, choose **Whole collection** first, then **Tags › Mark collections…**. Every album by many artists
is listed, with a tick on the ones marked now. Tick the ones to mark, take the tick off the others, and click the
button: it says how many it marks and unmarks.

**Undo** puts the files back, whichever way you went.

### Listening and sorting

#### The player

The player under the songs is for going through your music and deciding where each song belongs. It works in *Library*
and in *Files*, so you can hear new downloads too. Close GZJam first: while GZJam is open, the sound is its own.

- **Double-click a song** to hear it, or select it and press **Enter**. It's green in the list while it's in the player.
- **Space** pauses, and starts again from there. **N** goes to the next song in the list, and **Shift+N** to the song's start, then to
  the one before. **←** and **→** go 10 seconds back or on, or click the waveform to go anywhere.
- **Play on** starts the next song when one ends. Off, it stops there.
- **Speakers** plays out loud, through the main output you chose in GZJam, or the computer's own if that one isn't
  plugged in. **Phones** plays in the headphones you chose in GZJam. The other windows that play songs, such as *Trim song*,
  use the one that's lit.
- You can tag, rename, move or delete the song while you hear it. Delete it, and the next one plays.
- If only the song you hear is selected, the selection goes along to the next, so you always see its tags. Select
  another song, or type in a tag, and it stays where you are.

With loudness matching on in GZJam, songs GZJam has measured play about as loud as each other here too. If you're connected to a venue's
sound system, *Speakers* plays through it, so choose *Phones* there.

#### Hearts, labels and playlists

They're the same ones as in GZJam, and you can give them in either app.

- **For the song you hear**, use the keys under the player: the heart (**H**), the broken heart (**X**) and **Energy** (**E**: low,
  medium, high, then unset). *Labels* and *Playlists* open a list with the song's own ticked. They go to the song that's
  playing, whichever one is selected. In a low window they're behind the *Mark* key.
- **For the songs you select**, choose them in the *Songs* menu, or right-click. A label or playlist is ticked when all
  the songs have it, and says *(some)* when only some do. Choose it to give it to all of them, and again to take it away.
- **In the list**, click a heart or an energy to change it.
- Nothing needs saving: they're kept at once, in GZJam's library and never in the files. **Undo** takes them back one by one.
- A song that's in a playlist already isn't added twice. Smart playlists, and those that follow a server or iTunes, fill themselves, so they aren't listed.
- **View › Columns** chooses what the song list shows: energy, labels, when a song was last played, when its file arrived, and the
  rest. Drag a column's heading to move it.

#### Making and changing playlists

They're GZJam's playlists, under *Library* on the left.

- **+ New** beside *Playlists* makes a playlist, a smart playlist or a folder for playlists. So does the *Library* menu.
- **To add songs,** drag them onto a playlist, or right-click them and choose *Playlists*.
- **To put them in order,** open the playlist and drag songs up or down. Or select them and press **Alt+↑** or **Alt+↓**. The *Order*
  column shows each song's place. If you sorted the list by something else, click *Order* to get the playlist's own order back.
- **To take songs out,** select them in the playlist and press **Delete**. The files stay. To delete the files themselves, right-click and choose *Delete…*.
- **Right-click a playlist or a folder** (or hold a finger on it) to play it from the top, rename it (**F2**), move it to a folder or
  delete it. You can also drag it onto a folder, or onto *Playlists* to take it out of its folder.
- **A smart playlist** is a search with a name. Search in *Songs* first, then **+ New › New smart playlist…**, and your search is filled in.
  It says how many songs it finds as you type. To change it later, right-click it and choose *Change its search…*.
- **Undo** takes back each change, a deleted folder with all its playlists too.

A song that's in a playlist twice is on one line, with both places, such as *2, 6*. Dragging it moves the first. Playlists that come from a server or iTunes get their songs
there, so here you can only rename, move or delete them.

#### Putting a BPM right

A BPM that's half or double what you'd count is the usual mistake. With the song playing, use the **BPM** key under the player:

- **Tap it:** press **T** on each beat, or tap the *TAP* pad. After four taps you see the BPM. Go on until it says *steady*, then press
  **Enter** or *SET*.
- **Halve** and **Double** say what it will be.
- **Type it…** if you know it.
- **Listen again** has GZCrate listen to the song once more, in a range you choose: slow, medium, up-tempo or fast. *Automatic* goes
  back to the BPM in the file's tag, or the one GZJam found.

For a whole album or more, select the songs, right-click and choose **BPM**. *Undo* takes each change back. The BPM is kept in GZJam's library.
To put it in the files too, use *Tags › BPM and hearts into the files…*.

#### Setting cues

Mark up to four places in a song as you listen, such as where the band comes in or a good place to end. They're the same as
[GZJam's cue keys](#cue-keys), so they're on the deck on the night.

- **C** or **+ Cue** marks where the song is now. Or right-click the waveform (hold a finger on it) and choose *Cue 1 here*.
- **Tap a cue's number** beside *+ Cue* to go there.
- **Drag its flag** on the waveform to move it. To remove it, right-click the waveform and choose *Remove cue*.
- They're kept at once, in GZJam's library, and **Undo** takes each change back. The song has to be in your library.

In a low window there's no room for the keys: use **C** and the waveform's menu.

#### Versions of one song

GZJam shows a song you have several times as one row, and plays one version first (see [Versions of the same song](#versions-of-the-same-song)).
In GZCrate every file has its own line, and the **Versions** column says how many there are. Click its heading to bring them all to the top, each song's together.

Right-click a song › **Versions**:

- **Choose a version** in the list to hear it. Try each, and keep the best one.
- **Play this version first in GZJam** makes it the one that loads and queues there.
- **Not a version of this song** if GZJam put two different songs together.
- **Versions of one song** for ones GZJam missed, with a title spelled another way, say. Select them all first.

#### Quick sort: filing what you hear

When you sort a pile of songs into the same few places, give each place a number. Then it's one press a song, and **N** for the next.

- Click **+ Quick sort** under the player and choose a label, a playlist or a folder for key 1, then **+** for the next, up to 9.
- Press the number while a song plays, or click its key. The key is lit while the song has that label, is in that playlist or is in that folder.
- Press it again to take the label off, or the song out of the playlist. A folder key moves the file, as *Move to…* does, and the
  song plays on. It asks first only if there's something you should know, such as the song leaving GZJam's library.
- A folder key works for songs GZJam doesn't have yet, so you can go through new downloads in *Files* and send each into your music.
- **Right-click** a key (or hold a finger on it) to set it to something else, or take it away. The others keep their numbers.
- **Undo** takes back each press.

### Files and folders

#### Tidying new music

GZCrate can tidy songs that aren't in your music yet, in Downloads or on a USB stick, so they're right
before they join your collection:

1. Click **Files**, and choose the folder. Turn on *Subfolders too* if the songs are in folders inside it.
2. Tidy its songs as you would your own: tags, *Look up*, *Rename files*, covers, recipes. *Save* and *Undo*
   work as always, and GZJam can stay open, since these songs aren't in its library.
3. Select the songs and click **Add to my music…** (Ctrl+M). Choose the folder they go into, whether to
   keep their names or name them from their tags, and whether to move or copy them. From a USB stick or a
   network drive it offers to copy; from anywhere else, to move.
4. Look over where each song will be, and click **Add**. A song that's there already isn't added twice, and
   nothing is written over.

The songs are then in *Library*, and in GZJam (in a moment, if it's open). **Undo** puts them back, with
GZJam closed. If you marked some of the songs in GZJam, or played them or put them in a playlist, close
GZJam before moving them, so all that goes along. *Clean up old recordings* and *Trim song* need GZJam closed too.

#### Moving songs and folders

- **In Files,** drag the selected songs onto a folder. The folder they'd go into is outlined; rest on a closed one and it
  opens. With a finger, swipe the songs sideways, or hold them for a moment, then drag. **Move to…** above the songs
  does the same without dragging.
- **A whole folder** is dragged the same way, with everything in it. Under the folders are **New folder**, **Rename**
  (F2) and **Move…**, for the folder that's chosen. A right-click on a folder has them too.
- **In Library,** right-click the songs, or an album, and choose **Move to…** (Ctrl+Shift+M, or the *Songs* menu). Find the
  folder by typing part of its name, or make a new one there. An album with all its songs selected moves folder and all. **Show in
  Files** goes to the folder a song is in.

GZCrate says what will happen, then moves. Tick *Don't ask again inside my music* and it stops asking, unless there's
something to know: *Ask before moving inside my music* in the *View* menu brings it back.

- Hearts, cues, labels, playlists and plays go along, and so do covers, lyrics and changes you haven't saved. **Undo** puts everything back.
- Nothing is written over. A song whose name is taken there gets a (2), and a folder with the name of one that's there becomes one with it. You're told first.
- Songs moved out of your music folders leave GZJam's library, and songs moved in join it.
- Your music folders themselves stay where they are: choose others in GZJam's Settings. So do the songs GZJam downloads from your server.

#### Filing songs into folders

GZCrate can name your files from their tags and file them into folders, one album or your whole collection:

1. Close GZJam and open GZCrate. Fix the tags first, since the names come from them: *Only albums to fix*
   shows what's missing.
2. Select the songs, or **Whole collection** in *Albums*, and click **Rename files** (Ctrl+R).
3. Choose a pattern. `%albumartist%/%album%/%track% - %title%` gives *Count Basie / April in Paris /
   01 - April in Paris.mp3*. Each `/` makes a folder. Without one, the songs keep their folder and only
   their names change.
4. With folders in the pattern, **Into** says where they're made: the music folder each song is in, another
   of your music folders, or a folder inside one (*Choose…*).
5. Look over every new name, then click **Rename**. *Stop* ends it between two songs.

- Hearts, cues, labels, playlists and plays go along. So do covers, lyrics and cue sheets, and folders left
  empty are removed. **Undo** puts everything back.
- A song without a tag its name needs stays where it is, and nothing is ever written over.
- A collection, an album by many artists, stays together under *Various Artists*. One band's album with a few
  guests needs an **album artist** to stay together, the band, say. Without one, each song goes to its own
  artist's folder. GZCrate warns you if that would happen.
- Songs GZJam downloaded from your server stay in its downloads folder.
- GZCrate remembers the pattern for next time.

#### Deleting songs and folders

Select the songs, then right-click and choose **Delete…**, or press Delete. *Delete…* is in the *Songs* menu too, and so is
*Delete the folder chosen…* when you're in *Files*. In *Albums*, with all of an album's songs selected, its folder goes with them.

- GZCrate always asks first. It says how many of the songs have a heart, are in your playlists, or have cues or labels.
- They go to the **Recycle Bin** (the **Trash** on a Mac and Linux), so you can also put them back from there. A drive with no Recycle
  Bin, such as many USB sticks and network drives, keeps its songs: GZCrate never deletes for good.
- A song's own lyrics and picture go with it. When the last song of a folder goes, so do the album's cover and the folder.
- GZJam's library and your playlists let go of the songs. What you played stays in History.
- **Undo** brings back the last delete, with hearts, cues and places in playlists. A file you take out of the Recycle Bin yourself comes back
  without those.
- Your music folders themselves, the computer's own folders and songs from your server can't be deleted here. Nothing in your music
  goes while GZJam is open.

#### Finding duplicates

With GZJam closed and *Library* chosen, **Library › Find duplicates…** looks through your whole collection
for the same recording saved more than once. It compares songs with the same title and artist, file name
or size by their sound, from start to end, so alternate takes, live versions and remasters aren't taken for
copies. A few thousand likely copies take some minutes; *Stop* ends it, and nothing has changed by then.

- **Keep** is ticked for the best copy: the better format or bitrate, then the one GZJam knows more about.
  Tick another to keep it too, or untick one to put it aside. One copy always stays.
- Songs on several albums stay on each. Untick *Keep a song on every album it's on* to keep just one.
- **Play** (or Space) plays the selected copy. Select another copy while it
  plays, and that one goes on from the same moment.
- **Put aside** moves the other copies to a folder outside your music, *Duplicates from GZCrate* beside your
  music folder unless you choose another. Their hearts, cues, playlists and plays go to the copy you keep.
  *Undo* puts everything back. Delete the folder yourself, once you're happy.

#### Finding missing files

If you moved or renamed music while GZJam wasn't looking, or a drive changed its letter, songs in your
playlists may be gray. With GZJam closed, **Library › Find missing files…** lists them, with what GZJam has for
each and the file it seems to be now.

- The sure ones are ticked. Look over the others: the same song in another format, say.
- **Look in another folder…** searches a folder or drive outside your music. **Choose its file…** lets you say
  which file the selected song is.
- **Point them there** gives each song's hearts, cues, playlists and plays to the file it is now. No file
  changes, and *Undo* puts it back.

Songs on a music folder that isn't connected aren't missing: plug the drive in first.

### Recording and fixing

#### Ripping a CD

GZCrate copies your CDs into your music folder:

1. Close GZJam: GZCrate only rips while it's closed.
2. Put the CD in, open GZCrate and click **Rip CD**.
3. Look over the names, and fix any that are wrong. They come from MusicBrainz, or from the CD
   itself. *Search by name…* finds an album MusicBrainz didn't know by its songs' lengths.
4. Choose FLAC (exactly as on the CD) or MP3, and click **Rip**. The songs go into your music folder
   and GZJam's library, and the CD comes out when it's done.

**On a Mac,** macOS asks once whether GZCrate may use files on a removable volume (that's the CD), and
may ask about the folder your music is in: click **Allow**. The Music app may also ask "Would you like to import the
CD into your music library?" Click **No**: that's Music making its own copy, not GZCrate. To stop it
asking about every CD, set *When a CD is inserted* to *Show CD* in Music › Settings › General.

A Mac can't tell GZCrate when a song was hard to read, so give an old or scratched CD a listen
afterward.

#### Recording records and tapes

GZCrate can record a turntable, a cassette deck or a mixer, split a whole side into its songs, and save
them into your music:

1. Plug the turntable or deck in: by USB, or into the computer's line input. A turntable without USB
   needs a phono preamp, or a mixer with a phono input, in between.
2. Close GZJam, open GZCrate and click **Record**. Choose what to record: GZCrate remembers it for next
   time, and never opens a microphone you didn't choose.
3. Play a loud part and watch the level. It should reach amber, and never stay in red. If GZCrate says
   it's too loud, turn the input down on the mixer or in the computer's sound settings.
4. Click **Record**, start the record, and click **Stop** at the end of the side. For the other side, turn it
   over and click **Record more**.
5. Look over the splits between the songs. The upper picture is the whole recording and the lower one is
   a few seconds of it. Drag a split to move it, or choose it and use the arrow keys. **Play** (or
   Space) plays from the line, out loud or in the headphones, as chosen beside the player. *Split here* starts a new song at
   the line, and *Remove split* joins two songs. The parts drawn lighter are silence, and aren't saved.
6. Trim a song that starts or ends in the wrong place (applause, talking, a count-in): click its row, and
   drag the small grips at the bottom of the lower picture, one at its start and one at its end. *Play start*
   and *Play end* play a few seconds just as they'll be saved. *Fade in* and *Fade out* help where the
   sound can't stop cleanly, in the middle of applause, say. *Reset song* puts it back as GZCrate found it.
7. Type in the names, or use *Search by name…* to find the album on MusicBrainz. If you recorded only one
   of its songs, or side B, GZCrate finds which songs they are by their lengths. When it can't tell, or
   got it wrong, click **▾** beside the title and pick the song from the album: the songs after it follow
   on. The number is the song's track number on the album, and you can type it as well.
8. Untick anything you don't want, and click **Save**. Each song's comment says it's a recording, and
   what from.

A recording isn't lost if you close GZCrate, or open GZJam, before saving it: it's there the next time you
click *Record*, until its songs are saved or you start a new one. One recording can be about six hours
long. A worn record can be cleaned up afterward (below).

**Computer audio** (Windows and Linux) records what the computer itself is playing: a mix of your own from
another program, say. Everything it plays is recorded, notification sounds too, so turn those off first,
and plug in your headphones before you start, not halfway. A recording is never better than what was
played: a FLAC made from an MP3 still sounds like the MP3.

**On a Mac,** macOS asks once whether GZCrate may use the microphone: click **OK**. It counts every sound
input as one. A Mac doesn't offer its own audio to GZCrate yet.

#### Trimming a song

For a live song with a minute of applause, talking before the music, or a long silence at the end:

1. Close GZJam, open GZCrate, and select the song.
2. Choose *Songs › Trim song…*, or right-click the song. The parts drawn lighter will be cut off: at first
   that's the silence, or what you already set the song to skip in GZJam.
3. Drag **START** and **END** to where the song should start and end. To place one exactly, press *Start* or
   *End* beside *Look at* to see it close up, or use its ◂ and ▸, which move it a tenth of a second (hold
   them to keep going). The arrow keys work too, and move it more with Shift.
4. *Play start* and *Play end* play a few seconds just as they'll be saved. Click anywhere in the picture
   and press **Space** to hear the song from there. Where the sound can't stop cleanly, in the middle of
   applause, choose a *Fade out*. *Reset* puts everything back as it was found.
5. For an MP3, choose where to save it (below), and click **Crop**. *Undo* takes it back.

**Over the MP3** makes the MP3 itself shorter, with no loss of quality: the part you keep isn't encoded
again. Its tags, cover, heart, labels and playlists stay as they are. The MP3 as it was goes to the Recycle
Bin (the Trash on a Mac and Linux), and *Undo* brings it back for as long as it's there. If the drive has no
Recycle Bin, only a new FLAC is offered. GZCrate plays the shorter MP3 and compares it with yours before it
replaces anything, so a damaged MP3 is left alone, and it tells you.

**As a new FLAC** leaves your file as it is, and is what every other kind of file gets. The copy goes beside
the song as `<name> (trimmed).flac`, with its tags and cover, and into GZJam's library, where it's another
version of the song. It has the song's heart, energy, labels, EQ and BPM, and the song keeps its own. To
find only the copy by its heart or labels from now on, tick *Move its heart… to the copy*; *Undo* gives
them back.

Either way its cues and jumps stay at the same places in the music. The numbers in the picture show where
the cues are, and one in a part you cut off is left out. Songs over 20 minutes can't be trimmed.

#### Cleaning up old recordings

GZCrate can take the clicks, crackle and hiss out of songs from worn 78s and LPs, and save a cleaned
copy to play instead:

1. Close GZJam, open GZCrate, and select the songs, one or many.
2. Choose *Songs › Clean up old recordings…*. Each song takes a second or two to read when you click
   it, and GZCrate says how many clicks and how much hiss it found.
3. Press **Space** to play it, and **C** to go between the original and the cleaned song: it stays
   at the same moment, so you hear just what changed. It plays out loud or in the headphones,
   as you chose with *Speakers* and *Phones* in the main window.
4. Move the slider to suit the song: *Clicks only* leaves the hiss as it is, *Usual* suits most songs,
   and *Strong* takes out more, which can dull the music. Untick any song that sounds better as it was.
5. Click **Save copies**. Each goes beside its song as `<name> (cleaned).flac`, with the song's tags
   and cover, and into GZJam's library. *Undo* takes them away again.

Your own files never change. It can't bring back what the record never had: a harsh or thin
recording stays harsh or thin, only quieter underneath. Songs over 10 minutes are left out, and so
are songs with more than two channels.

---

## Your own music server

Keep your music on a NAS or home server and play it anywhere: GZJam signs in to
[Navidrome](https://www.navidrome.org/), or another server that speaks the Subsonic API, and shows
its songs in the library beside your own. One rule makes it safe for a night: **the room only ever
plays songs on this computer.** Songs come down before the night, or the moment you ask for one;
streaming is for the headphones only, so a Wi-Fi drop never stops the music.

### Adding a server

Settings › Servers › **ADD A SERVER…**: a name for it (*synology*), its address (`synology:4533`,
or the address Tailscale gives it), your user name and password. GZJam signs in before saving and
says what it found: the server, how many songs it has, and whether your account may download them.
An account that can't download is **preview only**: its songs can be heard in the headphones, never
played to the room, and GZJam says so now rather than at the moment you try. The password is kept in
the computer's keychain (Windows Credential Manager, the Mac's Keychain, the Linux desktop's), never
in GZJam's settings or a backup. Add as many servers as you like, your own and a friend's.

### Browsing

Click **Servers** in the library's sources: each server is in the folder tree, with its folders under it as they are
on the server (or by artist and album, for a server that doesn't say). Its playlists are in the
**Playlists** source, after your own (see below). GZJam reads its song list when it's added and at most twice a day, only when the
server has read its music since (Navidrome says when; right-click it › *Read its song list again*
after adding music there, once the server has read it: if it hasn't yet, only its playlists are read
again, and GZJam says so), so it's searched as fast as your own folders,
offline too, with the same filters. **Songs not on this computer are dimmed, with a cloud** by the
title. Preview one in the headphones as usual. A double-click, a load onto a deck, or *Add to queue*
downloads it first: a deck takes it only once it's here, and never the deck the room hears, and in
the queue it waits in its place, *Downloading…*, then becomes the song. With nothing chosen, a
search covers every server. Under a search of My music, *Also: 12 on synology · Show* searches the
server too. A song that's in My music as well (added to it, or yours already) says **in My music**:
it plays your own copy, so there's no need to add it.

### Your server's playlists

Each server has a heading in the **Playlists** source, after your own playlists, with its cloud and
how many playlists it has. Click it (or its arrow) to fold it away; GZJam remembers. **↻** reads its
playlists again, for one just made on the server. While the server can't be reached, its playlists
show as last read, and the heading says *offline*.

Click one to open it in the song list, in its order, with the songs not on this computer marked. Its
right-click menu has **Play**, **Add to queue** (shuffled too), **Keep on this computer** (or *Stop
keeping*), and **Copy to my playlists**, which makes a playlist of your own with the same songs, yours
to change. One kept on this computer shows once, under its server, marked *kept*; *Stop following
the server* in its menu makes your copy your own, and it moves to your playlists.

**Folders in playlist names:** Navidrome has no playlist folders, but some of its apps (Feishin,
Navibeat) make them from a separator in the name: *WCS/Setlists/Nov 8* is *Nov 8* in the folders
*WCS › Setlists*. Turn on **Playlist folders in names** in the server's settings (Settings › Servers ›
the server › CHANGE) to see them the same way, with the separator your apps use (`/` to start with).
GZJam splits names exactly as Feishin does, spaces and all. With it on, a playlist you send from one
of your own folders gets its folders in its name, and lands in the same folder in your other apps.
It's off to start with, so a name like *AC/DC favorites* stays one name.

### Sending a playlist to your server

For posting a setlist the next day: History's ⋯ › *Save as playlist…*, then right-click the playlist
› **Send to synology** (with several servers, *Send to* lists them). It's made on the server in its
order, under its name, with the songs the server has; any it doesn't have are named first and left
out. Sending it again updates the same playlist. A playlist kept from the server doesn't offer this,
as a sync already makes it the server's again.

If the server already has a playlist of that name that GZJam didn't make (in Navidrome's web page,
another app, or GZJam on another computer), GZJam asks first: **Replace it** puts your playlist's
songs into that one, which keeps its place on the server, so links and other apps follow it (and
later sends update it without asking); **Send it as another one** makes a second of the same name.
Someone else's playlist on the server, or several of that name, can't be replaced: then it's only
another one, or Cancel.

**Share a link…** sends the playlist if it isn't there yet, makes a link anyone can open and listen
to, and copies it, ready to paste into your post. Navidrome only makes links with sharing turned on
(`ND_ENABLESHARING=true`, *EnableSharing* in its settings).

### Songs on this computer before the night

- **Keep on this computer:** right-click the server › *Keep on this computer…* and choose its
  playlists and what's starred there (songs, albums and artists you starred in Navidrome). Then
  *Sync now*. Each playlist becomes one of your playlists and follows the server's on every sync;
  a cloud marks it (right-click › *Stop following the server* makes it yours).
- **A song, an album, a folder:** right-click songs › *Download to this computer* or *Download the
  album*, or a server's folder › *Download to this computer* (kept up to date as songs are added).
- **Where they go:** *GZJam from servers* in your Music folder (Settings › Servers › CHANGE… moves
  them, with their hearts, cues and EQ), laid out as the server has them. It's where GZJam keeps
  the server's songs for playing offline, not one of your music folders: its songs show under the
  server, not in My music. A song you already have (the same title, artist, and size or length)
  isn't downloaded again.
- **Sync on startup** (Settings › Servers) brings what you chose up to date in the
  background, pausing once the room hears music.

### Adding songs to My music

Downloaded songs are copies for the nights, in GZJam's downloads folder, removed only as you say
(see *Room on a small drive*). **Add to my music** (right-click songs, a server's folder or playlist) copies them
into a music folder of your own, which you choose once (Settings › Library › *Import folder*), laid out as on the server: your own songs from
then on, in My music, never removed by GZJam, played with or without the server, and tags can be written into
them. A downloaded song moves there with its hearts, cues, labels, playlists and plays; nothing in
the folder is ever replaced, and GZJam shows where they'll go before anything happens.
Right-click the server › **Add the whole server to my music…** brings all of it, a song at a
time in the background: it pauses while a song plays to the speakers (unless Settings › Servers
lets it go on), can be held to a speed, paused and resumed, picks up where it left off after a restart, and songs
added to the server later come too. Good for bringing a library home a bit at a time.

### What's coming down

The top bar shows what's downloading; click it, or right-click a server › **Downloads…**, for every
song coming down: what it's for (a sync and its playlist, the queue, a deck, adding to My music), how far along
("4.2 of 9.8 MB"), and why one failed. *Stop* on a song stops just that one; **Stop all** (or *Stop*
in the top bar) stops syncs and keeps after the song coming down, pauses a whole server, and stops
the queue's downloads, though a song a deck waits for still comes. *Retry failed* tries again.
A playlist kept by mistake? Right-click it under the server › *Stop keeping on this computer…*.

### Hearts

A ♥ on a server's song stars it on the server too, so Navidrome's own app and web page show the same
favorites; taking it off takes the star off. Stars are saved under your account, so a friend's own
aren't changed, and a server that can't be reached is told once it answers. Untick *Send my hearts*
on a server's card in Settings › Servers to leave one out. Tag edits stay in GZJam: no server takes
them.

### Room on a small drive

- **Remove from this computer:** right-click downloaded songs, or a server's folder; or right-click
  the server › *Free up space…*: what was downloaded for the last night, what hasn't been played in
  4 weeks, or everything, with what each frees. They stay on the server, and a sync doesn't bring
  them back until you ask for one.
- **Keep downloads** (Settings › Servers): *Until I remove them* (the default), *For 4
  weeks after they were last played*, or *For the night only* (songs downloaded for the queue or a
  deck go the next time GZJam starts).
- **Cache size:** a limit. A sync that would pass it makes room with the downloads
  played least recently.

Neither ever removes a kept list's songs, songs you downloaded on purpose, your own songs, or
anything on a deck, in the queue or played tonight. Songs moved or renamed on the server move here
too, rather than downloading again.

### When the server can't be reached

No Wi-Fi, venue Wi-Fi without your Tailscale, the NAS asleep: the server gets a crossed-out cloud
in the folder tree, its songs still show (GZJam keeps its song list), and *Only on this computer*
turns on by itself to show what can be played tonight. Everything already here plays as usual.
GZJam asks again every couple of minutes and when the network changes; queued songs waiting for it
come once it answers.

### Setting up Navidrome on a Synology

1. In **Container Manager**, make a project (say *navidrome*) in a folder like
   `/volume1/docker/navidrome`, with this, changing the music folder to yours:

   ```yaml
   services:
     navidrome:
       image: navidrome/navidrome:latest
       user: 1026:100   # your Synology account: it must own the data folder and read the music
       ports:
         - "4533:4533"
       restart: unless-stopped
       environment:
         ND_SUBSONIC_DEFAULTREPORTREALPATH: "true"   # so GZJam lays songs out as your folders are
       volumes:
         - /volume1/docker/navidrome/data:/data
         - /volume1/Music:/music:ro
   ```

   Your account's numbers come from `id` in an SSH session (often `1026:100` for the first account).
   Without the real paths setting, Navidrome hides its folders, and GZJam lays songs out by artist
   and album instead.
2. Open `http://<your NAS>:4533` in a browser and make the first account: it's the admin. Navidrome
   reads your music; downloads are allowed unless `ND_ENABLEDOWNLOADS` is set to `false`.
3. In GZJam, Settings › Servers › ADD A SERVER… with that address and account.

Other ways to run Navidrome (a Raspberry Pi, Docker anywhere, Windows, a Mac) are in
[its own guide](https://www.navidrome.org/docs/installation/).

### From anywhere: Tailscale

[Tailscale](https://tailscale.com/) puts the NAS and your laptop on a private network of their own,
wherever they are, with nothing opened on the router. Install it on the Synology (Package Center)
and on the laptop, signed in to the same account, and use the NAS's Tailscale name as the server's
address: `http://synology:4533`. At a venue, the laptop reaches home over whatever Wi-Fi there is;
without one, the songs already on the laptop are what you play.

### A friend's server

Two things from your friend: **an account of your own** on their Navidrome (they make it in its web
page; it's theirs to remove whenever they like, and you never use their login), and, if it's away
from your network, **their machine shared with you** in Tailscale (*Share* on the machine, to your
email). Downloads must be allowed for the songs to play to the room; otherwise the server is preview
only. Your hearts are saved under your account there. Whether to keep copies of a friend's music is
between the two of you.

---

## The queue and auto-play

The queue is tonight's list of songs to come.

- **Adding:** drag songs into it (a line shows where), right-click › *Add to queue* or *Play next*,
  or press Enter (Shift+Enter: play next). Files and whole folders dragged from your file manager go
  in too. A song that's in the queue already still goes in, but the top bar says so (*"Shiny
  Stockings" is in the queue already (5th)*), with **Undo** to take the new copy out again. The same
  goes for a playlist.
- **Reordering:** drag a row by its ⋮⋮ grip. Right-click › *Move to top*, *Remove*, *Clear queue*.
  *Shuffle queue* puts it in a random order, with **Undo** in the top bar to put it back.
- **Several songs at once:** Ctrl-click (⌘-click on a Mac) picks songs one by one, Shift-click a
  run of them. Drag any of them and they all go, in queue order: to a new place in the queue, onto
  a playlist, or to a folder. A click without a drag picks that one song alone.
- **Keys:** ↑ ↓ move through it; **Space** previews the selected song in the headphones (again:
  stops); **Delete** takes it out and selects the next, so you can keep going.
- **Comparing with the next deck:** ↑ from the first song in the queue goes on up to the deck that
  plays next, shown in the selection's blue. **Space** there previews the deck's song, so you can
  hear it and the queue's songs one after another; ↓ goes back into the queue. Enter and Delete do
  nothing on the deck.
- **Loading from it:** drag a queued song onto a deck, or double-click it; it leaves the queue
  (with *Repeat: The queue*, it goes to the end).
- **Changing the very next song:** with auto-play on, load another song onto a deck that isn't
  playing, wherever the crossfader is, and the song that was there goes back to the top of the queue,
  so it plays right after your new pick (the top bar says so, with **Undo** to take it out).
- **What it shows:** right-click › *Show* ticks what the queue shows of each song, besides the title
  and artist: album art, ♥, energy, labels, album, genre, year, when it was last played, BPM,
  *Plays at* and time. Album, genre, year, played and *Plays at* start off; they fit best in a
  queue given the room with **Ctrl+L**. GZJam remembers your choice.
- **When each song plays:** turn on *Plays at* (right-click › *Show*) and each song says when it
  will start, as a time of day: after what's left of the song playing, each song before it (from
  where it starts to where it ends, with its fade-out and jumps) and, with auto-play on, the gaps
  and *Fade after*. The songs waiting on the decks show theirs too, and the one playing says *now*.
  With auto-play waiting for you after each song, the times are a guess (~). In a narrow queue it
  takes the place of the album art, ♥ and energy rather than giving way itself.
- **Planning a night ahead:** the clock in the queue's header sets when you mean to start (a date
  and a time: say 8:30 PM tonight). Until the music starts, the *Plays at* times and **ENDS** at
  the top are counted from then, so while you build a set in the afternoon you can see how far
  into the evening it goes. The clock lights while a start is set; **CLEAR** goes back to now.
  Once a song plays to the room the real time takes over, and a start time from a past night is
  forgotten.

### Auto-play

Turn **AUTO-PLAY** on and GZJam runs the night: when the song the room hears ends (or is faded
out), it waits the **GAP**, starts the next song on the other deck and glides the crossfader over,
then loads the one after. The next song is always waiting on a deck, so you can see what's coming,
and cue it in the headphones. When its turn comes, its **CUE** goes off: it's the room's now.

- **The gap** (− and + beside it, 0 to 15 seconds) is real silence between songs, whatever silence
  each file starts or ends with.
- **When the queue ends:** beside the clock at the top, **ENDS** says when the music queued runs
  out, as a time of day, once a song plays to the room (before then it shows a dash, or the time
  from the start you planned: see *Planning a night ahead* above). It counts
  what's left of the song playing, the songs ready on the decks and in the queue (each from where
  it starts to where it ends, with its fade and jumps) and, with auto-play on, the gaps. When *Stop
  at* or *Stop after this song* comes first, it's when auto-play stops instead (point at it: the
  tip says which). With *Repeat*, the queue doesn't run out: a dash. With auto-play off, it's the
  time if you played everything one after another.
- **Options** (the **⋯** key beside the gap), for classes, practice nights and the end of the
  night. Whatever is set shows under AUTO-PLAY, e.g. *Fade after 1:30 · Stops at 11:00 PM*.
  - **Fade after** (*Off*, or 1:00 to 5:00 in 15-second steps): each song the room hears fades out
    after that long, from where its music starts, over the *Fade-out length* in Settings › Decks.
    Then the gap, and the next song. A song shorter than that plays to its end. The deck's time
    counts down to the end of the fade, and under it says where the fade comes (*0:42 / fade
    1:30*). Move a song on past that point and it plays on; turn auto-play off and every song
    plays to its end again. Remembered.
  - **Wait for me after each song:** when a song ends, the next is lined up and the crossfader
    moves to it, but it waits: *Deck 2 is ready: press play*. Press play on it when you (or the
    teacher) are ready, and auto-play carries on from there. Turn it off while a song is waiting
    and that song starts.
  - **Repeat** (*Off*, *The queue* or *This song*):
    - *The queue:* each song goes back to the end of the queue as it's loaded onto a deck, so the
      queue goes round and a playlist plays over and over: for a class, a practice night or music
      between sets. With **Add to queue shuffled**, it's a shuffled playlist on repeat.
    - *This song:* the song playing plays again and again, with the gap between: it goes on the
      other deck instead of the next song in the queue. The song that was waiting there goes back
      to the top of the queue, and the queue waits. Choose *Off* or *The queue* and the next song
      in the queue is lined up again.
    - *Stop at* still ends the night.
  - **Stop at** (*Off*, or a time, every quarter hour for the next 8 hours): the song playing then
    is the last; auto-play turns itself off when it ends, and says so.
  - **Stop after this song:** just this once, for an announcement (a birthday jam, a class
    starting, the band setting up). The deck playing says *ON AIR · LAST SONG*. When the song
    ends, the room goes quiet: the next song is lined up on the other deck and waits, as with
    *Wait for me*. Press play when you're ready, and auto-play carries on as before. It turns
    itself off once it's done (or with auto-play).
  - *Wait for me*, *Repeat*, *Stop at* and *Stop after this song* are for tonight: they're off
    again the next time you open GZJam, so a dance next week isn't left waiting, looping or cut
    short.
- **Turning auto-play off** never touches the song that's playing: it only stops the next one
  starting. It turns itself off, with a notice, when the queue runs out (never, with *Repeat*).
- During the gap, grabbing the crossfader stops its glide; the next song still starts.

---

## History and set lists

The **History** tab beside the Queue is the record of every night.

- A song counts as played once the room has heard it for 30 seconds (or a shorter song to its end).
  Previews, cueing and songs faded out early don't count.
- **A session is a night:** restarting GZJam within three hours carries on the same one.
- Pick a night from the drop-down. Its ⋯ menu: *Name this session…* ("Friday Night, Oct 14"),
  *Export set list…* (as text, or a spreadsheet), *Save as playlist…*, *Delete this session…*.
- **Where it was.** With a venue chosen in the [room EQ](#room-eq-for-each-venue), the night goes into
  History with its name. Found last week's venue still chosen? Choose the right one, and the next song puts the
  whole night right. ⋯ › *Venue* changes it for any night, and ⋯ › *Only nights at* lists one
  venue's nights alone.
- **Who played,** when several DJs share a laptop. ⋯ › *Who's playing now* › *New name…*, and the songs from
  there on have that name. The **DJ** key then stays at the top of History: tap it at the handover and choose
  the next DJ. GZJam remembers the name, and says it when it opens. Each DJ's songs have their name
  above them, in History and on the set list. To put songs right, select them, then right-click ›
  *Played by*; for a past night, ⋯ › *Played by* names them all.
- Songs in History can be previewed, dragged onto a deck or into the queue, or shown in the folder
  tree.

---

## Settings

The gear in the top bar. Music keeps playing while it's open; DONE, Escape or a tap outside closes it.
**QUIT GZJAM**, at the bottom of the side column, closes GZJam itself: for Linux desktops that draw
no title bar (and so no close button), or a touch screen. It asks first while the room hears music.

- **Sound:** under *Outputs*, *Main output*, *Cue output*, *Split output*, *Booth output* and *Booth
  volume* (*Refresh device list* for one plugged in since GZJam opened). Under *Microphone*, *Microphone or line
  input*, its *Level* and *Music while you talk*. Under *Playback*, **Auto
  gain** (on: songs are turned toward the same loudness, so a quiet 1938 transfer and a loud
  remaster play at about the same level), **Target level** (how loud songs come out with it:
  *Usual*, or 2, 4 or 7 dB lower for more headroom on a mixer or PA that clips easily, so turn its
  channel up to make up for it) and **Mono** (on: the room and headphones play mono, so the whole
  floor hears instruments recorded on one side). Under *Advanced*, **Buffer size** (Normal: higher
  if the sound crackles or drops out, see below) and *Exclusive mode* (Windows).
- **Decks:** *Decks* (one, two or four), *Deck size*, *Fade-out length*, *Load into playing deck* (Block it, Ask first, Allow
  it), *Pause live deck* (Tap, or Tap twice).
- **Screen:** **Colors**: *Dark*, made for dim rooms; *Light*, dark text on a light background, easier to read in
  daylight or a bright room; or *As the computer*, following its light or dark mode. The now-playing display stays dark.
  **Touch mode**: bigger keys, rows, menus and crossfader for fingers. Touch works
  either way. **Now-playing display**: see [A screen for the dancers](#a-screen-for-the-dancers).
- **Keys:** your own keyboard shortcuts. See [Choosing your own keys](#choosing-your-own-keys).
- **Library:** *Import folder* (where *Add to my music* copies songs, from a server or Files), *iTunes library*, *Write tags to files*, *BPM range* (how far `~bpm:` reaches), **Back up**, **Restore** and *Reset library*.
- **Import:** *Mixxx*, *Playlists* and *Ratings from files*.
- **Servers:** your music servers (ADD A SERVER…, TEST, EDIT…, REMOVE…, *Send my hearts*), and
  for the songs downloaded from them: where they go, adding a whole server to My music (its
  speed, and whether it goes on while music plays, shown once a server is being added whole), *Keep downloads*,
  *Cache size*, and *Sync on startup*. See
  [Your own music server](#your-own-music-server).
- **About:** the version, *Check for updates* (at startup GZJam asks GitHub, and
  says so quietly in the top bar before the music starts; nothing about you or your music is sent),
  *Check now*, and the software GZJam is built with.

### Backing up your library

Your hearts, labels, cues, playlists and History are in GZJam's library, not your music files.
**Back up** saves them, with your Settings, in one `.gzjam` file: keep it on a USB stick
or in a cloud folder. **Restore** puts one back: it says what's in it and asks first, then
GZJam opens again with it. The library it replaces is kept in the *previous libraries* folder, never
deleted. GZJam also keeps a copy of its own each day it's opened, the last five, in its data folder
under `backups`, and GZCrate makes that day's copy too before it first changes anything.

---

## At a gig

### A screen for the dancers

With a second monitor plugged into the laptop (a portable one, or the venue's projector), turn on
Settings › Screen › **Now-playing display**. The song the room hears fills it: its album art,
title and artist, album and year, and a slim bar for how far in it is; under it, the last three
songs with when they played. **Show next song** adds the song after it (off to start with, so
nothing's given away). It never shows your hearts, energy or labels. Before the first song it
shows the GZJam logo.

**Sharing the night with another DJ** on their own laptop? Turn on **Show logo when stopped**. A few seconds after GZJam stops (past the gap between songs, so your own gaps never blink
it), the screen shows only the GZJam logo, not your last song, while the room hears theirs. When
GZJam plays to the room again, your song is back. Off, a stopped song stays up, as LAST PLAYED
after 30 seconds.

It goes full screen on the monitor GZJam's window isn't on, never on yours: with one screen it
waits, and it shows as soon as a second is plugged in. Unplugged mid-night, it closes quietly and
comes back when plugged in again. Press **Esc** on it, or give it a key in Settings › Keys, to
turn it off. It changes about once a second and nothing on it moves, so it costs the laptop
little; still, try it with your monitor before a night.

### Plugging into the venue's sound

**Which input.** Use a **line input** on the venue's mixer: a stereo channel's pair of jacks or
RCA sockets, or a mono channel's line jack. A microphone input (the XLR socket on a mic channel)
expects a far quieter signal: a laptop overloads it unless its gain is all the way down, and it
hisses. If a mic input is all there is, put a **DI box** in between.

**Which cable.** From a laptop's headphone jack or a small sound card: a 3.5 mm stereo plug to two
6.35 mm (1/4") plugs or two RCA plugs, whichever the mixer has. From a sound card with its own
outputs, cables to match them. Keep it short: across a hall, use a DI box at the DJ table and a
microphone cable to the mixer, which doesn't pick up hum on the way.

**Nothing else in the room (Windows).** On a laptop kept for gigs, turn on *Exclusive mode* (Settings › Sound), so no notification or browser sound reaches the room mid-set.

**Mono.** At most dances the speakers stand on both sides of the floor, and dancers near one hear
mostly that side. In stereo, they'd lose whatever was recorded on the other (on many old
recordings, half the band). With **Mono** on (Settings › Sound, on by default), both sides play
the whole song. It also means that if the mixer has only a mono channel free, one cable from
either side carries everything.

**Setting the levels.** Do this before the doors open, once:

1. On the mixer: the channel's fader and the master fader down, the channel's **gain** (or
   **trim**) at its lowest, its EQ in the middle.
2. In GZJam: **MAIN** near the top. Play the loudest song you'll play. With *Auto gain* on,
   most songs play at about the same level, so any typical song will do.
3. Turn the channel's gain up until its meter peaks just under 0 (or the peak light only just
   flickers on the loudest moments). Lower is safer than higher.
4. Bring the channel's fader up to its mark (0, or U), and set the room's level with the master
   fader.
5. From then on, the room's level is the mixer's. Leave **MAIN** where it is. GZJam's **LIMIT**
   light stays off.

Why this way round: GZJam sends its cleanest signal with MAIN near the top. MAIN low with the
mixer's gain high adds hiss; MAIN high with the mixer's gain high distorts in the mixer, where
GZJam's limiter can't help.

**The mixer's channel distorts even with its gain at the lowest** (a mic input, an older mixer,
or a channel set up for something quieter): choose a lower **Target level** in Settings › Sound
(*4 dB lower* or *7 dB lower*), so everything leaves GZJam a few dB quieter, or turn MAIN down.

**No mixer: straight into a powered speaker or PA.** Then MAIN is the room's volume. Start with
MAIN low and the speaker's own volume at about its middle, play a song, and set the speaker so that
MAIN at about three quarters is as loud as the room will need. That leaves room to turn up as the
floor fills, without the speaker distorting. For announcements, see
[A microphone or line input](#a-microphone-or-line-input).

**Hum or buzz.** A laptop on its charger, plugged into a different outlet from the sound system,
often hums through the speakers (a ground loop). Try these in order:

- Plug the charger into the same power strip as the mixer.
- Unplug the charger for a moment: if the hum stops, it's a ground loop. (Don't play the night on
  battery.)
- A DI box with a ground lift switch, or a ground loop isolator (a small box that goes in the audio
  cable).
- A USB sound card instead of the laptop's own jack. Some laptops' jacks pick up the computer's
  own noise: a whine that changes when you scroll or the screen changes.

Never remove the ground pin from a power plug.

**Before the doors open**

- [ ] Plug in the sound card, then open GZJam. MAIN and CUE in the top bar are green and name the
      right outputs.
- [ ] **Mono** on (Settings › Sound), unless you know you want stereo.
- [ ] Play a song to the room and preview another in the headphones: the preview is in the
      headphones only.
- [ ] Set the levels: **MAIN** near the top, then the mixer (see
      [Plugging into the venue's sound](#plugging-into-the-venues-sound)); the **LIMIT** light
      stays off.
- [ ] Plug the laptop into power, and set it to its best performance mode. Turn off sleep, and
      updates that might restart it.
- [ ] Optional: queue the start of the night, and turn on auto-play.

**During the night**

- Watch for **LIMIT**: if it's lit often, turn down.
- A notice at the top says what GZJam just did (an output reopened, a load refused, a song that
  couldn't be found).
- Closing GZJam while the room hears music asks first; *Keep playing* is the default.
- Open GZJam again and the queue and decks are as you left them, each deck paused at the start of
  its song.

**If the sound stops**

1. Look at **MAIN** in the top bar. Red: the speakers' output is gone. Check the cable and the
   sound card; GZJam has moved the music to the computer's default output, and says so.
2. Look at the deck: is it **ON AIR**? Is the crossfader on its side? Is **MAIN** turned up?
3. If GZJam closed by itself or the laptop restarted, open it again: **the night comes back**. The queue and
   the decks are as they were, each song paused where it was. Press play.

---

## Problems

**The sound crackles or drops out**

- Set **Settings › Sound › Buffer size** higher: High, then Highest. Play and the
  crossfader are heard a little later (High 0.6 s, Highest 1 s), which hardly matters for social
  dancing. The waveforms, times and meters wait for the sound, so they still go with what you hear.
- Use a wired output: Bluetooth speakers and headphones add delay and drop out.
- Plug the sound card straight into the computer rather than through a hub or dock.
- Keep the computer plugged in, at its best performance mode.

**The venue's sound distorts, hisses or hums:** see
[Plugging into the venue's sound](#plugging-into-the-venues-sound).

**The speakers won't open**

- Another program may have the sound card to itself: close it, then choose the speakers again in
  Settings › Sound.
- On Linux, the desktop's sound system keeps a card while other sound plays through it. Make
  another output the computer's default, or choose *Default* in GZJam.

**Other programs can't play while GZJam is open (Windows)**

*Exclusive mode* is on (Settings › Sound), so the speakers are GZJam's only. A music
player or editor using the same speakers refuses to play, or says the sound card can't be used.
Turn it off to share them. If every program has gone quiet, those speakers are also Windows'
default output: choose another output as the default in Windows' Sound settings, or turn the
switch off.

**A song's BPM is wrong:** right-click it › **BPM** › *Detect in a range*, or *Type the BPM…*.

**A song starts late or ends early:** set its start and end yourself (right-click the waveform ›
*Song starts* / *Song ends*).

**A song won't play:** it may have been moved or deleted, be AAC on Linux or WMA on a Mac or Linux,
which GZJam can't play there, or be a copy-protected WMA bought years ago, which only the player it
was bought for can play; the notice says which. GZJam plays MP3, FLAC, WAV, AIFF, OGG Vorbis, Opus
and Apple Lossless everywhere, AAC on Windows and Mac, and WMA on Windows.

**"The library is from a newer GZJam":** a newer version (or a test build) upgraded your library.
Install the newest GZJam.

**Reporting a problem:** [open an issue](https://github.com/GemZombie/GZJam/issues/new/choose) and
attach the activity log. It's in GZJam's data folder under `logs/`:

| | |
|---|---|
| Windows | `%LOCALAPPDATA%\GZJam\logs` |
| Mac | `~/Library/Application Support/GZJam/logs` |
| Linux | `~/.local/share/GZJam/logs` |

---

## Keys and gestures

The keys that start with Ctrl (Cmd on a Mac) work from anywhere, most of them from the search box too.
These are GZJam's own; you can choose your own in Settings › Keys (below). FADE OUT has no key at
first, on purpose: one keypress ending the song the room hears is too easy to hit by mistake.

**What the keys act on** is the one selection shown strongly, in blue: the song list's, unless
you've clicked into the queue, History, the folders or the playlists. The other lists keep their
selection, faintly, for when you go back to them. The open folder or playlist isn't a selection:
it's where you are, with a blue bar at its edge and its name in blue.

| | |
|---|---|
| **Enter** | add the selected songs to the queue (**Shift+Enter**: play next) |
| **Space** | preview the selected song in the headphones (in the library or the queue) |
| **Delete** | take the selected songs out of the open playlist, or out of the queue |
| **Ctrl+1 / Ctrl+2** (Cmd on Mac; 3 and 4 with four decks) | play or pause that deck (two presses on air, if you've chosen two taps) |
| **Ctrl+Shift+1 / 2** | that deck's CUE (headphones) on or off |
| **Ctrl+Alt+1 / 2** (Cmd+Option on Mac) | load the selected song onto that deck: from the queue if you're in it (it leaves the queue), otherwise from the library |
| **Ctrl+Alt+Shift+1 / 2** (Cmd+Option+Shift on Mac) | that deck's song in the headphones' preview, from the start, or stop it; the deck stays where it is (not while it plays: use CUE) |
| **Ctrl+← / Ctrl+→** | the crossfader glides to Deck 1 / Deck 2 (in the search box they move by word, as usual) |
| **Ctrl+P** | auto-play on or off |
| **Ctrl+↑ / Ctrl+↓** | MAIN volume up or down, a little each press |
| **Ctrl+Shift+↑ / ↓** | PHONES volume up or down |
| **Ctrl+T** (Cmd+T) | MIC (the microphone) on or off |
| **Ctrl+F** (Cmd+F) | search |
| **Ctrl+I** (Cmd+I) | the selected songs' info, to see or edit: in the song list, the queue or History |
| **Ctrl+D** (Cmd+D) | compact decks, and back |
| **Ctrl+Shift+D** (Cmd+Shift+D) | hide the decks (one line at the top instead), and back |
| **Ctrl+L** (Cmd+L) | give the queue the room in the middle, and back to the song list |
| **F11** (on a Mac, also **Ctrl+Cmd+F**) | full screen, and back |
| **Ctrl+,** or **Ctrl+O** (Cmd+, or Cmd+O) | Settings, and closed again |
| **Escape** | clear the search; close Settings; cancel a drag |
| **↓** in the search box | into the results |
| **→ / ←** in the song list | a song's other versions shown under it, and folded away again |
| **Right-click**, or **press and hold** | a song's, a deck's or a waveform's menu |
| **Mouse wheel** or **pinch** on a waveform | zoom |
| **Double-tap** the tempo or an EQ fader | back to 0 |

### Choosing your own keys

**Settings › Keys** lists everything with a key that works from anywhere: each deck's play, CUE,
load, preview and fade out, the crossfader, auto-play, MAIN and PHONES, MIC, and the screen's keys.
Click an action's key, then press the new one. If another action had that key, it moves, and the
page says which lost it. **Delete** leaves an action with no key; **Escape** keeps the one it had.
**RESET TO THE DEFAULTS** puts every key back.

A key with Ctrl (Cmd on a Mac), or a function key (F1 to F12), works everywhere, even while you
type in the search box. A key **on its own**, or with Shift (*A*, *1*, *,*), works when you're not
typing in a box: in the search box it types, as it should, and Settings › Keys says so under it.
To get out of the search box, press **Escape** (once to clear the search, again to go back to the
song list), or click the list. Ctrl+C, V, X, A, Z and Y stay for editing text. Enter, Space,
Delete and the arrows in the lists, and Escape, stay as they are; so does Alt on its own.

A key on its own is easier to hit by accident than one with Ctrl. For the ones that change what
the room hears at once (CUE, the crossfader, MAIN volume, fade out), a key with Ctrl is safer. Tooltips show your keys. Your keys are
kept with your Settings, so a backup carries them, even to a computer with another system.

**By touch:** everything works by finger. In the song list, swipe sideways (toward the queue and
decks) to drag a song, up and down to scroll; press and hold to pick one up and drag it anywhere,
or lift without moving for its menu. In the queue, drag by the ⋮⋮ grip. Faders move by as much as
your finger does, so a slightly missed cap never jumps.
