# KuLT — Kontakt Ultimate Library Tool

**KuLT** is a utility suite designed for managing, inspecting, optimizing, and maintaining sample libraries for **Native Instruments Kontakt**.

Featuring a clean studio interface inspired by the Kontakt hardware design language, KuLT provides a unified environment to organize, convert, and maintain virtual instruments.

---

## Features

### 1. Virtual Container Explorer & Inspector
- **Native & Container Navigation**: Browse standard file directories as well as the internal structure of monolithic archives (`.nkx`, `.nkr`, `.nicnt`) without prior extraction.
- **Detailed Inspector Panel**: View instrument patch metadata, required minimum Kontakt version, audio format details, and embedded artwork or wallpapers.
- **Virtual Drag-Out**: Drag and drop loose files or samples directly out of monolithic archives onto Windows Explorer or your DAW.
- **Open With / System Default**: Open associated files (documentation, manuals, audio) with their registered default application directly from the explorer.

### 2. LiTE Converter Studio
- **In-RAM 24→16 Bit Sample Conversion**: Reduces RAM usage and disk footprint for large libraries while keeping original `.nki` instrument patch files **100% untouched** (encrypted proprietary binary format).
- **Microphone Channel Stripping (NCW Dummy Fill)**: Remove secondary microphone setups (surround, ambient, room) with automatic generation of silent NCW placeholder samples to prevent missing-sample errors upon loading.
- **Ping-Pong I/O Acceleration**: Automatically detects and leverages distinct source and destination storage drives (NVMe/SSD) to maximize transfer throughput.

### 3. Batch Studio (Queue Automation)
- Queue multiple Kontakt libraries for sequential, unattended conversion, preserving disk bandwidth and preventing drive overheating.

### 4. Dedicated Toolset
- **NKX Monolith Unpacker / Repacker**: Extract archives or pack sample folders into monolithic `.nkx` containers (with automatic 1.95 GB volume splitting).
- **NKR Resource Utility**: Inspect, add, replace, and edit GUI scripts and images inside `.nkr` resource containers.
- **Audio Converter & Exporter**: Batch transcode between `NCW`, `WAV`, and `FLAC` with 64-bit studio-grade dithering.
- **NICNT & Wallpaper Generator**: Generate authentic library configuration files with real-time SNPID anti-collision checking and minimalist 800×200 wallpaper rendering.
- **NICNT & XML Editor**: Inspect and edit `ProductHints` XML definitions directly or in external text editors.
- **Key Database Updater**: Update keys and library identifiers for broader `.nkx` compatibility.

### 5. Built-in Audio Player
- **Direct Preview**: Audition audio files (`NCW`, `WAV`, `FLAC`, `MP3`) directly from disk or from within `.nkx` monoliths without prior extraction.
- **Transport & Scrubbing**: Spacebar Play/Pause shortcut, stop button, volume control, and direct timeline positioning.

---

## User Interface & Localization

- **Multilingual Support**: Available in English, French, German, Spanish, and Italian.
- **Color Themes**: Customizable studio accent palettes inspired by Native Instruments hardware.
- **Portable Architecture**: Self-contained with automated preference persistence in `settings.json`.

---

## Credits & Dependencies

KuLT relies on the following core tools:
- [NKXTool](https://github.com/manzing/NKXTool) — Monolith unpacking, packing, and container analysis.
- [conNCW-NG](https://github.com/manzing/conNCW-NG) — Next-generation NCW transcoding and audio processing pipeline.
- [ReSampler DLL](https://github.com/manzing/ReSampler) — DLL version of **ReSampler** by jniemann66 https://github.com/jniemann66/ReSampler
