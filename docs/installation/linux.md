# Install on Linux

## Packaging status

[![Packaging status](https://repology.org/badge/vertical-allrepos/libation.svg)](https://repology.org/project/libation/versions)

New Libation releases are automatically packed into `.deb` and `.rpm` package and are available from the [Libation repository's releases page](https://github.com/rmcrackan/Libation/releases).

## Flatpak

Libation can run inside a Flatpak sandbox. The manifest template is [Flatpak/com.getlibation.Libation.yml.in](https://github.com/LibationOrg/Libation/blob/master/Flatpak/com.getlibation.Libation.yml.in); it packages the `Libation.X.X.X-linux-chardonnay-ARCH.tar.gz` release tarballs.

The Flatpak workflow (`.github/workflows/flatpak.yml`) runs on each release, generates the manifest from the template and uploads the bundle as the `com.getlibation.Libation.flatpak` workflow artifact, together with the generated `com.getlibation.Libation.yml` manifest. It is not attached to the GitHub release page: download the artifact from the workflow run and install it:

```bash
flatpak install ./com.getlibation.Libation.flatpak
```

To build the bundle from a checkout, first generate the manifest for a release with `Scripts/Update_Flatpak_Manifest.sh X.X.X` (this fills in the release tarball urls and checksums in `Flatpak/com.getlibation.Libation.yml` from the template), then:

```bash
flatpak-builder --user --install-deps-from=flathub --force-clean --repo=repo build-dir Flatpak/com.getlibation.Libation.yml
flatpak build-bundle repo com.getlibation.Libation.flatpak com.getlibation.Libation
```

What is different under Flatpak:

- Settings, the library database, logs and large temporary download files live in Libation's own directories under `~/.var/app/com.getlibation.Libation/` (`data/Libation` and `cache/Libation`). They are separate from a `.deb`/`.rpm` install and survive Flatpak updates.
- Books default to `~/Music/Libation/Books` when the host has an XDG music folder, and to `~/Libation/Books` when it does not (Flatpak only maps `xdg-music` when the host configured it). `~/Music`, `~/Documents` and `~/Libation` are shared with the sandbox at the same paths, so books remain visible to the rest of your desktop.
- Inside the sandbox the rest of `$HOME` is a temporary folder that is wiped when Libation exits. The settings dialog therefore refuses a Books location outside those shared folders (`~/Music`, `~/Documents`, `~/Libation`, or Libation's own `~/.var/app/com.getlibation.Libation` folder), folders you shared with `flatpak override --filesystem=...` or Flatseal, and the desktop document portal (`/run/user/<uid>/doc/...` or `/run/flatpak/doc/...`, used for folders you pick through the system file dialog). Folders chosen through the portal point at real host folders and survive restarts. The **Music** and **Documents** presets are only shown when the host has them.
- "The same folder that Libation is running from" is not offered: inside Flatpak that is the read-only application image.
- The built-in browser for Audible sign-in is disabled (use external browser sign-in), the same as under Snap.
- Libation does not self-upgrade under Flatpak. When a newer release exists, the update notice explains that Flatpak manages updates (`flatpak update` or your software centre) and links to the GitHub release page instead of offering a `.deb`/`.rpm` package. The startup upgrade check can still be turned off in Important settings.

## Snap

If you install Libation from [Snapcraft](https://snapcraft.io/) (or another Snap channel), data lives under your home directory in versioned folders, for example `~/snap/libation/177/.local/share/Libation/`. Snap keeps a `current` symlink that points at the active revision. Each refresh can add a new numeric folder while copying config into it.

`appsettings.json` in that tree contains a `LibationFiles` string. It must point at the **same** revision directory as the `appsettings.json` file you are editing. If it still says an older path (for example `.../snap/libation/174/...` while you run from `177`), Libation may try to open the database on the old path and fail with a read-only or migration error even when file permissions look correct.

**What to do:** open `appsettings.json` next to the running install (under `~/snap/libation/current/...` or the new revision folder), set `LibationFiles` to the Libation data directory **inside that same revision**, save, and start Libation again. Alternatively set the `LIBATION_FILES_DIR` environment variable to a directory you control (see advanced docs). A user-written walkthrough of this situation is in [GitHub issue #1776](https://github.com/rmcrackan/Libation/issues/1776).

For removable drives and Snap interfaces, your distro's Snap docs apply. Libation also documents common Linux problems in [Troubleshooting](/docs/advanced/troubleshoot).

## Folder icons in Windows Explorer (SMB shares)

On Linux, **Settings -> Download / Decrypt -> Set cover art as the folder's icon (Windows/SMB)** writes the same `Icon.ico` and `desktop.ini` files that Windows uses, so a library shared to Windows shows cover icons in Explorer. This is a Windows Explorer feature: GNOME Files, Dolphin and other Linux file managers do not read `desktop.ini`.

Libation also stores the hidden/system attributes Samba reports to Windows clients in Samba's `user.DOSATTRIB` extended attribute. That part only applies when:

- **Libation runs on the machine that hosts the Samba share**, and the library is on a local filesystem that supports user extended attributes (ext4, xfs and btrfs usually do; some network or FUSE mounts do not). If Libation writes the library through a mounted SMB share (a Samba client, not the server), the server rejects `setxattr` with access denied. `Icon.ico` and `desktop.ini` are still written, but they remain visible and the book folder does not get the system attribute, so Windows Explorer may not use them. These failures are logged at Debug level only.
- Samba serves the share with DOS attribute storage enabled (the default, `store dos attributes = yes`).

Existing `user.DOSATTRIB` values are merged, not replaced: attributes already stored on the folder (for example Hidden) and Samba's creation time are preserved. `Icon.ico` and `desktop.ini` are marked hidden + archive, not read-only, so SMB clients can still delete the book folder. On Linux Libation leaves the user's own `.hidden` file (used by GNOME Files) alone.

The official Docker image (`rmcrackan/libation`) is headless and publishes only `LibationCli`; it does not include `LinuxConfigApp.dll` with the Linux OS integration. The folder icon setting cannot work there: any `Settings.json` copied from a desktop install with it enabled is ignored for folder icons (Libation internally gets a `PlatformNotSupportedException` and leaves the folders unchanged). Leave it off for Docker, or use a desktop install (`.deb`, `.rpm`, Flatpak or the [GUI Docker example](/docs/advanced/docker-gui)).

## Runtime dependencies (Audible sign-in)

The Chardonnay desktop build can log into Audible inside the app when the setting to use Libation's built-in web browser for sign-in is enabled (Import / library settings). On Linux that embedded flow uses WebKit2GTK; the native library is usually exposed as `libwebkit2gtk` (exact package names vary by distro). It is required for in-app OAuth when adding an account or signing in again through that path.

If WebKit2GTK is not installed, use external browser sign-in instead (turn off the built-in browser option in the same settings area), or install your distribution's WebKit2GTK packages, for example:

- Arch Linux: `webkit2gtk` or `webkit2gtk-4.1`
- Debian / Ubuntu: WebKit2GTK 4.x packages such as `libwebkit2gtk-4.1-0` (names can differ by release)
- Fedora / RHEL: the `webkit2gtk4` / WebKit2GTK packages provided for your release

Run these commands in your terminal to download and install Libation. **Make sure you replace** `X.X.X` with the latest Libation version and `ARCH` with your CPU's architechture (either `amd64` or `arm64`).

### Debian

```bash
wget -O libation.deb https://github.com/rmcrackan/Libation/releases/download/vX.X.X/Libation.X.X.X-linux-chardonnay-ARCH.deb
sudo apt install ./libation.deb
```

### Redhat and CentOS

```bash
wget -O libation.rpm https://github.com/rmcrackan/Libation/releases/download/vX.X.X/Libation.X.X.X-linux-chardonnay-ARCH.rpm
sudo yum install ./libation.rpm
```

### Fedora

```bash
wget -O libation.rpm https://github.com/rmcrackan/Libation/releases/download/vX.X.X/Libation.X.X.X-linux-chardonnay-ARCH.rpm
sudo dnf5 install ./libation.rpm
```

---

### AppImage

- Install via [AppMan](https://github.com/ivan-hc/AppMan) (rootless)
  ```bash
  appman -i libation
  ```
- Install via [AM](https://github.com/ivan-hc/AM)
  ```bash
  am -i libation
  ```
Thanks to Package Forge dev [Samuel](https://github.com/Samueru-sama) for [AppImage](https://github.com/pkgforge-dev/Libation-AppImage) maintenence.

When your package manager updates Libation for you, the startup update check has nothing useful to tell you. Turn off "Check for new Libation versions at startup" on the Important settings tab to stop it. Settings > About still has a "Check for Upgrade" button whenever you want to look.

### Arch Linux

```bash
yay -S libation
```

This package is available on [Arch User Repository](https://aur.archlinux.org/packages/libation), install via your choice of [AUR helpers](https://wiki.archlinux.org/title/AUR_helpers).

Thanks to [mhdi](https://aur.archlinux.org/account/mhdi) for taking care of AUR package maintenance.

### NixOS

- Install via `nix-shell`
  ```bash
  nix-shell -p libation
  ```
  A `nix-shell` will temporarily modify your $PATH environment variable. This can be used to try a piece of software before deciding to permanently install it.
- Install via NixOS configuration
  ```nix
  environment.systemPackages = [
    pkgs.libation
  ];
  ```
  Add the following Nix code to your NixOS Configuration, usually located in `/etc/nixos/configuration.nix`
- On NixOS via via `nix-env`
  ```bash
  nix-env -iA nixos.libation
  ```
- On Non NixOS via `nix-env`

  ```Console
  nix-env -iA nixpkgs.libation
  ```

  Warning: Using `nix-env` permanently modifies a local profile of installed packages. This must be updated and maintained by the user in the same way as with a traditional package manager.

  Thanks to [TomaSajt](https://github.com/tomasajt) for taking care of Nix package maintenance.

### Pacstall

Pacstall is the AUR Ubuntu wishes it had. It takes the concept of the AUR and puts a spin on it, making it easier to install programs without scouring github repos and the likes. See the [Pacstall](https://pacstall.dev/) project for more information.

```bash
pacstall -I libation-deb
```
Thanks to [Tobias Heinlein](https://github.com/niontrix) for Pacstall package maintenance.

---

If your desktop uses gtk, you should now see Libation among your applications.

Additionally, you may launch Libation, LibationCli, and Hangover (the Libation recovery app) via the command line using 'libation, libationcli', and 'hangover' aliases respectively.

Report bugs to https://github.com/rmcrackan/Libation/issues
