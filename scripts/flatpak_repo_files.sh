#!/usr/bin/env bash
# Copyright © Charlie Howard 2025-2026 All rights reserved

set -euo pipefail

if [ $# -ne 3 ]; then
  echo "Usage: $0 <site-dir> <site-url> <public-key.gpg>" >&2
  exit 1
fi

SITE="$1"
URL="${2%/}/"
KEY=$(base64 -w0 "$3")
APP_ID="io.github.professorshroom.PlutoPriceUpdater"
HOMEPAGE="https://professorshroom.com/projects/PlutoPrice_Updater/"
FLATHUB="https://dl.flathub.org/repo/flathub.flatpakrepo"

mkdir -p "$SITE"
cp "$(dirname "$0")/../packaging/flatpak/app-icon-256.png" "$SITE/icon.png"

cat > "$SITE/PlutoPriceUpdater.flatpakrepo" <<EOF
[Flatpak Repo]
Title=PlutoPrice Updater
Url=${URL}repo/
Homepage=$HOMEPAGE
Comment=Track card collection prices in a spreadsheet
Icon=${URL}icon.png
GPGKey=$KEY
EOF

cat > "$SITE/PlutoPriceUpdater.flatpakref" <<EOF
[Flatpak Ref]
Name=$APP_ID
Branch=master
Title=PlutoPrice Updater
Url=${URL}repo/
SuggestRemoteName=plutopriceupdater
Homepage=$HOMEPAGE
Comment=Track card collection prices in a spreadsheet
Icon=${URL}icon.png
RuntimeRepo=$FLATHUB
IsRuntime=false
GPGKey=$KEY
EOF

cat > "$SITE/PlutoPriceUpdater-beta.flatpakref" <<EOF
[Flatpak Ref]
Name=$APP_ID
Branch=beta
Title=PlutoPrice Updater (beta)
Url=${URL}repo/
SuggestRemoteName=plutopriceupdater
Homepage=$HOMEPAGE
Comment=Track card collection prices in a spreadsheet
Icon=${URL}icon.png
RuntimeRepo=$FLATHUB
IsRuntime=false
GPGKey=$KEY
EOF

cat > "$SITE/index.html" <<EOF
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>PlutoPrice Updater Flatpak repository</title>
<style>
body { font-family: system-ui, sans-serif; max-width: 42rem; margin: 3rem auto; padding: 0 1rem; line-height: 1.5; }
code, pre { background: #f2f2f2; border-radius: 4px; }
pre { padding: .75rem; overflow-x: auto; }
</style>
</head>
<body>
<h1>PlutoPrice Updater for Linux</h1>
<p>This is the Flatpak repository for <a href="$HOMEPAGE">PlutoPrice Updater</a>. Installing from here means you get updates through <code>flatpak update</code>, GNOME Software or Discover, and through the version link in the app.</p>
<p><a href="PlutoPriceUpdater.flatpakref">Install PlutoPrice Updater</a> (opens in your software centre), or run:</p>
<pre>flatpak install --user --from ${URL}PlutoPriceUpdater.flatpakref</pre>
<h2>Betas</h2>
<p>To try betas, <a href="PlutoPriceUpdater-beta.flatpakref">install the beta</a>, or run:</p>
<pre>flatpak install --user --from ${URL}PlutoPriceUpdater-beta.flatpakref</pre>
<p>The beta gets each new beta and each full release. To go back to full releases only, turn off Get beta versions in the app's Settings.</p>
</body>
</html>
EOF
