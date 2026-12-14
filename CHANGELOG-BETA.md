# Beta Changelog

Release notes for beta versions. Full releases are in [CHANGELOG.md](CHANGELOG.md).

## 5.5.0.0b2

### Changed
- On Linux, the Updates section of Settings says which channel of the Flatpak repository the app is on: beta or full-release.

## 5.5.0.0b1

### Added
- A Settings window (**⚙ Settings**, top right) with every setting in one place: currency, price source, Cardmarket price, default game and card pictures, the card condition percentages, dark mode, showing prices on the Collection tab, opening the last spreadsheet on startup, how many backups to keep and download retries. Some of these could only be changed in the config file before.
- Beta versions on every platform: turn on **Get beta versions** in Settings to be offered each new beta and each full release, whichever is newer. Turn it off and you go back to full releases (if you're on a beta, from the next full release). Betas you're already running keep getting betas until you turn it off.
- Favourites: press **☆ Favourite Collection** on the Collection tab to put up to 3 spreadsheets on a favourites bar under the buttons, for one-click access. Right-click one to remove it.
- One-click updates for the Linux Flatpak, like the Windows installer: when a new version is out, click the version link at the bottom of the app and it updates itself through Flatpak and reopens. The Flatpak now has its own signed repository at [plutopriceupdaterflatpak.professorshroom.com](https://plutopriceupdaterflatpak.professorshroom.com/), so it also updates with `flatpak update`, GNOME Software and Discover.

### Changed
- The Flatpak install script now installs from the repository and updates with `flatpak update`, instead of downloading the whole app again each time. On a copy installed from an earlier `.flatpak` file, run it once to connect the copy to the repository.
- Linux betas have their own channel in the Flatpak repository. Install the beta from [`PlutoPriceUpdater-beta.flatpakref`](https://plutopriceupdaterflatpak.professorshroom.com/PlutoPriceUpdater-beta.flatpakref) or with the install script's `--beta` option. Whether a copy follows betas or full releases is the Get beta versions setting: turning it on moves the app to the beta channel straight away, and turning it off moves it back to full releases at the next full release.
- The Flatpak asks for permission to run Flatpak commands on your computer (`org.freedesktop.Flatpak`), which it needs to update itself.
- Local and release Flatpak builds use the same manifest and the 26.08 runtime.

### Note
- If you install this beta from its `.flatpak` file, it's already connected to the repository, so it updates to the next beta and then the full 5.5.0.0 from the version link.

## 5.2.0.0b4

### Changed
- On a beta, clicking the version link at the bottom when there's no update opens this beta changelog. The website's changelog only lists full releases.

## 5.2.0.0b3

### Added
- Betas are offered the next beta as an update, as well as the full release. A full release is never offered a beta, and a beta that updates to the full release stops getting betas.

### Changed
- Update messages show the beta number of the new version (v5.2.0.0b4 available).

### Note
- 5.2.0.0b1 and 5.2.0.0b2 aren't offered betas, only the full release. To get 5.2.0.0b3 on them, download it from its release.

## 5.2.0.0b2

### Fixed
- The version link at the bottom of the app shows the beta number (5.2.0.0b2), not just 5.2.0.0.

## 5.2.0.0b1

### Added
- Windows installer, PlutoPriceUpdater-Setup.exe, in each release. It installs for your user only, so no admin rights are needed, and adds a Start Menu shortcut, an optional desktop icon and an uninstaller in Apps & Features.
- One-click updates when installed: when a new version is out, click the version link at the bottom of the app and it downloads the update, installs it and reopens. However many versions behind you are, it goes straight to the newest.
- Template.ods and Template.xlsx are attached to each release.

### Changed
- The portable PlutoPriceUpdater.exe is still in each release. Its version link opens the download for the new exe as before.
- On versions from before the installer, the version link's download is now the installer.

### Fixed
- A beta didn't offer the full release of the same version as an update (5.2.0.0b1 didn't see 5.2.0.0). It does now.
