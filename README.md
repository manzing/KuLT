# KuLT — Kontakt Ultimate Library Tool

**KuLT** is a modern utility suite designed for managing, inspecting, optimizing, and maintaining sample libraries for **Native Instruments Kontakt**.

Featuring a responsive, dark studio interface inspired by the Kontakt hardware aesthetic, KuLT unifies all essential workflows into a single application to organize, compress, and maintain your virtual instruments.

---

## 🌟 Key Features

### 1. 🗂️ Virtual Container Explorer & Inspector
- **Native & Container Navigation**: Browse standard disk folders as well as the internal file systems of monolithic archives (`.nkx`, `.nkr`, `.nicnt`) without prior extraction.
- **Detailed Inspector Panel**: Instantly view patch metadata, required minimum Kontakt version, audio specifications, and embedded artwork / wallpapers.
- **Virtual Drag-Out**: Drag and drop any loose file or sample directly from inside a monolithic archive onto Windows Explorer or your DAW.
- **Open With / System Default**: Launch companion files (manuals, PDFs, documentation, audio) with their default registered application directly from the virtual browser.

### 2. 🎵 Built-in Universal Audio Player
- **Zero-Extraction Playback**: Instantly preview audio files, including Native Instruments' proprietary compressed format (`NCW`), standard `WAV`, `FLAC`, and `MP3`—even when stored deep inside `.nkx` monoliths.
- **Responsive Scrubbing & Transport**: Spacebar Play/Pause toggle, Stop, volume slider, mute toggle, and instant click-to-position on the timeline.

### 3. ⚡ LiTE Converter Studio
- **Lossless In-RAM 24→16 Bit Sample Conversion**: Significantly reduces RAM consumption and disk footprint for large libraries while keeping original `.nki` instrument patches **100% untouched** (encrypted proprietary binary format).
- **Intelligent Mic Stripping (NCW Dummy Fill)**: Remove heavy secondary microphone positions (Surround, Ambient, Room) with automatic generation of silent NCW dummy placeholders, ensuring instruments load cleanly in Kontakt with zero missing-sample errors.
- **Ping-Pong I/O Acceleration**: Automatically detects and leverages distinct source and destination drives (NVMe/SSD) to prevent transfer bus bottlenecks.

### 4. 📋 Batch Studio (Queue Automation)
- Queue multiple Kontakt libraries for sequential, unattended conversion, preserving disk bandwidth and preventing drive overheating.

### 5. 🛠️ Dedicated Toolset
- **NKX Monolith Unpacker / Repacker**: Extract monoliths or assemble loose sample directories into optimized `.nkx` containers (with automatic 1.95 GB volume splitting).
- **NKR Resource Utility**: Inspect, add, replace, and edit GUI scripts and images inside `.nkr` resource containers.
- **Audio Converter & Exporter**: Batch transcode between `NCW`, `WAV`, and `FLAC` with 64-bit studio-grade dithering.
- **NICNT & Wallpaper Generator**: Generate library `.nicnt` configuration files with **real-time SNPID anti-collision checking** against official databases and automatic rendering of dark minimalist 800×200 wallpapers.
- **NICNT & XML Editor**: Inspect and edit `ProductHints` XML definitions directly or in external editors.
- **Key Database Updater**: Keep `nklibs.db` up-to-date with the latest decryption keys and SNPIDs online or from your local Native Access installation.

---

## 🌍 Multilingual & Customization
- Built-in support for 5 languages: **English**, **French**, **German**, **Spanish**, and **Italian**.
- Customizable studio accent palettes inspired by Native Instruments hardware.
- Portable-first architecture with automatic settings persistence in `settings.json`.

---

*KuLT — Kontakt Ultimate Library Tool*
