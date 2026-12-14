#!/usr/bin/env bash
# Installs GZJam for the current user: the program in ~/.local/opt/gzjam, a `gzjam` command in
# ~/.local/bin and a launcher entry; GZCrate (#76) beside it, with a `gzcrate` command and entry. Run from the unpacked folder:   ./install.sh
# Remove it again with:                                              ./install.sh --uninstall
# Neither touches settings (~/.config/GZJam), the library database (~/.local/share/GZJam) or music.
set -euo pipefail

prefix="${XDG_DATA_HOME:-$HOME/.local/share}"
dest="$HOME/.local/opt/gzjam"
bin="$HOME/.local/bin/gzjam"
desktop="$prefix/applications/gzjam.desktop"
icon="$prefix/icons/hicolor/256x256/apps/gzjam.png"
crate_bin="$HOME/.local/bin/gzcrate"
crate_desktop="$prefix/applications/gzcrate.desktop"
crate_icon="$prefix/icons/hicolor/256x256/apps/gzcrate.png"

if [[ "${1:-}" == "--uninstall" ]]; then
  rm -rf "$dest"
  rm -f "$bin" "$desktop" "$icon" "$crate_bin" "$crate_desktop" "$crate_icon"
  echo "GZJam removed. Settings and the library database were kept."
  exit 0
fi

here="$(cd "$(dirname "$0")" && pwd)"
if [[ ! -x "$here/GZJam" ]]; then
  echo "Run install.sh from the unpacked GZJam folder." >&2
  exit 1
fi
if [[ "$here" == "$dest" ]]; then
  echo "This is the installed copy; run install.sh from a newly unpacked folder." >&2
  exit 1
fi

rm -rf "$dest"
mkdir -p "$dest" "$(dirname "$bin")" "$(dirname "$desktop")" "$(dirname "$icon")"
cp -R "$here"/. "$dest/"
ln -sf "$dest/GZJam" "$bin"
cp "$here/gzjam.png" "$icon"
sed "s|^Exec=.*|Exec=$dest/GZJam %F|" "$here/gzjam.desktop" > "$desktop"
if [[ -x "$here/GZCrate" ]]; then
  ln -sf "$dest/GZCrate" "$crate_bin"
  cp "$here/gzcrate.png" "$crate_icon"
  sed "s|^Exec=.*|Exec=$dest/GZCrate|" "$here/gzcrate.desktop" > "$crate_desktop"
else
  rm -f "$crate_bin" "$crate_desktop" "$crate_icon"
fi
command -v update-desktop-database > /dev/null && update-desktop-database "$(dirname "$desktop")" || true

echo "GZJam installed in $dest."
echo "Start it from your launcher, or run: gzjam   (if ~/.local/bin is on your PATH)"
if [[ -x "$here/GZCrate" ]]; then
  echo "GZCrate too: from your launcher, or run: gzcrate"
fi
