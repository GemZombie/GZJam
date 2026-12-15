# Contributing to GZJam

Thanks for wanting to help. GZJam aims to stay simple, intuitive and useful, so what goes in is
decided by its maintainer, [@GemZombie](https://github.com/GemZombie).

## Questions and ideas

[Discussions](https://github.com/GemZombie/GZJam/discussions) is the place to ask how to do
something (Q&A), talk an idea over with other DJs (Ideas), or show your setup (Show and tell). New
releases are announced there too. Ideas the maintainer takes up become issues.

On Facebook, [GZJam Support and Development](https://www.facebook.com/groups/2178840716051629/) is the same
kind of place: ask a question, share an idea, and hear about new releases.

## Problems and requests

[Open an issue](https://github.com/GemZombie/GZJam/issues) for something that's wrong, or a clear
request. For a problem, say what you did, what happened and which computer you were on. Attach
the activity log if you can: it's in GZJam's data folder under `logs/` (`%LOCALAPPDATA%\GZJam` on
Windows, `~/.local/share/GZJam` on Linux, `~/Library/Application Support/GZJam` on a Mac).

## Pull requests

- **Talk first.** Open an issue before starting anything big, so you don't spend time on a change
  that doesn't fit.
- **Changes come in by pull request to `main`.** Every pull request needs the maintainer's approval,
  and CI must pass on Windows, macOS and Linux. Workflows from a first-time contributor's fork wait
  for the maintainer to start them.
- **Run the tests** before you send it: `dotnet run tools/test.cs`, after a Release build (see the
  README).
- **Say what a DJ would notice** under *Unreleased* in [CHANGELOG.md](CHANGELOG.md). How releases
  are made from there: [docs/RELEASING.md](docs/RELEASING.md).
- **Keep to what's there:** every feature works on all three systems and by touch, nothing is
  hover-only, and GZJam never changes anyone's music files unless they ask it to. When they do,
  it shows what will change first, changes only that (the tags, never the audio), and can undo it.
- **License:** by sending a pull request you agree your change is published under the
  [MIT license](LICENSE), like the rest of GZJam's own code.

Security problems: please report them privately, from the repository's **Security** tab
(*Report a vulnerability*), not in a public issue.
