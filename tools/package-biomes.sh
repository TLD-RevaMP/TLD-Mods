#!/usr/bin/env bash
# Biomes' release zip: dist/Biomes-<version>.zip with BepInEx/plugins/Biomes/{Biomes.dll, CREDITS.md}; the two data files
# built outside git go inside the DLL (RevaMP's Mods list installs one file per mod).
#   tools/package-biomes.sh --art <Biomes.art> --shaders <Biomes.shaders> [--game DIR] [--mp-api TLDRevamp.Multiplayer.dll]
# Biomes.art: mods/Biomes/Tools/packart.py from the tree packs (CREDITS.md). Biomes.shaders: the Unity build of
# mods/Biomes/Shaders (mods/Biomes/Tools/shaders/README.md). The build needs RevaMP's TLDRevamp.Multiplayer.dll with the
# Terrain API (--mp-api, or the game folder's). Prints the zip, the DLL's approved line and each data file's SHA-256.
set -euo pipefail
cd "$(dirname "$0")/.."
art= shaders= pass=()
while [ $# -gt 0 ]; do
  case "$1" in
    --art) art=$2; shift 2;;
    --shaders) shaders=$2; shift 2;;
    --game|--mp-api) pass+=("$1" "$2"); shift 2;;
    *) echo "unknown argument $1"; exit 2;;
  esac
done
[ -f "$art" ] || { echo "no Biomes.art given (--art); build it with mods/Biomes/Tools/packart.py"; exit 2; }
[ -f "$shaders" ] || { echo "no Biomes.shaders given (--shaders); see mods/Biomes/Tools/shaders/README.md"; exit 2; }
[ "$(basename "$art")" = Biomes.art ] || { echo "--art must be a file named Biomes.art"; exit 2; }
[ "$(basename "$shaders")" = Biomes.shaders ] || { echo "--shaders must be a file named Biomes.shaders"; exit 2; }
python3 -I tools/package.py Biomes "${pass[@]}" --prop "BiomesArt=$(realpath "$art")" --prop "BiomesShaders=$(realpath "$shaders")"
sha256sum "$art" "$shaders" | sed 's|  .*/| |'
