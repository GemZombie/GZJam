#!/usr/bin/env bash
# Wraps macOS publish folders in GZJam.app (and GZCrate.app, #76) and a disk image. Runs on macOS
# (codesign, hdiutil).
#   packaging/macos/package.sh <publish folder> <version> <arch: arm64|x64> <output folder> [<GZCrate publish folder>]
#
# The apps are signed ad hoc only (Apple Silicon won't run unsigned code at all). Without an Apple
# Developer ID and notarization, macOS asks for confirmation the first time each is opened.
# GZCrate.app is a whole app of its own beside GZJam.app (a Mac app is one folder), so the .NET
# runtime and the libraries are in both, and the disk image is about twice the size.
set -euo pipefail

publish="$1"
version="$2"
arch="$3"
out="$4"
crate_publish="${5:-}"

here="$(cd "$(dirname "$0")" && pwd)"
short_version="${version%%-*}"   # 1.2.0-beta.3 -> 1.2.0: CFBundleShortVersionString is numbers only
stage="$(mktemp -d)"
mkdir -p "$out"

# make_app <name> <publish folder> <Info.plist>: <name>.app in the stage, signed
make_app() {
  local name="$1" from="$2" plist="$3"
  local app="$stage/$name.app"
  mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
  cp -R "$from"/. "$app/Contents/MacOS/"
  sed -e "s/@SHORT_VERSION@/$short_version/" -e "s/@VERSION@/$version/" "$plist" > "$app/Contents/Info.plist"
  cp "$here/$name.icns" "$app/Contents/Resources/"
  chmod +x "$app/Contents/MacOS/$name"

  # Sign every file inside, then the bundle (the way Avalonia's macOS guide does it). The main
  # executable is left to the bundle's signing: signed alone, it's checked as the whole app, and
  # fails on any file not signed yet. A file's own signature (.NET's are Microsoft's) is taken off
  # first: since the December 2026 runner image, replacing it fails on some of them ("timestamps
  # differ by 182 seconds").
  find "$app/Contents/MacOS" -type f ! -path "$app/Contents/MacOS/$name" -print0 | while IFS= read -r -d '' f; do
    codesign --remove-signature "$f" 2>/dev/null || true
    codesign --force --sign - "$f"
  done
  codesign --force --sign - "$app"
  codesign --verify --verbose "$app"
}

make_app GZJam "$publish" "$here/Info.plist"
if [[ -n "$crate_publish" ]]; then
  make_app GZCrate "$crate_publish" "$here/GZCrate-Info.plist"
fi

ln -s /Applications "$stage/Applications"
hdiutil create -volname "GZJam $version" -srcfolder "$stage" -ov -format UDZO \
  "$out/GZJam-$version-macos-$arch.dmg"
rm -rf "$stage"
