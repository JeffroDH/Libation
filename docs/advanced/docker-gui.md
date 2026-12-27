# Running Libation's GUI in Docker (Advanced Example)

> [!NOTE]
> The official `rmcrackan/libation` Docker image is intentionally headless and CLI-only.
> The example in [`Docker/gui/`](https://github.com/LibationOrg/Libation/tree/master/Docker/gui) is an optional, community-maintained blueprint for running Libation's Chardonnay (Avalonia) GUI in a browser using [`jlesage/baseimage-gui`](https://github.com/jlesage/docker-baseimage-gui).

## What's included

- `Docker/gui/Dockerfile` — installs the official Libation Chardonnay `.deb` on `jlesage/baseimage-gui:debian-12-v4` (`LIBATION_VERSION=latest`, or pin a specific release like `14.3.4`).
- `Docker/gui/compose.yaml` — ready-to-run Docker Compose file exposing the web UI on `http://127.0.0.1:5800`.
- `Docker/gui/entrypoint.sh` — maps `USER_UID` / `USER_GID` (matching the headless image) to `jlesage`'s `USER_ID` / `GROUP_ID` before launching `/init`.
- `Docker/gui/libation-gui` and `Docker/gui/libationcli` — `flock` wrappers sharing `${LIBATION_CONFIG_DIR}/.libation.lock` so the GUI and scheduled/manual `libationcli` runs do not write to `LibationContext.db` or `AccountsSettings.json` at the same time.
- `Docker/gui/startapp.sh` — starts the GUI wrapper inside the container's Openbox session; after the GUI closes, holds a small `xterm` open so `KEEP_APP_RUNNING=1` does not immediately restart it and retake the lock.

## Configuration interface

The environment variables follow the same naming as the headless [Docker image](/docs/installation/docker#environment-variables) wherever they overlap:

| Env Var | Default | Description |
| --- | --- | --- |
| `USER_UID` | `1000` | UID to run the GUI and own generated files (mapped to `USER_ID` at startup). |
| `USER_GID` | `1000` | GID to run the GUI and own generated files (mapped to `GROUP_ID` at startup). |
| `LIBATION_CONFIG_DIR` | `/config/Libation` | Directory for `Settings.json`, `AccountsSettings.json`, `LibationContext.db`, and logs. Kept in a subdirectory so it does not mix with `jlesage`'s own state in `/config`. |
| `LIBATION_MASTER_KEY_FILE` / `LIBATION_MASTER_KEY` | *(unset)* | Same encrypted-token key variables as the headless image. |
| `DISPLAY_WIDTH` / `DISPLAY_HEIGHT` | `1280` / `800` | Browser desktop resolution (GUI-only). |

Unlike the headless container, this image does not use `LIBATION_BOOKS_DIR`: the GUI reads and edits **Books location** directly in `Settings.json`. The example Compose file mounts `./books:/data` so you can point **Settings > Books location** at `/data` (or bind-mount your host path directly).

## Quick start

```bash
cd Docker/gui
mkdir -p config books
docker compose up -d --build
```

Create `config` and `books` beforehand so Docker does not create them owned by `root` (make sure their ownership matches `USER_UID:USER_GID`).

Then open `http://127.0.0.1:5800` in your browser.

To run a CLI command against the same container safely, **close the Libation GUI window first** (which leaves a small *"Libation closed"* terminal open with the lock released), then pass `-u <USER_UID>:<USER_GID>`:

```bash
docker exec -u 1000:1000 -it libation-gui /usr/local/bin/libationcli list-accounts
```

Press **Enter** in the *"Libation closed"* window (or close it) to reopen the GUI.

### Updating Libation

With `LIBATION_VERSION: latest`, a plain `docker compose up -d --build` reuses the cached install layer and keeps the old version. Either pin a specific release tag (for example `LIBATION_VERSION: 14.3.4`) or rebuild without cache:

```bash
docker compose build --no-cache && docker compose up -d
```

## Notes

- **Locking:** If `libationcli` holds the lock when the GUI starts, `libation-gui` opens an `xterm` notice instead of colliding on the SQLite database. If the GUI is open when a manual or scheduled `libationcli` run starts, `libationcli` exits non-zero with a clear error. Close the GUI before running `libationcli`.
- **Exec user:** Always pass `-u <USER_UID>:<USER_GID>` with `docker exec` so newly created logs, lockfiles, or refreshed tokens stay owned by the GUI user instead of `root`.
- **Encrypted tokens:** There is no desktop keyring in the container. Supply `libation-master.key` in your mounted config directory (or set `LIBATION_MASTER_KEY_FILE` / `LIBATION_MASTER_KEY`). See [Docker Support](/docs/installation/docker#configuration).
- **Sharing paths with the host:** If your `Settings.json` is shared with a host install, bind-mount the same absolute paths on both sides (for example `/home/you/Libation:/home/you/Libation` and `/home/you/Books:/home/you/Books`) and set `LIBATION_CONFIG_DIR=/home/you/Libation`.
- **Network exposure:** `compose.yaml` binds port `5800` to `127.0.0.1` only. Put it behind a reverse proxy or VPN with authentication if you access it remotely.
