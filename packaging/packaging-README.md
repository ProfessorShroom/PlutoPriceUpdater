# Building & Packaging

## Windows

```
dotnet publish src/Avalonia/PlutoPrice-Updater.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```
Output: `src/Avalonia/bin/Release/net10.0/win-x64/publish/PlutoPrice-Updater.exe`

### Installer

`packaging/windows/PlutoPriceUpdater.iss` is an [Inno Setup](https://jrsoftware.org/isinfo.php) script that wraps that exe in `PlutoPriceUpdater-Setup.exe`. Build it on Windows with:
```
ISCC /DAppVersion=x.x.x.x /DSourceExe=C:\full\path\to\PlutoPrice-Updater.exe packaging\windows\PlutoPriceUpdater.iss
```
Output: `installer-output/PlutoPriceUpdater-Setup.exe`

It installs per-user into `%LocalAppData%\Programs\PlutoPrice Updater` (no admin prompt). Never change the `AppId` in the script, because that's how a new setup finds an existing install and upgrades it.

`release-windows.yml` attaches both `PlutoPriceUpdater-Setup.exe` and the portable `PlutoPriceUpdater.exe` to each release. `release-template.yml` attaches `Template.ods`, plus a `Template.xlsx` converted from it by LibreOffice.

### Updating

`update.xml`'s `<url>` points at the installer and `<portableUrl>` at the portable exe. `scripts/update_xml.py` sets both, so they only change once a release has the files. An installed copy (one with `unins000.exe` beside it) downloads the setup and runs it with `/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RELAUNCH=1`. That closes the app, installs over it and reopens it. A portable copy opens `<portableUrl>` instead. Versions from before the installer only read `<url>`, so their download link moves them onto the installer.

Betas have their own file, `update-beta.xml`, with the full beta version (`5.2.0.0b3`) and links to that beta's own tag, because `releases/latest` never points at a prerelease. A full release only reads `update.xml`, so it's never offered a beta. A beta reads both and offers whichever is newer, and a full release counts as newer than any beta of the same version (`5.2.0.0b3` < `5.2.0.0`). So betas update to the next beta or to the full release, and leave the beta channel once they're on a full release. `scripts/update_xml.py` sets whichever file the tag is for, creating `update-beta.xml` on the first beta. 5.2.0.0b1 and b2 came before this and only read `update.xml`, so they only update to full releases.

Update checking no longer uses AutoUpdater.NET.Official - that package depends
on System.Windows.Forms, which forces the whole project onto the
`net10.0-windows` target framework and makes a Linux build impossible.
Instead, `Core/UpdateChecker.cs` is a small dependency-free class that reads
the same `update.xml` (now at the repo root) format over plain HTTP and
compares versions. `release-windows.yml` sets the version in `update.xml` on `main` once
the new files have been uploaded, so it does not need to be bumped by hand.

## macOS

`packaging/macos/build-app.sh <osx-arm64|osx-x64> [output-dir]` runs on a Mac. It publishes the app unbundled (`-p:PublishSingleFile=false`, so every native library can be signed), builds `PlutoPrice Updater.app` with `packaging/macos/Info.plist` and an `AppIcon.icns` made from `src/Avalonia/Assets/app-icon.png`, signs it and zips it with `ditto` as `PlutoPriceUpdater-macOS-arm64.zip` or `-x64.zip`. The app needs macOS 14 or later (`LSMinimumSystemVersion`).

Signing:
- **No secrets:** every Mach-O file and then the bundle get an ad-hoc signature (`codesign --sign -`). Apple Silicon won't run unsigned code, and an ad-hoc signature also stops macOS calling the downloaded app "damaged". Users still see Gatekeeper's "not opened" warning once and use **Open Anyway** in Privacy & Security.
- **Developer ID:** set the repository secrets `MACOS_CERTIFICATE` (the Developer ID Application certificate as a base64 .p12), `MACOS_CERTIFICATE_PASSWORD` and `MACOS_SIGNING_IDENTITY` (e.g. `Developer ID Application: Name (TEAMID)`). The workflow imports the certificate into a temporary keychain and signs with the hardened runtime, a timestamp and `packaging/macos/entitlements.plist` (JIT and unsigned executable memory for .NET, library validation off for the bundled native libraries).
- **Notarisation:** also set `APPLE_ID`, `APPLE_TEAM_ID` and `APPLE_APP_PASSWORD` (an app-specific password). The zip is sent to `notarytool`, the ticket is stapled to the app and it's zipped again, so it opens with no warning at all.

`release-macos.yml` builds both architectures on `macos-latest`. Run it by hand (Actions → Release macOS Build) to get the zips as workflow artifacts without releasing anything. On a version tag, `release-windows.yml` calls it after the Windows build, and it uploads both zips to the release with `gh release upload`.

### Updating

`update.xml` has `<macArm64Url>` and `<macX64Url>`. `scripts/update_xml.py --mac` writes them, and the release workflow only passes `--mac` when the macOS build succeeded, so a failed Mac build never points Macs at a missing file. Windows copies ignore them.

A copy running from inside a `.app` checks for updates like the Windows installer does. Clicking the version link downloads the zip for the Mac's architecture into a hidden folder next to the app, unpacks it with `ditto`, checks it with `codesign --verify --deep --strict`, then starts a small shell script and quits. The script waits for the app to exit, swaps the new app in (putting the old one back if the move fails), and reopens it. Files the app downloads itself don't get the quarantine flag, so updates don't trigger Gatekeeper. If the app's folder isn't writable, it says so and the link opens the download instead. The crash log goes to the config folder on a Mac, because writing inside the `.app` would break its signature.

## Linux (raw binary, no packaging)

```
dotnet publish src/Avalonia/PlutoPrice-Updater.App.csproj -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true
```
Output: `src/Avalonia/bin/Release/net10.0/linux-x64/publish/`

This runs directly on Ubuntu, Fedora, or any other x86_64 distro with the usual GUI libraries present (X11 or Wayland, plus the standard font/graphics stack most desktops already have). No .NET install required - it's self-contained.

## Linux (Flatpak - recommended distribution method)

Flatpak covers Ubuntu, Fedora and every other distro from one build. Releases are published two ways:

- a signed Flatpak repository at https://plutopriceupdaterflatpak.professorshroom.com/ (`repo/`, plus `PlutoPriceUpdater.flatpakref`, `PlutoPriceUpdater-beta.flatpakref`, `PlutoPriceUpdater.flatpakrepo`, `branches.txt` and an index page), served by this repository's GitHub Pages with the custom domain `plutopriceupdaterflatpak.professorshroom.com`. That's a DNS-only CNAME in Cloudflare pointing to `professorshroom.github.io`. The website itself (professorshroom.com) is a separate Cloudflare Pages site and isn't involved; Cloudflare Pages couldn't host the repository anyway, because it limits files to 25 MiB and the app is one ~52 MB object.
- `PlutoPriceUpdater.flatpak` on each GitHub release, built with `--repo-url` and the signing key, so a copy installed from it is connected to the repository and updates from it.

The manifest is `packaging/flatpak/io.github.professorshroom.PlutoPriceUpdater.yml`. CI and local builds both use it.

### Building locally

`scripts/build-flatpak.sh` publishes the linux-x64 build into `packaging/flatpak/publish-linux-x64`, builds the Flatpak, installs it for your user and runs it. Note that installing a local build changes the app's origin, so that copy won't update from the repository until you reinstall it from the `.flatpakref` (or run `scripts/updatePlutoPriceUpdaterFlatpak.sh`, which reconnects a copy whose origin has no URL).

By hand:

```
dotnet publish src/Avalonia/PlutoPrice-Updater.App.csproj -c Release -r linux-x64 \
  --self-contained true -o packaging/flatpak/publish-linux-x64
cd packaging/flatpak
flatpak-builder --user --install --force-clean --repo=repo builddir \
  io.github.professorshroom.PlutoPriceUpdater.yml
flatpak run io.github.professorshroom.PlutoPriceUpdater
```

### Automated releases

`.github/workflows/release-flatpak.yml` runs on any tag matching `v*.*.*.*`. The repository has two Flatpak branches (channels inside the Flatpak repository, nothing to do with git branches), picked from the tag:

- **`master`**: full releases (tags without `b`).
- **`beta`**: betas (tags with `b`), and also each full release that is newer than the current beta. So someone on the beta channel gets b1, b2, b3 and then the full release, and a 5.5.0.1 hotfix never replaces a 5.6.0.0b1 beta.

Steps:

1. Adds the release to the appdata from `CHANGELOG.md` (`scripts/appdata_release.py`) and publishes linux-x64.
2. `scripts/build-flatpak-repo.sh <tag> <site-url> site <public-key>` (needs `GPG_KEY` and `GNUPGHOME`):
   - Each Pages deploy replaces the whole site, so it first copies the published repository with `ostree pull --mirror` (checking signatures with the public key). `branches.txt` lists each branch's version and commit. It's fetched with a cache-busting query, and if the copied commits don't match it, the job stops instead of deploying a repository that has lost a branch. Re-run it a few minutes later. With no `branches.txt` (HTTP 404) it starts a new repository.
   - `flatpak-builder --default-branch=<branch>` builds and signs the commit. For a full release, `flatpak build-commit-from` also puts it on `beta` if it's newer than the beta there (versions compared with `scripts/update_xml.py`'s `parse`/`rank`).
   - `flatpak build-update-repo --prune --prune-depth=0` signs the summary and keeps only the newest commit of each branch (about 50 MB a branch).
   - Writes `branches.txt`, and `scripts/flatpak_repo_files.sh` writes the two `.flatpakref` files, the `.flatpakrepo` (all carry the public key) and `index.html`.
3. Bundles `PlutoPriceUpdater.flatpak` from the tag's branch with `--repo-url`, `--gpg-keys` and `--runtime-repo` (Flathub, for the Freedesktop runtime) and attaches it to the release.
4. The `deploy-repo` job deploys `site/` to GitHub Pages. The whole workflow is in one concurrency group, so two releases never build from the same copy.

If `FLATPAK_GPG_PRIVATE_KEY` isn't set, it builds an unsigned bundle without `--repo-url`, doesn't touch the repository and logs a warning.

`scripts/build-flatpak-repo.sh` can be tried locally against a scratch key and a folder served with `python3 -m http.server`. Set `FLATPAK_STATE_DIR` and `FLATPAK_BUILD_DIR` to keep flatpak-builder's folders out of the checkout, and don't set `FLATPAK_USER_DIR` while building, or flatpak-builder can't find the SDK.

The Flathub remote is only used to install the Freedesktop runtime and SDK. The app isn't published on Flathub (dropped in 2.0.2.0 as too strict). Its `--talk-name=org.freedesktop.Flatpak` permission wouldn't be allowed there anyway.

Every workflow step that writes anything (release assets, Pages deploys) uses the ProfessorShroom GitHub App token, so it shows as `professorshroom[bot]`.

### One-time setup

1. **Signing key.** Create a key with no passphrase that is used only for this repository, and keep a backup of the private key somewhere safe. If it's lost, every installed copy has to be reconnected by hand.
   ```
   export GNUPGHOME=$(mktemp -d)
   gpg --batch --passphrase '' --quick-gen-key "PlutoPrice Updater Flatpak repository" rsa4096 sign never
   gpg --armor --export-secret-keys > plutopriceupdater-flatpak-private.asc
   ```
   Add the contents of `plutopriceupdater-flatpak-private.asc` as the repository secret `FLATPAK_GPG_PRIVATE_KEY`.
2. **GitHub Pages.** Settings → Pages → Source: **GitHub Actions**.
3. **Domain.** In Cloudflare DNS for professorshroom.com, add a CNAME `plutopriceupdaterflatpak` → `professorshroom.github.io`, proxy status **DNS only** (grey cloud). Then in Settings → Pages → Custom domain enter `plutopriceupdaterflatpak.professorshroom.com`, wait for the DNS check and certificate, and tick **Enforce HTTPS**. With Actions deployments no `CNAME` file is needed.
4. **Allow tags to deploy.** Settings → Environments → `github-pages` → Deployment branches and tags: add a tag rule `v*`. By default only `main` may deploy, and releases run from tags.
5. **App permission.** The ProfessorShroom GitHub App needs **Pages: Read and write** on this repository, because the deploy uses its token.

### Updating

- **In the app:** `UpdateInstaller` sees it's in a Flatpak (`FLATPAK_ID`) and which branch it's on (`branch=` in the `[Instance]` section of `/.flatpak-info`). It offers the update `UpdateChecker` finds (a beta also reads `update-beta.xml`). A beta update is only offered on the `beta` branch. Clicking the version link runs, through `flatpak-spawn --host`:
  1. `flatpak info` (user or system install, origin)
  2. `flatpak remotes --show-disabled` (whether the origin has a URL), and `flatpak remote-modify --enable --url --gpg-import --gpg-verify` if it has none (the key comes from the `.flatpakrepo`)
  3. same branch: `flatpak update <id>//<branch>`. Different branch: `flatpak install --or-update <origin> <id>//<target>`
  4. compares the target branch's commit before and after, so a summary with a bad signature or a release that hasn't been deployed yet is reported, not treated as success
  5. relaunches with `flatpak run --branch=…` from a host shell that outlives the app. When the target branch differs from the installed one, that shell first uninstalls the old branch and runs `flatpak make-current <id> <target>`. The target is `beta` when the offered update is a beta or **Get beta versions** is on (`UpdateChecker.WantsBetas`), otherwise `master`. Turning the setting on in Settings switches to `beta` straight away (`SwitchToBetaChannelAsync`); turning it off waits for the next full release, so nobody is downgraded. Settings are kept, because Flatpak keeps app data per app ID, not per branch.
- **Script:** `scripts/updatePlutoPriceUpdaterFlatpak.sh` connects every installed branch's origin the same way and runs `flatpak update`, or installs from the `.flatpakref` if the app isn't installed. `--beta` installs from `PlutoPriceUpdater-beta.flatpakref`, or switches an installed copy to the beta branch (it removes the others). `PLUTOPRICE_FLATPAK_SITE` overrides the site URL for testing.
- **Copies installed from a `.flatpak` before this change** have origin `plutopriceupdater-origin` with no URL, no signature checking, the `master` branch and no permission to reach the host, so they need the script (or a reinstall) once.

### Sandbox permissions

The Flatpak is given `--filesystem=home` so that the rotating `Backups/` folder
can be created next to whatever spreadsheet the user opens, anywhere in their
home directory. This is broader than the single-file access the file picker
alone would need.

`--talk-name=org.freedesktop.Flatpak` lets the app run commands on the host with `flatpak-spawn --host`. It's only used for the update (see above), but it's effectively unrestricted host access, which is acceptable because the app is distributed from its own repository and not Flathub.
