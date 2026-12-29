# KuLT — Kontakt Ultimate Library Tool

[![Version](https://img.shields.io/badge/version-1.3.0-blue.svg)](CHANGELOG.md)
[![License: AGPL-3.0](https://img.shields.io/badge/license-AGPL--3.0-orange.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%20x64-lightgrey.svg)](#requirements)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com/download/dotnet/10.0)

**KuLT** is a portable desktop utility suite designed for managing, inspecting, optimizing, and maintaining sample libraries for **Native Instruments Kontakt**.

Featuring a clean studio interface inspired by the Kontakt hardware design language, KuLT provides a unified environment to organize, convert, and maintain virtual instruments.

---

## Screenshots

### Virtual Container Explorer & Inspector
![KuLT Browser](media/KuLT-Browser.png)

### LiTE Converter Studio
![KuLT LiTE Converter Studio](media/KuLT-Lite_Converter_Studio.png)

### Dedicated Toolset
![KuLT Tools](media/KuLT-Tools.png)

---

## Features

### 1. Virtual Container Explorer & Inspector
- **Native & Container Navigation**: Browse standard file directories as well as the internal structure of monolithic archives (`.nkx`, `.nkr`, `.nicnt`) without prior extraction.
- **Subfolder Search**: Filter recursively across subfolders with a safety limit indicator and a dedicated location column (archives are never crawled during disk search).
- **Detailed Inspector Panel & Instrument Analyzer**: View instrument patch metadata, required minimum Kontakt version, audio format details, and embedded artwork or wallpapers. Run an on-demand extended analysis on any `.nki`/`.nkm` to inspect referenced, resolved, and missing samples, total disk footprint, and companion `.nkr`/`.nicnt` counts.
- **Recent Folders & Quick Access**: Flat recent-folder shortcuts with pin-to-Quick-Access and remove actions.
- **Keyboard Type-Ahead & Shortcuts**: Jump directly to files/folders by typing their prefix; supports `Alt+Left/Right/Up`, `F5`, `Ctrl+I`, `Ctrl+F`, `Ctrl+E`, and `Ctrl+1..5` workspace switching.
- **Virtual Drag-Out**: Drag and drop loose files or samples directly out of monolithic archives onto Windows Explorer or your DAW.

### 2. LiTE Converter Studio
- **In-RAM 24→16 Bit Sample Conversion**: Reduces RAM usage and disk footprint for large libraries while keeping original `.nki` instrument patch files **100% untouched**.
- **Microphone Channel Stripping (NCW Dummy Fill)**: Remove secondary microphone setups (surround, ambient, room) with automatic generation of silent NCW placeholder samples to prevent missing-sample errors upon loading.
- **Sample Pattern Browser**: Inspect real library sample filenames and build strip/include patterns interactively.
- **Ping-Pong I/O Acceleration**: Automatically detects and leverages distinct source and destination storage drives (NVMe/SSD) to maximize transfer throughput.

### 3. Batch Studio (Queue Automation)
- Queue multiple Kontakt libraries for sequential, unattended conversion, preserving disk bandwidth and preventing drive overheating.

### 4. Dedicated Toolset
- **NKI Instrument Extractor**: Copy one or more `.nki`/`.nkm` instruments **byte-for-byte without modification** to a new folder (never touching the source library), with two-pass global deduplication across multi-instrument exports. By default, reproduces the exact library directory tree — rebuilding original `.nkx` archives with only the referenced samples, including auxiliary/off-zone references (e.g. convolution/mute IR `.ncw` files) — and systematically includes `.nkr` and `.nicnt` companion files. Also supports live `Create library subfolder` preview, optional dedicated `.nkx` packing, and optional `.wav` → `.ncw` compression (with resave warnings). Available from both **Tools** and the Browser context menu (*Extract instrument...*).
- **NKX Monolith Unpacker / Repacker**: Extract archives or pack sample folders into monolithic `.nkx` containers (with automatic 1.95 GB volume splitting).
- **NKR Resource Utility**: Inspect, add, replace, and edit GUI scripts and images inside `.nkr` resource containers.
- **Audio Converter & Exporter**: Batch transcode between `NCW`, `WAV`, and `FLAC` with 64-bit studio-grade dithering.
- **NICNT & Wallpaper Generator**: Generate library configuration files with real-time SNPID anti-collision checking and minimalist 800×200 wallpaper rendering.
- **NICNT & XML Editor**: Inspect and edit `ProductHints` XML definitions directly or in external text editors.
- **Key Database Updater**: Update keys and library identifiers in your local `nklibs.db`.

### 5. Built-in Audio Preview
- **Direct Audition**: Preview `NCW`, `WAV`, `FLAC`, and `MP3` files directly from disk or from inside `.nkx` containers without prior extraction.
- **Keyboard Transport & Scrubbing**: Spacebar Play/Pause shortcut, stop button, volume control, and timeline seeking.

---

## Interface & Localization

- **5 Languages**: English, French, German, Spanish, and Italian (strict key parity enforced by automated tests).
- **Studio Themes**: Customizable accent palettes inspired by Native Instruments hardware.
- **Settings Export / Import & Diagnostics**: Portable JSON settings backup/restore with rollback, plus an *About & Diagnostics* view showing runtime, version, and local data paths.

---

## Requirements

- **Operating System**: Windows 10 or 11 (64-bit)
- **Runtime**: [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (Windows x64)

---

## Installation & Portability

KuLT is portable and requires no installer:
1. Download the latest release package (`KuLT-win-x64-vX.Y.Z.zip`) from the Releases page.
2. Extract the archive into any folder.
3. Launch `KuLT.exe`.

> **Note on `nklibs.db`**: Release packages intentionally ship with an **empty** `nklibs.db` file. No proprietary library keys are distributed with KuLT; users must supply their own database.

---

## Building from Source

Prerequisites:
- [Git](https://git-scm.com/)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (Windows x64)

KuLT depends on `NKXTool` and `conNCW-NG` via **Git submodules** in `deps/`. Clone with `--recurse-submodules`:

```powershell
# Clone the repository with its submodules
git clone --recurse-submodules https://github.com/manzing/KuLT.git
cd KuLT

# If you cloned without --recurse-submodules:
# git submodule update --init --recursive

# Run the test suite
dotnet test KLT.slnx

# Build Release (output: bin\Release\KuLT.exe)
dotnet build KLT.slnx -c Release
```

To package a distributable release archive under `dist\`:

```powershell
.\scripts\Release.ps1
```

### Optional Test Fixtures
Tests that exercise real Kontakt archives are automatically skipped when no fixture paths are provided. To run them locally, set:
- `KULT_TEST_SAMPLES` — directory containing sample `.nki`/`.nkx` fixtures
- `KULT_TEST_NKX` — path to a test `.nkx` archive
- `KULT_TEST_NCW` — path to a test `.ncw` sample

---

## Changelog

See [CHANGELOG.md](CHANGELOG.md) for the full release history.

---

## Credits & Dependencies

KuLT relies on the following projects (pinned as submodules under `deps/`):
- [NKXTool](https://github.com/manzing/NKXTool) (`v2.1.1`) — Monolith unpacking, packing, and container analysis.
- [conNCW-NG](https://github.com/manzing/conNCW-NG) (`v2.1.0`) — NCW transcoding and audio processing pipeline.
- [ReSampler DLL](https://github.com/manzing/ReSampler) — DLL port of [ReSampler](https://github.com/jniemann66/ReSampler) by jniemann66.

---

## License

Copyright (C) 2026 manzing.

KuLT is licensed under the **GNU Affero General Public License v3.0 (AGPL-3.0)** — see the [LICENSE](LICENSE) file for the full text.

- You are free to use, study, modify, and redistribute KuLT under the terms of the AGPL-3.0.
- Any modified version that is redistributed — **including over a network or as part of a hosted service** — must have its complete source code made available under the same AGPL-3.0 license.
- **Commercial / closed-source licensing**: Integrating KuLT into proprietary or closed-source commercial software requires a separate commercial license from the author.
