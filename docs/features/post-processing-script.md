# Post-processing script

Libation can run a script of your choice after each audiobook finishes downloading and decrypting. This is useful for tagging, copying files to another library, or any other step you want to automate.

The setting is off by default. Classic (WinForms), Chardonnay (Avalonia), and `libationcli liberate` all use the same `PostProcessingScript` value in `Settings.json`.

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

Libation runs the script **once per successfully liberated book**, after that book's files have been written:

- audio file(s), including split-by-chapter files
- cover art, cue sheet, clips/bookmarks, and `.metadata.json` when those options are enabled
- the book's PDF, when one is downloaded

The script is not run for PDF-only downloads, MP3 conversion, or a failed or cancelled liberation.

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

## Failures

A missing script, a script that fails to start, a non-zero exit code, or a script that runs longer than five minutes is written to the Libation log. None of those outcomes change the book's liberated status or stop the download queue.
