#!/bin/sh
# Fetches the small dataset the first experiments run on. The bigger playlist
# dataset cannot be fetched here: its terms have to be accepted on the challenge
# page first, so see README.md.
set -eu

here=$(cd "$(dirname "$0")" && pwd)
target="$here/datasets/hetrec2011-lastfm-2k"
mkdir -p "$here/datasets"
cd "$here/datasets"

if [ -f "$target/user_artists.dat" ]; then
  echo "hetrec2011-lastfm-2k is already here."
else
  echo "==> Downloading hetrec2011-lastfm-2k (2.5 MB)"
  curl -fsSLO https://files.grouplens.org/datasets/hetrec2011/hetrec2011-lastfm-2k.zip
  # The archive has no top folder of its own, so unpack it into one.
  unzip -q hetrec2011-lastfm-2k.zip -d "$target"
  rm -f hetrec2011-lastfm-2k.zip
fi

echo "==> Files:"
ls -1 "$target"
