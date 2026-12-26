# Locating and moving downloaded books

Libation tracks whether each book in your library has been **Downloaded** or is **Download Pending** (and which file on disk belongs to it). Normally that stays in sync automatically, because Libation downloads and files the book itself.

## When you need this

- **Moving your Books folder to another drive or NAS** (for example, `C:\Books` → `E:\Books`) when you run out of space.
- **Before converting existing M4B files to MP3**, so Libation can find the M4B files on disk to convert.
- **Before running *Scan for Better Quality Audiobooks***, which inspects your existing downloaded files on disk to compare their quality against Audible's current stream.
- **After reinstalling Libation or moving to a new computer** when your audiobooks are already on disk, but the database still marks them as *Download Pending*.
- **After renaming or reorganizing files** outside Libation, or moving archived books out of your main Books folder.

## How Libation finds your files

Libation does **not** store rigid per-book paths inside its main library database. Instead, it finds existing audio and PDF files by looking for each title's **ASIN** (`<id>`) in the folder or file path (see [Naming Templates](/docs/features/naming-templates)).

- Libation automatically watches your configured **Settings > Books** folder.
- **Import > Locate Audiobooks...** also records discovered file paths in Libation's `FilePathCache`, so Libation can still find files stored in another folder.

Because lookup relies on the ASIN in the path, keep `<id>` in your folder or file naming template if you want Libation to match files back up after moving or scanning them.

## Moving your Books folder (`C:\` → `E:\`)

If you are moving your entire Books directory to a larger drive:

1. Move or copy your Books folder on disk (for example, `C:\Books` → `E:\Books`).
2. Open **Settings > Settings...** and change **Books location** to `E:\Books`.
3. Optionally run **Visible Books > Set 'Downloaded' status automatically...** (or `libationcli set-status -d -p`) to confirm Libation sees all moved titles.

As long as the ASIN remains in each book's path, no re-downloading or database re-import is needed.

## Matching existing files to your database

Choose the option that matches your situation:

### 1. Files are in your Books folder (with ASINs in the path)
- **GUI:** **Visible Books > Set 'Downloaded' status automatically...** checks the currently visible books in your grid and prompts before saving status updates.
- **CLI:** Use `libationcli set-status` (see [Command Line Interface](/docs/advanced/command-line-interface#set-download-status)):
  ```console
  libationcli set-status -d
  ```
  Add `-p` (`--download-pending`) to also mark books whose files are missing on disk as *Download Pending*.
  - Adding `-f` (`--force`) tells Libation to skip checking disk and unconditionally apply the requested status (only one of `-d` or `-p` may be used with `-f`), making it the CLI equivalent of a manual status override.

### 2. Files are in a different folder
- **GUI:** **Import > Locate Audiobooks...** opens a folder picker, scans that directory recursively for audiobook files with matching ASINs, adds their paths to Libation's `FilePathCache`, and marks any matching books in your database as **Downloaded**.
  - This is especially useful when you moved older books to a second drive (`E:\Archive`) while keeping new downloads on `C:\Books`, and want Libation to find them for **Convert to MP3** or **Scan for Better Quality Audiobooks**.

### 3. Files were renamed without ASINs or moved offline
- **GUI:** Use **Visible Books > Set book 'Downloaded' status manually...** (or **Set PDF 'Downloaded' status manually...**, or right-click individual rows) to mark books **Downloaded** so Libation won't queue them again.
  - Note: manual status overrides do not tell Libation where the file is on disk, so operations that read the file (like M4B-to-MP3 conversion or better-quality scanning) still require the file to be discoverable by ASIN.
