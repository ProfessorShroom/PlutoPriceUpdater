#!/usr/bin/env bash
# Copyright © Charlie Howard 2025-2026 All rights reserved

set -euo pipefail

if [ $# -ne 4 ]; then
  echo "Usage: GPG_KEY=<fingerprint> GNUPGHOME=<dir> $0 <version> <site-url> <site-dir> <public-key.gpg>" >&2
  exit 1
fi
: "${GPG_KEY:?GPG_KEY must be set}"
: "${GNUPGHOME:?GNUPGHOME must be set}"

VERSION="${1#v}"
URL="${2%/}/"
SITE="$3"
PUBKEY="$4"
APP_ID="io.github.professorshroom.PlutoPriceUpdater"
ARCH=$(flatpak --default-arch)
MANIFEST="packaging/flatpak/$APP_ID.yml"
REPO="$SITE/repo"
SIGN=(--gpg-sign="$GPG_KEY" --gpg-homedir="$GNUPGHOME")
case "$VERSION" in *b*) BRANCH=beta ;; *) BRANCH=master ;; esac

ref() { echo "app/$APP_ID/$ARCH/$1"; }
newer() {
  python3 -c 'import sys; sys.path.insert(0, "scripts"); from update_xml import parse, rank; a, b = (parse(v) for v in sys.argv[1:]); sys.exit(0 if a and b and rank(a) > rank(b) else 1)' "$1" "$2"
}

rm -rf "$SITE"
mkdir -p "$SITE"
ostree init --mode=archive-z2 --repo="$REPO"

LIVE="$SITE/branches.live"
STATUS=$(curl -s -o "$LIVE" -w '%{http_code}' "${URL}branches.txt?nocache=$(date +%s%N)")
if [ "$STATUS" = 200 ]; then
  echo "Copying the published repository from ${URL}repo/"
  ostree remote add --repo="$REPO" --gpg-import="$PUBKEY" live "${URL}repo/"
  ostree pull --repo="$REPO" --mirror live
  ostree remote delete --repo="$REPO" live
  while read -r branch version commit; do
    [ -n "$branch" ] || continue
    got=$(ostree rev-parse --repo="$REPO" "$(ref "$branch")" 2>/dev/null || true)
    if [ "$got" != "$commit" ]; then
      echo "::error::The published $branch branch ($version) should be commit $commit, but the copy has '${got:-nothing}'. The site may still be updating: re-run this job in a few minutes."
      exit 1
    fi
  done < "$LIVE"
elif [ "$STATUS" = 404 ]; then
  echo "Nothing published yet, starting a new repository."
  : > "$LIVE"
else
  echo "::error::Couldn't read ${URL}branches.txt (HTTP $STATUS), so the published branches can't be kept."
  exit 1
fi

live_version() { awk -v b="$1" '$1 == b { print $2 }' "$LIVE"; }

declare -A VERSIONS
for b in master beta; do
  v=$(live_version "$b")
  if [ -n "$v" ]; then
    VERSIONS[$b]="$v"
  fi
done

echo "Building $VERSION into the $BRANCH branch"
flatpak-builder --force-clean --default-branch="$BRANCH" "${SIGN[@]}" \
  ${FLATPAK_STATE_DIR:+--state-dir="$FLATPAK_STATE_DIR"} \
  --repo="$REPO" "${FLATPAK_BUILD_DIR:-build-dir}" "$MANIFEST"
VERSIONS[$BRANCH]="$VERSION"

if [ "$BRANCH" = master ]; then
  current_beta="${VERSIONS[beta]:-}"
  if [ -z "$current_beta" ] || newer "$VERSION" "$current_beta"; then
    echo "The beta branch gets $VERSION too (it had ${current_beta:-nothing})"
    flatpak build-commit-from "${SIGN[@]}" --no-update-summary --src-ref="$(ref master)" "$REPO" "$(ref beta)"
    VERSIONS[beta]="$VERSION"
  else
    echo "The beta branch keeps $current_beta, which is newer than $VERSION"
  fi
fi

flatpak build-update-repo "${SIGN[@]}" \
  --title="PlutoPrice Updater" \
  --homepage=https://professorshroom.com/projects/PlutoPrice_Updater/ \
  --default-branch=master \
  --prune --prune-depth=0 \
  "$REPO"
rm -rf "${REPO:?}/tmp/"*

: > "$SITE/branches.txt"
for b in master beta; do
  commit=$(ostree rev-parse --repo="$REPO" "$(ref "$b")" 2>/dev/null || true)
  if [ -n "$commit" ]; then
    echo "$b ${VERSIONS[$b]} $commit" >> "$SITE/branches.txt"
  fi
done
rm -f "$LIVE"
cat "$SITE/branches.txt"

bash scripts/flatpak_repo_files.sh "$SITE" "$URL" "$PUBKEY"
