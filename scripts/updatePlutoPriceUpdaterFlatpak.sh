#!/bin/bash
# Copyright © Charlie Howard 2025-2026 All rights reserved

APP_ID="io.github.professorshroom.PlutoPriceUpdater"
OLD_APP_ID="io.github.professorshroom.CardmarketPriceUpdater"
SITE="${PLUTOPRICE_FLATPAK_SITE:-https://flatpak.professorshroom.com/}"
OLD_REPO_URL="https://plutopriceupdaterflatpak.professorshroom.com/repo/"
SITE="${SITE%/}/"
REPO_URL="${SITE}repo/"
OLD_INSTALL_DIR="$HOME/.local/share/CardmarketPriceUpdater"
OLD_VERSION_DIR="$HOME/.local/share/PlutoPriceUpdater"

REF_FILE="PlutoPriceUpdater.flatpakref"
CHANNEL="full releases"
if [ "${1:-}" = "--beta" ]; then
  REF_FILE="PlutoPriceUpdater-beta.flatpakref"
  CHANNEL="betas"
fi

TMP_DIR=$(mktemp -d)
trap 'rm -rf "$TMP_DIR"' EXIT

connect() {
  local origin="$1" line url options
  line=$(flatpak remotes --user --show-disabled --columns=name,url,options | awk -F'\t' -v o="$origin" '$1 == o')
  url=$(printf '%s' "$line" | cut -f2)
  options=$(printf '%s' "$line" | cut -f3)
  if [ -n "$url" ] && [ "${url%/}" != "${OLD_REPO_URL%/}" ] && { [ "${url%/}" != "${REPO_URL%/}" ] || ! printf '%s' "$options" | grep -qE 'no-gpg-verify|disabled'; }; then
    return 0
  fi
  echo "Connecting PlutoPrice Updater to the ProfessorShroom Flatpak repository, so it can update itself from now on..."
  if [ ! -s "$TMP_DIR/key.gpg" ]; then
    if ! curl -fsL "${SITE}professorshroom.flatpakrepo" -o "$TMP_DIR/repo.flatpakrepo"; then
      echo "Couldn't download the repository details (network issue?)." >&2
      exit 1
    fi
    sed -n 's/^GPGKey=//p' "$TMP_DIR/repo.flatpakrepo" | base64 -d > "$TMP_DIR/key.gpg"
    if [ ! -s "$TMP_DIR/key.gpg" ]; then
      echo "The repository details have no signing key." >&2
      exit 1
    fi
  fi
  flatpak remote-modify --user --enable --url="$REPO_URL" --gpg-import="$TMP_DIR/key.gpg" --gpg-verify "$origin" || exit 1
}

INSTALLED=$(flatpak list --user --app --columns=application,branch,origin | awk -F'\t' -v a="$APP_ID" '$1 == a')
if [ -n "$INSTALLED" ]; then
  for origin in $(printf '%s\n' "$INSTALLED" | cut -f3 | sort -u); do
    connect "$origin"
  done

  BEFORE=$(flatpak list --user --app --columns=application,branch,active | awk -F'\t' -v a="$APP_ID" '$1 == a')
  flatpak update --user --assumeyes --noninteractive "$APP_ID" || { echo "Update failed." >&2; exit 1; }
  if [ "$(flatpak list --user --app --columns=application,branch,active | awk -F'\t' -v a="$APP_ID" '$1 == a')" = "$BEFORE" ]; then
    echo "PlutoPrice Updater is already up to date."
  else
    echo "Update complete!"
  fi

  if [ "$CHANNEL" = "betas" ] && ! printf '%s\n' "$INSTALLED" | cut -f2 | grep -qx beta; then
    echo "Switching to betas..."
    flatpak install --user --assumeyes --noninteractive --from "${SITE}${REF_FILE}" || { echo "Install failed." >&2; exit 1; }
    for branch in $(printf '%s\n' "$INSTALLED" | cut -f2); do
      [ "$branch" = beta ] || flatpak uninstall --user --assumeyes --noninteractive "$APP_ID//$branch" >/dev/null
    done
    echo "You're on betas now. To go back to full releases, turn off Get beta versions in the app's Settings."
  fi
else
  echo "Installing PlutoPrice Updater ($CHANNEL)..."
  flatpak install --user --assumeyes --noninteractive --from "${SITE}${REF_FILE}" || { echo "Install failed." >&2; exit 1; }
  echo "Installed! Open it from your app menu, or run: flatpak run $APP_ID"
fi

OLD_DATA="$HOME/.var/app/$OLD_APP_ID"
NEW_DATA="$HOME/.var/app/$APP_ID"
if [ -d "$OLD_DATA" ] && [ ! -e "$NEW_DATA/config" ]; then
  mkdir -p "$NEW_DATA"
  for dir in config data cache; do
    [ -d "$OLD_DATA/$dir" ] && cp -a "$OLD_DATA/$dir" "$NEW_DATA/"
  done
  echo "Copied your settings from the old app."
fi
if flatpak info --user "$OLD_APP_ID" >/dev/null 2>&1; then
  flatpak uninstall --user --assumeyes "$OLD_APP_ID" >/dev/null 2>&1 \
    && echo "Removed the old Cardmarket Price Updater app."
fi

rm -f "$OLD_VERSION_DIR/flatpak-version.txt"
rmdir "$OLD_VERSION_DIR" 2>/dev/null
rm -rf "$OLD_INSTALL_DIR"
