#!/usr/bin/env bash
# Regenerates Deep Water's NPC assets from the studio generators.
#
#   BadCharacters -> assets/generated/crew/     (humanoid crew, Unity-Humanoid rig)
#   BadZoo        -> assets/generated/animals/  (Haddock the ship's cat, and friends)
#
# Same seeds in, same GLBs out. Generator checkouts live in .cache/ (git-ignored).
# Usage: tools/assets/generate.sh [--crew-count N] [--crew-seed S] [--style realistic]
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
CACHE="$ROOT/.cache"
CREW_OUT="$ROOT/assets/generated/crew"
ANIMAL_OUT="$ROOT/assets/generated/animals"

CREW_COUNT=5
CREW_SEED=11
CREW_STYLE=realistic
HADDOCK_SEED=7   # BadZoo cat seed 7: orange tabby, green eyes. Born "Marmalade". Now Haddock.

while [[ $# -gt 0 ]]; do
  case "$1" in
    --crew-count) CREW_COUNT="$2"; shift 2 ;;
    --crew-seed)  CREW_SEED="$2"; shift 2 ;;
    --style)      CREW_STYLE="$2"; shift 2 ;;
    *) echo "unknown option $1" >&2; exit 1 ;;
  esac
done

# Clips the crew need aboard. Keep this list short: every clip costs file size.
CREW_CLIPS="Idle,Walk,Run,LadderUp,LadderDown,OpenDoor,CloseDoor,SitIdle,SitType,SitEat,SitDrink,Talk,Wave,Drink,Hammer,Weld,FishCast,DropAnchor,RaiseAnchor,Sleep"

fetch() { # fetch <repo> <dir>
  local repo="$1" dir="$CACHE/$2"
  if [[ -d "$dir/.git" ]]; then
    git -C "$dir" pull --ff-only --quiet
  else
    mkdir -p "$CACHE"
    GIT_LFS_SKIP_SMUDGE=1 git clone --quiet --depth 1 "https://github.com/badsadcode/$repo" "$dir"
  fi
  (cd "$dir" && git submodule update --init --depth 1 --quiet && npm ci --silent)
}

echo "== BadCharacters: crew"
fetch BadCharacters badcharacters
rm -rf "$CREW_OUT" && mkdir -p "$CREW_OUT"
(cd "$CACHE/badcharacters" && npm run -s cli -- batch \
  --count "$CREW_COUNT" --seed "$CREW_SEED" --style "$CREW_STYLE" \
  --faction-file "$ROOT/tools/assets/merchant_crew.badfaction.json" \
  --clips "$CREW_CLIPS" --lods --recipes --out "$CREW_OUT")

echo "== BadZoo: Haddock"
fetch BadZoo badzoo
mkdir -p "$ANIMAL_OUT"
TMP="$(mktemp -d)"
(cd "$CACHE/badzoo" && npm run -s cli -- export cat "$HADDOCK_SEED" "$TMP")
mv "$TMP/cat_${HADDOCK_SEED}.glb" "$ANIMAL_OUT/haddock.glb"
mv "$TMP/cat_${HADDOCK_SEED}.badzoo.json" "$ANIMAL_OUT/haddock.badzoo.json"
rm -rf "$TMP"

echo "Done. Open the project in Godot to (re)import the GLBs."
