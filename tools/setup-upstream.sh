#!/usr/bin/env bash
# Build the patched upstream tree: pinned clone -> patches -> overlay -> generated items.
# Usage: tools/setup-upstream.sh [DEST]   (default: ./.upstream)
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DEST="${1:-$ROOT/.upstream}"
# shellcheck disable=SC1091
source "$ROOT/UPSTREAM"

rm -rf "$DEST"
git -c core.autocrlf=false clone --quiet --depth 1 --branch "$UPSTREAM_TAG" "$UPSTREAM_REPO" "$DEST"
got="$(git -C "$DEST" rev-parse HEAD)"
if [ "$got" != "$UPSTREAM_SHA" ]; then
  echo "error: tag $UPSTREAM_TAG is at $got but UPSTREAM pins $UPSTREAM_SHA" >&2
  exit 1
fi

git -C "$DEST" config core.autocrlf false
git -C "$DEST" config user.name "rschat"
git -C "$DEST" config user.email "ci@invalid"
git -C "$DEST" checkout --quiet -b rschat

shopt -s nullglob
patches=("$ROOT"/patches/*.patch)
if [ "${#patches[@]}" -gt 0 ]; then
  git -C "$DEST" am --3way --quiet "${patches[@]}"
fi

cp -R "$ROOT/overlay/." "$DEST/"
python3 "$ROOT/tools/gen_headless.py" "$DEST"
echo "ready: $DEST (upstream $UPSTREAM_TAG + ${#patches[@]} patch(es) + overlay)"
