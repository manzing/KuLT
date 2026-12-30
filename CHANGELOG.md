# Changelog

All notable changes to KuLT are documented here. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project follows
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.3.1] - 2026-12-30

### Fixed
- **Multi-file Audio Export**:
  - Exporting multiple selected `.ncw`/`.wav` files from the Browser (toolbar or context menu `Export Audio...`) now processes all selected items instead of only the first one.
  - Enabled multi-file selection (`Multiselect = true`) in the `Export Audio` dialog file picker, with a source count summary displayed when multiple items are selected.
  - Added `AudioConverterService.ConvertFilesAsync` for parallel batch conversion of explicit file lists while honoring the overwrite option and reporting progress.

## [1.3.0] - 2026-12-29

### Added
- **NKI Instrument Extractor** (`Tools` view + `Extract instrument...` context menu in Browser):
  - Exports one or more `.nki`/`.nkm` instruments **byte-for-byte without modification** to a destination folder (source library is never modified).
  - Reproduces the exact library directory tree by default, including rebuilding original `.nkx` archives at their exact relative paths with only the referenced samples.
  - Always includes companion `.nkr` and `.nicnt` files preserving relative paths.
  - Two-pass global deduplication across multi-`.nki` exports to avoid copying shared samples or companions twice.
  - Automatic `Create library subfolder` option reflected live in the destination path field.
  - Optional dedicated `.nkx` packing and `.wav` → `.ncw` compression, both accompanied by clear resave warnings.
  - Reads the trailing auxiliary filename list (3rd `BFileName` list after metadata) in Kontakt `0x4B` v2 tables to catch off-zone references (e.g. convolution/mute IR `.ncw` files stored inside separate `.nkx` archives).
  - Fast `O(1)` resolution for direct disk paths and non-audio entries to avoid unnecessary full-library archive scans.
- **Instrument Analyzer** in the right-hand Inspector panel for `.nki`/`.nkm` files:
  - Reports referenced, resolved, and missing sample counts, instrument size, samples size, total disk footprint, and `.nkr`/`.nicnt` companion counts.
- Added full localization parity across all 5 languages (`en-US`, `fr-FR`, `de-DE`, `es-ES`, `it-IT`).
- Added `NkiExtractorTests` unit test suite.

## [1.2.1] - 2026-12-28

### Fixed

- The "Apply this pattern to all subsequent NKX archives without prompting" checkbox is now
  shown directly beneath the Pre-Strip Pattern(s) field in Convert Studio (Modes 2 and 4), so
  it is visible before starting a conversion and not only inside the interactive pause card.
- Entering or selecting one or more pre-strip patterns (including via the Sample Pattern
  Browser) automatically checks the option by default.
- `LibraryConversionService` now honors `options.ApplyStripToAllNkx` instead of always
  skipping pauses when a pre-strip pattern is supplied, and `ConvertStudioViewModel` passes
  the actual checkbox value instead of hard-coding `true`.

## [1.2.0] - 2026-12-26

### Added

- Sample Pattern Browser dialog in Convert Studio to browse library samples, filter by pattern
  or extension, and build strip/include patterns directly from real sample filenames.
- Context menu actions on recent folders to pin a folder to Quick Access or remove it from the
  list.

### Changed

- The navigation tree is easier to use: the chevron is now a full-height 24 px click target
  instead of a 12 px glyph, and expanding deeply nested folders no longer makes the tree scroll
  sideways. Long folder names are trimmed with an ellipsis and keep their full text as a tooltip.
- "Recent folders" is a flat shortcut list: its entries no longer expand into the tree. A folder
  is only remembered after 60 seconds of use, when an operation is launched from it, or when it
  was the source of a Convert Studio conversion, instead of on every click.
- Pause handling in Convert Studio (`PauseContext`) was hardened for reliable pause/resume
  across conversion stages.

## [1.1.0] - 2026-12-04

### Fixed

- German, Spanish and Italian interfaces now translate the Convert Studio strip-pattern labels
  instead of showing the English text.
- The settings footer shows the actual release version and the real OS build and architecture,
  instead of a hard-coded "v1.0.0-dev • Windows x64".
- The Size and Packed columns sort by byte count: 900 Ko no longer lands after 1,2 Mo because
  the previously sorted text is formatted for the interface language.

### Added

- The keyboard shortcuts the tooltips already announced now work: Alt+Left/Right/Up,
  F5, Ctrl+I and Ctrl+F in the browser, Ctrl+1..5 for the workspaces and Ctrl+E for extraction.
  They stay inactive while the caret is in a text field so a path or a pattern is never
  interrupted.
- A test locks the five language dictionaries to the same set of keys, so a missing translation
  cannot reach a release again.
- The three navigation groups — Quick Access, Recent folders and This PC — follow the interface
  language and are retitled as soon as the language changes, instead of staying in English until
  the next start.
- A "Recent folders" group in the navigation tree remembers the last 12 folders that were
  browsed (only while "Remember last folders" is on) and drops the ones that no longer exist.
- The browser filter can now include every subfolder: "Include subfolders" walks the tree with a
  5000-result ceiling and a visible limit indicator, shows a "Location" column, and never looks
  inside archives. It starts a search after two characters and drops it when you navigate away.
- Settings can be exported to and imported from a JSON file. An import applies the accent, the
  language and the folders immediately, keeps a `.bak` copy of the previous file, and refuses an
  invalid file or one written by a newer release.
- An "About & diagnostics" card in Settings lists the version, the .NET runtime, the OS and
  architecture, the storage mode, the real paths of `settings.json`, `logs\crash.log` and
  `nklibs.db`, the embedded engines, and buttons that open the settings and log folders.

### Notes

- The solution and project files still reference the NKXTool and conNCW-NG sources by absolute
  path: KuLT must be built on a machine where both repositories are checked out.

## [1.0.3] - 2026-12-04

### Fixed

- Extraction can no longer write outside the chosen destination folder, and large
  samples are streamed instead of buffered whole in memory.
- Archive entries are read from their own container, so the inspector and the audio
  preview no longer conflict when several views target the same archive.
- Overwriting existing files during extraction asks for confirmation and the summary
  reports how many files were replaced.
- Audio export from a container produces real audio files instead of copying the
  archive under a `.wav`/`.flac` name.
- Duplicate paths detected during a multi-monolith merge are reported instead of
  silently keeping the last one.
- UNC paths show a correct breadcrumb, and a fast navigation can no longer display
  the contents of a folder that was already left.
- WAV inspection handles extensible headers and word-aligned (odd-sized) chunks.
- NKR repacking writes to a temporary file and swaps it in, so a failure cannot leave
  a truncated container.
- Generated SNPIDs are reserved for the session and never handed out twice.
- Settings live in a single `%APPDATA%\KuLT` folder, with the previous `KLT` file
  migrated on first start.
- Task logs go to `%LOCALAPPDATA%\KuLT\logs` instead of the install directory.

### Added

- Release version shown in the settings header, read from the assembly.
- Builds write each configuration to `bin\Debug` / `bin\Release`, ready to publish.
- Regression tests for path confinement, streaming extraction, audio export, UNC
  breadcrumbs, WAV padding and SNPID uniqueness.

## [1.0.0] - 2026-11-11

### Added

- Virtual container explorer and inspector for `.nkx`, `.nkr` and `.nicnt` files,
  including keyboard type-ahead navigation and drag-out of loose samples.
- LiTE Converter Studio: in-RAM 24→16 bit conversion, microphone channel stripping
  with silent NCW placeholders, ping-pong I/O between drives.
- Batch studio queue and task panel.
- NKX unpacker/repacker with automatic 1.95 GB volume splitting, NKR resource
  utility, audio converter/exporter with dithering, NICNT and wallpaper generator,
  NICNT/XML editor and key database updater.
- Built-in audio preview for NCW, WAV, FLAC and MP3, from disk or inside containers.
- English, French, German, Spanish and Italian interface, accent palettes, portable
  `settings.json` storage.
