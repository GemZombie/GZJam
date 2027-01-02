#!/usr/bin/env bash
# Packs a Linux publish folder (GZJam, and GZCrate beside it, #76) into a tarball with desktop
# entries and a per-user installer, and
# into a .deb, an .rpm and an Arch package (#249), made by nFPM (nfpm.yaml) if it's installed.
#   packaging/linux/package.sh <publish folder> <version> <output folder> [linux-x64|linux-arm64]
# The last says what the publish folder was built for (linux-x64 if left out): linux-arm64 is for
# 64-bit ARM, such as a Raspberry Pi 5 (#617).
# GZJAM_PACKAGES=required (as the release workflow sets it) fails without nFPM, rather than
# making the tarball alone.
set -euo pipefail

publish="$1"
version="$2"
out="$(mkdir -p "$3" && cd "$3" && pwd)"

here="$(cd "$(dirname "$0")" && pwd)"
root="$here/../.."
rid="${4:-linux-x64}"
case "$rid" in
  linux-x64) arch=amd64 ;;
  linux-arm64) arch=arm64 ;;
  *) echo "No packages for $rid" >&2; exit 1 ;;
esac

name="GZJam-$version-$rid"
stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT

mkdir -p "$stage/$name"
cp -R "$publish"/. "$stage/$name/"
cp "$here/install.sh" "$here/gzjam.desktop" "$stage/$name/"
cp "$root/src/GZJam.App/Assets/gzjam.png" "$stage/$name/"
chmod +x "$stage/$name/GZJam" "$stage/$name/install.sh"
if [[ -f "$publish/GZCrate" ]]; then
  cp "$here/gzcrate.desktop" "$root/src/GZCrate.App/Assets/gzcrate.png" "$stage/$name/"
  chmod +x "$stage/$name/GZCrate"
fi

tar -C "$stage" -czf "$out/$name.tar.gz" "$name"

if ! command -v nfpm > /dev/null; then
  if [[ "${GZJAM_PACKAGES:-}" == "required" ]]; then
    echo "nfpm isn't installed: it makes the .deb, .rpm and Arch package" >&2
    exit 1
  fi
  echo "nfpm isn't installed: made the tarball only"
  exit 0
fi

# The packages' files: the programs, launcher entries that run the `gzjam` and `gzcrate`
# commands, the icons and the license
pkg="$stage/pkg"
mkdir -p "$pkg"
cp -R "$publish"/. "$pkg/app/"
chmod +x "$pkg/app/GZJam"
sed "s|^Exec=.*|Exec=/usr/bin/gzjam %F|" "$here/gzjam.desktop" > "$pkg/gzjam.desktop"
cp "$root/src/GZJam.App/Assets/gzjam.png" "$pkg/"
if [[ ! -f "$pkg/app/GZCrate" ]]; then
  echo "GZCrate isn't in $publish: publish src/GZCrate.App into the same folder first" >&2
  exit 1
fi
chmod +x "$pkg/app/GZCrate"
sed "s|^Exec=.*|Exec=/usr/bin/gzcrate|" "$here/gzcrate.desktop" > "$pkg/gzcrate.desktop"
cp "$root/src/GZCrate.App/Assets/gzcrate.png" "$pkg/"
cp "$root/LICENSE" "$pkg/"

# A pre-release (1.0.0-beta.2) becomes 1.0.0~beta.2 in the .deb and .rpm, which sorts before
# 1.0.0. nFPM leaves it out of the Arch package (1.0.0-1, the same as the release), and Arch
# versions can't have a "-", so the Arch package gets 1.0.0beta.2: pacman sorts that before
# 1.0.0 too.
for packager in deb rpm archlinux; do
  pkgversion="$version"
  case "$packager" in
    deb) file="$name.deb" ;;
    rpm) file="$name.rpm" ;;
    archlinux) file="$name.pkg.tar.zst"; pkgversion="${version/-/}" ;;
  esac
  (cd "$pkg" && VERSION="$pkgversion" ARCH="$arch" nfpm package --config "$here/nfpm.yaml" --packager "$packager" \
    --target "$out/$file")
done
