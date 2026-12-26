# Post-processing script

Libation can run a script of your choice after each audiobook finishes downloading and decrypting. This is useful for tagging, copying files to another library, or any other step you want to automate.

The setting is off by default. Classic (WinForms), Chardonnay (Avalonia), and `libationcli liberate` all use the same `PostProcessingScript` value in `Settings.json`.

Libation already names files and folders from your [naming templates](/docs/features/naming-templates). Do not use the post-processing script to rename or move those files.

## Setup

1. Open **Settings** -> **Download/Decrypt**.
2. Under **Post-processing script**, choose a script or program, or paste its path.
3. Save settings.

Leave the path blank to disable the feature. **Clear** empties the path.

You can also set it from the command line:

```console
libationcli set-setting PostProcessingScript "/home/me/bin/after-download.sh"
```

## When it runs

Libation runs the script **once per successfully liberated book**, after that book's files have been written and **before** an optional Audiobookshelf upload:

1. Download and decrypt, including audio file(s) and split-by-chapter files
2. Cover art, cue sheet, clips/bookmarks, and `.metadata.json` when those options are enabled
3. The book's PDF, when one is downloaded
4. **The post-processing script**
5. Audiobookshelf auto-upload, when that is enabled

The script is not run for PDF-only downloads, MP3 conversion, a manual Audiobookshelf upload of a book that was already liberated, or a failed or cancelled liberation.

A missing script, a script that fails to start, a non-zero exit code, or a timeout is logged. Those outcomes do not change the book's liberated status, do not skip the Audiobookshelf upload, and do not stop the download queue.

## What the script receives

The book's output folder is passed as the first argument.

These environment variables are also set:

| Variable | Value |
| --- | --- |
| `LIBATION_BOOK_DIR` | The book's output folder |
| `LIBATION_AUDIO_FILE` | The primary audio file, or the first audio file when the book is split by chapter |
| `LIBATION_METADATA_FILE` | Path to the `.metadata.json` file when one was written; otherwise empty |
| `LIBATION_ASIN` | The book's Audible product id |
| `LIBATION_TITLE` | The book's title, including subtitle when it has one |

On Windows, `.bat` / `.cmd` files are run with `cmd.exe`, `.ps1` files are run with PowerShell, and `.py` files are run with the Python launcher (`py -3`) or with `python` / `python3` on PATH. On macOS and Linux, executable files and shebang scripts are started directly, including a venv shebang such as `#!/path/to/venv/bin/python3`. A `.py` file with neither the executable bit nor a shebang is run with `python3`, or with `python` if `python3` is not available.

## Audiobookshelf upload

Because the script runs first, Audiobookshelf auto-upload sees files the script edits in place, such as retagged audio or a replaced cover saved at the same path. Extra audio files the script adds in the book folder are included when the filename still contains the book's ASIN.

Libation's upload sends title, author, and series from the library database, plus the audio files, cover art, and optional PDFs. It does not upload `.metadata.json` or an Audiobookshelf `metadata.json`. Generating that file can still help a folder-based Audiobookshelf library, but it does not change what Libation's own upload sends.

These script changes **break** Audiobookshelf auto-upload:

- Moving or renaming the book directory
- Moving, renaming, or deleting the audio files
- Renaming audio files so the ASIN is no longer in the filename, unless the original path is still recorded and the file still exists there

Leave the liberated audio files and book folder where Libation wrote them if you want auto-upload to find them. Copy files elsewhere if another library needs a different layout.

## Docker and Flatpak

In Docker or Flatpak, the script runs **inside the container or sandbox**, not on the host. Use paths as Libation sees them there (`LIBATION_BOOK_DIR` is a container or sandbox path), install any interpreters or tools the script needs in that environment, and remember that the script can only read and write files the container or sandbox can see. Host paths, host-only binaries, and folders that are not mounted or shared are not available.

## Failures

A missing script, a script that fails to start, a non-zero exit code, or a script that runs longer than five minutes is written to the Libation log. None of those outcomes change the book's liberated status or stop the download queue.
