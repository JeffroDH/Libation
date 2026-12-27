# Sharing conversion settings

Libation can export its file conversion settings to a small JSON file and import them on another machine or share them with a group, so everyone gets the same naming convention, replacement characters, audio quality and fix-up options.

## Where to find it

**Settings → Important Settings → File conversion settings**, then choose **Export conversion settings...** or **Import conversion settings...**. The buttons are available in both the Avalonia and Windows Forms apps.

Export writes `libation-conversion-settings.json` by default; you can pick any file name or folder. Export uses the settings that are **already saved**, so save the settings dialog before exporting if you have just changed something.

## What is exported

Only settings that affect how audiobook files are named and produced:

- Naming templates: folder template, file template, chapter file template, chapter title template
- Replacement characters
- Audio download quality and codec/quality options: download quality, xHE-AAC request, Widevine audio, maximum sample rate, LAME bitrate/quality/encoder settings
- Conversion and fix-up options: decrypt to lossy, split by chapter, minimum and maximum file duration, merge opening/end credits, strip unabridged/branding audio, use the full book description as the Comment tag, move the MP4 moov atom, cue sheets, metadata sidecar files, cover art, combined nested chapter titles, clip/bookmark downloads and format
- File timestamps (created/modified) and cover-as-folder-icon

`Request_xHE_AAC` and `UseWidevine` are included because they select the audio codec/quality. Widevine support depends on the target machine and Audible account: Libation falls back to ADRM when a compatible CDM is unavailable, and the settings dialog may still ask to re-register an account. No account names, device registrations or credentials are exported.

Settings that describe **this machine, person or screen** are deliberately left out: Books and InProgress paths, Libation files location, accounts, authentication tokens, Audiobookshelf server/token/library/folder and podcast library/folder, window and grid layout, column widths, theme, logging and update checks, download concurrency/limits, import and auto-scan preferences.

## Importing

Importing updates the conversion settings listed above and leaves all other settings unchanged. Recognized settings that are present in the file are validated completely before any setting is written: malformed JSON, a newer format version, invalid enum values, out-of-range numbers, values of the wrong type, an invalid naming template or an invalid replacement-character table are rejected with an error, and your current settings are left untouched. Settings that are missing from the file keep their current values; unknown settings from another Libation version are skipped. Both are reported in the import result notes.

Imported settings take effect for the next book you liberate. The settings dialog refreshes the affected controls, so saving the dialog afterwards will not write over the imported values. Import result notes and warnings are shown after a successful import.

### Cross-platform files

Windows folder templates normally use `\` as the folder separator. Export and import normalize separators **outside `<...>` tags** to `/` (Windows accepts `/`), so `<author>\<title>` keeps its folder on Linux and macOS. Backslashes inside tags are format-string escapes and are preserved unchanged. Older files that still contain Windows separators are normalized on import and reported in the notes.

Replacement-character text is checked against the target platform's invalid-filename rules. If an imported replacement contains a character that is not allowed in filenames on this machine (for example `"` or `\` on Windows/NTFS), the entry falls back to a safe default for that character from Libation's built-in tables, or is skipped when there is no sensible default. A warning lists each adjusted or skipped entry. This guarantees that a cross-platform import cannot produce invalid filenames.

Replacement entries are also deduplicated deterministically on export (the first entry for a character wins, and invalid extra entries are skipped), so an exported file can always be imported again.

## File format and version compatibility

The file is versioned JSON:

```json
{
  "format": "Libation.ConversionSettings",
  "version": 1,
  "settings": {
    "FolderTemplate": "<title short> [<id>]",
    "FileTemplate": "<title> [<id>]",
    ...
  }
}
```

Version 1 is additive-compatible. Libation can import files that contain only some settings (for example just the naming templates) as well as files that add settings from a newer release: absent known settings keep their current values and unknown keys are skipped with a note. A future release can therefore add portable settings without breaking existing shared files. Files with a newer `version` number are rejected rather than partially understood, because a version bump means the document structure changed in an incompatible way.