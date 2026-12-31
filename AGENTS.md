# AGENTS.md

How to work on GZJam: for people and for coding agents (Claude Code, Codex, Copilot and the like).
It holds what the code and the other docs don't say: the goals, the rules that aren't obvious, and
the way changes are made here. Where another doc already covers something, this page points to it.

## What GZJam is

A free DJ app for social dance nights: swing, West Coast, blues, ballroom and more. **Simple,
intuitive and useful.** These DJs play whole songs and choose for the floor; they don't beatmix.
The bar for 1.0 was "a reliable night", not feature parity with club DJ software.

- **Free, forever.** No sales, no ads, no paid tier, no paid code signing (packages stay unsigned,
  with first-launch steps in the README).
- **Windows, macOS (12 and later) and Linux.** Every feature works on all three, and by touch.
- **Club-DJ features** (MIDI controllers, effects, sync, beatmatching) default to "decided
  against" or "later" unless the maintainer asks for them. Weigh every request against "simple".
- The maintainer, [@GemZombie](https://github.com/GemZombie), decides what goes in. Talk first
  (an issue) before anything big.

**GZCrate** is the companion app, in the same repo and the same downloads (#76, label
`companion`). GZJam is for preparing and playing; GZCrate is the workshop for the collection:
bulk tagging, renaming and filing files (#332), CD ripping (#41), cleaned copies of recordings
(#275). When a feature rewrites many files, runs for minutes, or needs a dense power-user screen,
it belongs in GZCrate, not GZJam. GZCrate protects GZJam's library above all: it refuses a
library of another version, saves only while GZJam is closed, and plays nothing while GZJam is open. With
GZJam closed its players may use the main output (#593); they stop and let it go the moment GZJam opens.

## The rule above the others: no stutters, ever

Music that stutters in front of a dance floor is the worst thing GZJam can do; a DJ who hears one
will drop the app. Ask of every change to audio, UI or library code: **can this delay the audio
thread?**

- The audio path never waits on the UI, the garbage collector or the disk.
- BASS's audio thread runs no .NET: volume, mono, limiter, meters and jumps are native code in
  `native/gzjam_dsp.c` (libraries committed in `lib/bass/<rid>`, rebuilt by the Native workflow).
  Never add a managed `DSPPROC` or mixtime `SYNCPROC`.
- Native state must not be read after it's freed: keep a copy of settings in .NET.
- Heavy batch work (many files, long jobs) goes out of the playing process, which is one reason
  GZCrate exists.

## Repository map

| Path | What |
|---|---|
| `src/GZJam.App` | The DJ app: Avalonia views, view models, settings, input |
| `src/GZJam.Audio` | Playback, mixing, outputs, analysis (BPM, loudness, waveforms), via BASS |
| `src/GZJam.Library` | The SQLite library, scanning, tags, playlists, servers, imports |
| `src/GZJam.UI` | The shared look (palette, styles, controls) for GZJam and GZCrate |
| `src/GZCrate.App` | The companion tag editor |
| `src/Version.props` | The one version both apps share |
| `native/` | `gzjam_dsp.c`, the native DSP on BASS's audio thread |
| `lib/bass/` | BASS libraries per platform; `Bass.targets` must be imported by each app csproj; `rip/` is GZCrate's (CDs, FLAC and MP3 encoders) |
| `tests/` | xUnit v3 tests; `GZJam.App.Tests` drives real windows headless |
| `tools/test.cs` | The full test run, split across processes |
| `docs/` | GUIDE (for DJs), FEATURES (the spec and why), RELEASING, TESTING, mockups |

Stack: C# on .NET 10, Avalonia 12, CommunityToolkit.Mvvm, BASS through ManagedBass, SQLite with
FTS5 (Microsoft.Data.Sqlite), TagLib#. Don't re-argue the stack.

## Build and test

```sh
# Build the way CI does: any warning fails it (local Debug builds only warn).
dotnet build GZJam.slnx -c Release -p:TreatWarningsAsErrors=true

# The full suite, about 5 minutes. Never `dotnet test --solution` for a full run (~25 minutes).
dotnet run tools/test.cs

# While coding: only the classes near the change.
dotnet test --project tests/GZJam.App.Tests --no-build -- --filter-class GZJam.App.Tests.<Class>
```

- Run both the Release build and `tools/test.cs` before every push: the test run alone doesn't
  catch warnings-as-errors (nullable warnings, xUnit1051 and xUnit1031 analyzers).
- **Local first.** CI runs on pull requests (Linux and Windows), on main once merged (macOS) and by hand; don't trigger GitHub runs after every
  change. It shares the tests between three machines on each system (`tests.yml`, `--part`). A full Release workflow run is for releases and for risky changes (packaging, native
  libraries, OS-specific code).
- A test that fails only in the parallel run: run its class alone before blaming the change.
- `tools/test.cs` stops a group of tests that says nothing for five minutes and names the test it was on;
  on a Mac, what its threads were doing is in the `.threads.txt` beside its log (#531).
- A running GZJam holds the sound output, so about a dozen audio tests fail with "in use by
  another program". Close GZJam before a full run.
- To try a build without touching your own library, set `GZJAM_DATA_DIR` to an empty folder.
  To run a Release build while still building, start it from a copy of `bin/Release/net10.0`:
  starting it in place locks the DLLs.
- Never test against, or write to, a real music collection except read-only.
- Hands-on testing on real hardware: [docs/TESTING.md](docs/TESTING.md).

## How work flows

- **Every feature, bug and test task is a GitHub issue.** Check for one before starting, and close
  it from the commit or PR with `Fixes #N`. Feedback from DJs becomes one issue per item, in plain
  words. Don't @-mention people unless asked.
- **Branches:** a short-lived branch per issue, a pull request to `main`, squash merge. No
  `develop`. A `release/x.y` branch only when a fix must ship while main holds unreleased features.
- **Each pull request** carries, as well as the code:
  - its entry under `## Unreleased` in [CHANGELOG.md](CHANGELOG.md): what a DJ would notice, one
    bullet level deep (the release notes tool runs nested bullets together);
  - its line in [ROADMAP.md](ROADMAP.md)'s *Finished, coming in the next release*;
  - updates to [docs/GUIDE.md](docs/GUIDE.md) and [docs/FEATURES.md](docs/FEATURES.md) where the
    change shows;
  - `Fixes #N`.
- ROADMAP.md is the page shared with DJs, so keep it current. Roadmap-only and release-day doc
  edits may go straight to main; code always goes by pull request.
- **Versions:** patch = fixes only; minor = any feature, however small; major = a break (a library
  older versions can't open, a dropped system). Say which number a release gets and why before
  tagging. **A tag never moves and is never reused**, not even for a draft.
- **Betas** (`vX.Y.0-beta.N`, prereleases) for anything that changes sound, packaging, the
  library's format or how a night runs. The update notice skips prereleases.
- The whole release routine: [docs/RELEASING.md](docs/RELEASING.md).

## Design rules

These come from real nights, often from something that went wrong at one.

- **The obvious action must just work** for any control used during a set. Extra protection stays
  optional. Never make press-and-hold the only way to do something (trackpads with tap-to-click
  make holding awkward, and a hint is easy to miss mid-set). Nothing is hover-only.
- **Decks are Deck 1 and Deck 2** (and 3, 4), never A/B: in UI text, code and docs.
- **The crossfader only crossfades the room.** Headphones are chosen per deck with its cue
  button. Never couple cue to the crossfader.
- **Look like hardware, not like a web app.** Faders with ladder lines and metal caps, keys with
  LEDs, LED meters; small corners (4–6 px); color only where it means something (deck colors,
  red = the room / on air, amber = headphones, green = running and levels). No glows, colored
  outlines, pills, purple accents or stock Fluent sliders, toggles and combos in visible UI. New
  controls get this treatment from the start (see `src/GZJam.App/Controls/Fader.cs` and the
  styles in `src/GZJam.UI/Styles`).
- **Touch:** every gesture works by finger. Touch mode mostly swaps sizes
  (`Styles/TouchStyles.axaml`): new controls use those size resources. Drags are in-app
  (`MainWindow.Drag.cs`), not OS drag and drop. Fingers never make a fader jump.
- **Features live where they're used.** Settings is for setup (folders, sign-ins, limits);
  everyday actions belong in the library, the decks or the queue.
- **Links say where they go.** Never put a raw URL beside another link; the URL goes in a tooltip.
- **Visual changes:** show a mockup or screenshots, and check each pass with the maintainer.
  Screenshots come from headless rendering (`CaptureRenderedFrame`), never by driving someone's
  real screen.
- **Music files are the DJ's.** GZJam never changes them without the DJ opting in (Organize
  music, a confirmed move, *Write into the files*); tag edits stay in GZJam's library until the
  DJ chooses to write them. When it does change a file, it does it carefully:
  - it shows what will change before anything does;
  - it changes only that: the tags, never the audio, and other programs' tags left where they are.
    The one exception is cropping an MP3 in GZCrate (#590): asked for each time, nothing encoded again,
    and the file as it was in the bin;
  - it can be undone;
  - it waits and tries again when another program has the file open (`BusyFile`), and says
    plainly why when it can't (a read-only file, say);
  - the library follows any file it moves or renames, so hearts, cues and playlists go along.

## Writing

- **American spelling everywhere:** UI, code, comments, commits, issues, docs (color, gray,
  center, behavior, toward, canceled, labeled, license).
- Plain words for DJs in the UI, GUIDE, CHANGELOG and ROADMAP: what a DJ would notice, not how it
  was built. Simple and confident, not defensive.
- Public text may name the audience: "a free DJ app for social dance nights: swing, West Coast,
  blues, ballroom and more". Don't name individual DJs in the repo.

## The library database

One library (`%LOCALAPPDATA%\GZJam\library.db`, `~/.local/share/GZJam`,
`~/Library/Application Support/GZJam`) is shared by every build on a machine: the installed
release, `dotnet run` from any branch, test builds.

- Schema upgrades **only add** (a new table, a nullable column, a column with a default), so
  `OldestReader` in `LibraryDatabase.cs` stays put and an older GZJam still opens a newer library.
- Raising `OldestReader` (a rename, moved data, a changed meaning) is a big deal: it needs a minor
  release, a beta first, a CHANGELOG note and a warning about going back. Only then warn about
  downgrades.

## Cross-platform

- OS-specific bits (file manager, Ctrl vs Cmd, paths, outputs) go behind small seams; keep the
  engine and view models free of Windows-only APIs (an iPad version may come one day).
- Linux's fonts are wider than Windows'. Leave about 10% slack in layouts, try a bigger font
  locally (`GZJAM_TEST_FONT=Verdana` for GZCrate's tests), and make layout asserts print part widths.
- UI tests pin en-US (`TestCulture.cs`); ICU puts U+202F before AM/PM on Linux and macOS.
- Real-speaker tests skip on CI (`TestMachine.IsCi`): CI's virtual sound devices don't keep time.
- macOS BASS add-ons need `@loader_path` patching (done in `lib/bass/Bass.targets` on a Mac).

## Avalonia 12 and test gotchas

- `DispatcherTimer` doesn't fire in headless tests pumped with `Dispatcher.UIThread.RunJobs()`;
  use `Task.Delay`-based debouncing in view models.
- The app tests start hundreds of windows in one process. A view model that subscribes to a
  process-wide event (`NetworkChange`, `SystemEvents`, a static timer) must unsubscribe in
  `Dispose`, or every closed window leaks. A CI run suddenly twice as slow is the sign.
- In a test, pass `TestContext.Current.CancellationToken` to anything taking a token (xUnit1051),
  and don't block on tasks (xUnit1031).
- `OverlayPopups = true` makes context menus show in `CaptureRenderedFrame` screenshots.
- Drag and drop: `DragDrop.DoDragDropAsync` takes the original `PointerPressedEventArgs`;
  payloads use `DataTransfer` with `DataFormat.CreateInProcessFormat<T>`.
- `ScrollGestureRecognizer` steals the pointer before a short drag; `DragStarter` raises
  `ScrollStartDistance` for that.
- When a real-hardware input bug can't be reproduced, read the activity log (`logs/` beside the
  library) and add an input test in `InputDiagnosticsTests.cs`.

## Licensing

- GZJam's own code is MIT. BASS is used under un4seen's free non-commercial terms, which hold
  only while GZJam makes no money.
- So: **no donate link, button or prompt inside GZJam or GZCrate** (the About page included), and
  **no perks for donors** (features, support, early builds). A Sponsor button and links on GitHub
  and the website are fine. Flag any proposal that crosses this line.
- New third-party libraries need an entry in `THIRD-PARTY-NOTICES.txt` and a license compatible
  with free distribution. LGPL parts (such as LAME in BASSenc_MP3, for ripping) ship as separate,
  replaceable libraries, never statically linked or merged into a single-file exe.
- Anything restoration-like uses local models with permissive licenses only (MIT, Apache, BSD):
  no cloud costs, and no non-commercial models, since DJs are paid for gigs.

## Website

One page at https://gemzombie.github.io/GZJam/, from `site/`, published by
`.github/workflows/pages.yml`. Kept small on purpose: no custom domain, extra pages or SEO work.
