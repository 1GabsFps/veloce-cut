<div align="center">
  <img src="assets/logo.png" width="115" alt="VELOCE Logo" />
  <h1>⚡ VELOCE</h1>
  <p><strong>Frame-Accurate Video Trimmer (Avidemux-Style) + Cinematic Motion Blur (Tekno Blur / RIFE / SVP) in 1-Click</strong></p>

  <p>
    <strong>🌐 Languages / Idiomas:</strong>
    <strong>🇺🇸 English</strong> | 
    <a href="README.pt-BR.md">🇧🇷 Português (Brasil)</a>
  </p>

  <p>
    <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6?style=for-the-badge&logo=windows" alt="Windows x64" />
    <img src="https://img.shields.io/badge/.NET-8.0%20Standalone-512BD4?style=for-the-badge&logo=dotnet" alt=".NET 8 Standalone" />
    <img src="https://img.shields.io/badge/Player-libmpv%20D3D11%20%2F%20NVDEC-3B82F6?style=for-the-badge" alt="libmpv" />
    <img src="https://img.shields.io/badge/Engine-Tekno%20Blur%20%2B%20FFmpeg-10B981?style=for-the-badge" alt="Tekno Blur" />
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-GPL%20v3-00599C?style=for-the-badge&logo=gnu" alt="GPL v3 License" /></a>
  </p>
</div>

---

## 🎬 Real-time Workflow Demo

<div align="center">
  <img src="assets/veloce-demo.gif" width="100%" alt="VELOCE Workflow Demo" />
</div>

---

## 💡 Why VELOCE?

Gameplay clip editors (**Valorant, CS2, Call of Duty, Overwatch, Dark Souls**) recording clips via **ShadowPlay, OBS, or Medal** at 60, 120, or 240 FPS have long endured a fragmented editing workflow: opening clips in *Avidemux* or *LosslessCut* to trim idle footage, exporting an intermediate file, dragging it into *Tekno Blur*, and then compressing it in *HandBrake*.

**VELOCE** unifies this entire workflow into a **single, high-performance Windows 11 Fluent Dark workstation**:
1. **Instant Virtual Trimming:** Mathematical frame accuracy matching the exact frame displayed on screen.
2. **Multi-Segment Concatenation:** Remove multiple deaths or waiting periods throughout a match without audio desync.
3. **Motion Interpolation (SVP / RIFE AI) + Frame Blending:** Powered by Tekno Blur / VapourSynth.
4. **Hardware-Accelerated Compression (NVENC / AMF / QSV):** Ready for Discord, YouTube, or TikTok.

---

## ✨ Key Features

- 🎯 **Frame-Accurate Cutting via EDL Protocol (`edl://!no_chapters`):**
  Direct hardware-accelerated playback via `mpv-2.dll` (`gpu-api=d3d11`, `hwdec=auto`) with synchronous microsecond timestamp queries (`F6`) and fine seeking (`hr-seek=always`), guaranteeing cuts occur at the exact selected frame — never forced to the nearest keyframe.
- ✂️ **Multi-Cut Timeline & Undo Stack (`Ctrl+Z`):**
  Mark `[A` and `B]` and press `Delete` as many times as you want to remove segments from the head, middle, or tail. FFmpeg extracts each segment via fast input seeking (`-ss / -to`) and joins them in a single `-filter_complex` command without quality degradation or keyframe snapping.
- 🎙️ **Automatic Multi-Track Audio Mixing (`amix`):**
  Recording game sound and microphone on separate tracks in ShadowPlay or OBS? Toggle **Mix audio tracks** and VELOCE inspects all audio streams using `ffprobe`, merging them into a balanced stereo track automatically.
- 🌊 **Complete Motion Blur Preset Editor:**
  Customize every parameter with high-contrast Fluent sliders:
  - **Mathematical Weighting Distributions:** `gaussian`, `gaussian_sym`, `vegas`, `pyramid`, `equal`, `ascending`, `descending`.
  - **Frame Interpolation:** `SVP` (high-speed optical vectors) or `RIFE AI` (neural networks) targeting `720`, `1440`, or `2880 FPS`.
  - **Blur Intensity (`0.10` to `3.00`)**, **Gamma Correction (`1.00` to `2.20`)**, and **NVENC CQ Quality (`10` to `30`)**.
- ⚡ **1-Click Auto-Bootstrapper:**
  If the `blur-cli.exe` engine is not found on your system, VELOCE displays a smart notification that queries the GitHub API, downloads the latest official release, and installs it automatically in `%LOCALAPPDATA%\VELOCE\engine`.
- 🛡️ **Stability & Process Tree Safety:**
  Global exception handlers with structured diagnostic logging (`%LOCALAPPDATA%\VELOCE\logs\crash.log`) and guaranteed process tree termination (`process.Kill(entireProcessTree: true)`) when cancelling or exiting.

---

## ⌨️ Keyboard Shortcuts

| Shortcut | Action |
| :--- | :--- |
| `Space` | Play / Pause |
| `Left Arrow` / `Right Arrow` | Step Backward / Forward **Exact 1 Frame** |
| `Down Arrow` / `Up Arrow` | Jump to Previous / Next **Keyframe** |
| `PageDown` / `PageUp` | Jump Backward / Forward **60 Seconds** |
| `Home` / `End` | Jump to Start / End of Timeline |
| `I`, `A` or `[` | Set Start Marker **`[A]`** at Current Frame |
| `O`, `B` or `]` | Set End Marker **`[B]`** at Current Frame |
| `X` | Clear Selection `[A - B]` |
| `Delete` | **Cut (Delete)** Selected Range `[A - B]` |
| `Ctrl + Z` | **Undo** Last Cut |
| `Ctrl + Enter` | Start Render (**`⚡ CUT & APPLY BLUR`**) |

---

## 🏗️ Pipeline Architecture

```mermaid
graph LR
    A["🎬 Raw Clip (60-240 FPS)"] --> B["🔍 ffprobe Metadata & Audio Streams"]
    B --> C["🖥️ libmpv D3D11 + EDL Virtual Timeline"]
    C --> D["✂️ Stage 1: FFmpeg Fast-Seek & Concat (-ss/-to + amix)"]
    D --> E["🌊 Stage 2: Tekno Blur CLI (SVP/RIFE 1440-2880 FPS)"]
    E --> F["📦 Stage 3: GPU Compression (NVENC/AMF/QSV bt709)"]
    F --> G["✅ Output Video (_blur.mp4)"]
```

---

## 🚀 Download & Installation

Choose the distribution that best suits your workflow from the [**Official Releases**](https://github.com/1GabsFps/veloce-cut/releases/latest):

| File | Type | Description | Download |
| :--- | :--- | :--- | :--- |
| **`Veloce.exe`** | **Standalone Portable** | Single standalone executable. Zero installation required — download and run. | [⬇️ Download .exe](https://github.com/1GabsFps/veloce-cut/releases/download/v1.0.0/Veloce.exe) |
| **`Veloce-Setup.exe`** | **Windows Installer** | Creates desktop & start menu shortcuts with a native uninstaller. | [⬇️ Download Installer](https://github.com/1GabsFps/veloce-cut/releases/download/v1.0.0/Veloce-Setup.exe) |
| **`VELOCE-v1.0.0-win-x64.zip`** | **Portable Archive (.zip)** | Full zipped distribution package containing all unpackaged dependencies. | [⬇️ Download .zip](https://github.com/1GabsFps/veloce-cut/releases/download/v1.0.0/VELOCE-v1.0.0-win-x64.zip) |

### Quick Start
1. Download **`Veloce.exe`** directly or install via **`Veloce-Setup.exe`**;
2. Drag and drop any gameplay video into the window (or use *"Open with -> VELOCE"* in Windows Explorer);
3. Use shortcuts `[A` and `B]` to mark footage you wish to remove and press `Delete` to cut;
4. Select your Motion Blur preset on the left panel and click **`⚡ CUT & APPLY BLUR`**.

> [!NOTE]
> **Windows SmartScreen Notice:** As a newly released open-source project without a paid enterprise certificate, Windows may show a SmartScreen warning. Click **"More info"** and then **"Run anyway"**. The complete source code is 100% auditable in this repository.

---

## 🛠️ Building from Source

### Prerequisites
- Windows 10 or 11 (x64)
- [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

### Commands

```powershell
# 1. Build solution in Release configuration
dotnet build Veloce.sln -c Release

# 2. Publish single-file standalone x64 package with embedded libmpv
dotnet publish src/Veloce.App/Veloce.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o bin
```

---

## 🤝 Community & Contributing

Contributions, bug reports, and feature requests are welcome!
* See our [Contributing Guide (CONTRIBUTING.md)](CONTRIBUTING.md) for architecture and code standards.
* Review our [Code of Conduct (CODE_OF_CONDUCT.md)](CODE_OF_CONDUCT.md).
* Report bugs or suggest new features via our [Issue Templates](.github/ISSUE_TEMPLATE/).

---

## 📄 License

This project is licensed under the terms of the **GNU General Public License v3.0 (GPL-3.0)**. See the [LICENSE](LICENSE) file for the full license text.

---

## 🎖️ Credits & Ecosystem

VELOCE is built on top of outstanding open-source tools:
* [libmpv](https://mpv.io/) — High-performance video playback and frame manipulation engine via D3D11.
* [Tekno Blur (`f0e/blur`)](https://github.com/f0e/blur) — VapourSynth-based motion blur and frame interpolation CLI.
* [FFmpeg](https://ffmpeg.org/) — Multimedia decoding, frame-accurate seeking, and multi-track audio mixing.
* [WPF UI](https://github.com/lepoco/wpfui) — Modern Fluent Design components for Windows 11.

---

<div align="center">
  <sub>Engineered for maximum frame precision, rendering performance, and Windows 11 Fluent Dark aesthetics.</sub>
</div>
