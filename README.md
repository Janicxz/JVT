
<div align="center">

  <img src="JVTWpf/Assets/JVT.svg" alt="JVT Logo" width="100">

  <h1>JVT: A Windows video editor for PC gamers</h1>

  <p><strong>Clip it. Ship it. Back to gaming.</strong></p>

  <p>
    Trim gameplay recordings and turn multiple clips into a highlight reel.
    Discord export presets help you stay under upload limits. It all runs on your PC.
  </p>

  [![Windows installer](https://img.shields.io/badge/Download-Windows_Installer-0078D4?style=for-the-badge&logo=windows&logoColor=white)](https://github.com/Janicxz/JVT/releases/latest/download/JVT-Windows-Setup.exe)
  [![Portable ZIP](https://img.shields.io/badge/Download-Portable_ZIP-354052?style=for-the-badge)](https://github.com/Janicxz/JVT/releases/latest/download/JVT-Windows-Portable.zip)

  [![Latest release](https://img.shields.io/github/v/release/Janicxz/JVT?style=flat-square)](https://github.com/Janicxz/JVT/releases/latest)
  [![Downloads](https://img.shields.io/github/downloads/Janicxz/JVT/total?style=flat-square)](https://github.com/Janicxz/JVT/releases)
  [![Platform](https://img.shields.io/badge/Platform-Windows_x64-blue?style=flat-square)](#system-requirements)
  [![GitHub stars](https://img.shields.io/github/stars/Janicxz/JVT?style=flat-square)](https://github.com/Janicxz/JVT/stargazers)

  [Website](https://janicxz.github.io/JVT/) ·
  [Features](#features) ·
  [Getting Started](#getting-started) ·
  [Releases](https://github.com/Janicxz/JVT/releases) ·
  [Report a Bug](https://github.com/Janicxz/JVT/issues) ·
  [Suomeksi](README.fi.md)

JVT’s original code is open source under **GNU GPL v3 or later**. [License and corresponding source](LICENSING.md) · [Contributing](CONTRIBUTING.md). Third-party components retain their own licenses.

</div>

---

## About JVT

Nobody needs a film degree to share 20 seconds of their friend walking off a cliff. That's why JVT exists.

- **One good moment?** Open the recording, mark the start and end, and export the clip. Compatible cuts can use fast stream copy instead of re-encoding.
- **A whole night of questionable decisions?** Queue clips from different recordings, reorder them, and merge them into one highlight reel.
- **Discord says too big?** Pick the preset for your plan and let JVT check the exported file against the size cap. Discord is optional. Your local files stay local.

<img width="1186" height="733" alt="JVT's video preview and export controls" src="https://github.com/user-attachments/assets/785eccae-fb3a-4bdb-8662-4fffd40b59ec" />

![JVT demo: open a recording, mark a clip, and export it](docs/demo.gif)


## Features

### Get the good part

- Drag and drop local video recordings.
- Mark, trim, split, duplicate and merge clips.
- Create instant 15, 30 or 60-second highlights.
- Export individual clips or entire compilations.
- Lossless stream copying for compatible recordings.
- Thumbnail and audio waveform timelines. For recordings with multiple audio tracks, choose which track to see without changing the export mix.

### From random clips to a fragmovie

- Reorder and combine clips from multiple recordings, then crop or resize the reel.
- Landscape, portrait, square and custom aspect ratios.
- Adjust playback speed and framing.
- Add text overlays, fades and animated zoom and pan.
- Blur, pixelate or cover sensitive information.
- Mix, mute and adjust individual audio tracks.
- Capture source and edited video frames as PNG images.

### Give your GPU something to do

- H.264, H.265/HEVC and AV1 video encoding.
- NVIDIA NVENC, AMD AMF and Intel Quick Sync acceleration,
  when supported by your hardware and FFmpeg installation.
- CPU-based encoding as an alternative.
- Custom resolution, frame rate, bitrate and quality settings.
- Background export queue with progress tracking.
- Import WebM recordings or export them as MP4 or WebM. Batch jobs can also produce GIF and animated WebP.
- Automatic output naming and export history.

### Discord's final boss: file size

The Discord presets target a file size, not a promise from the bitrate slider. You can also export without a cap.

| Preset | Purpose |
| --- | --- |
| Fast / Lossless | Preserve original quality when compatible |
| Discord Free | Export within the configured attachment limit |
| Discord Nitro Basic | Higher attachment size allowance |
| Discord Nitro | Larger, higher-quality videos |
| High Quality | Preserve more visual detail |
| Custom | Configure your own export settings |

JVT checks the actual exported file size and can retry at a lower bitrate if the first export overshoots.

### Where did I save that clip?

- Find recent recordings from OBS, NVIDIA, Steam and other recording tools.
- Browse, search, tag and organize your local media library.
- Automatically detect newly completed recordings.
- Configure watch-folder automation and automatic conversions.
- Save and reopen editing projects.
- Recover unfinished edits through automatic session recovery.
- Generate playback proxies for demanding recordings.

### When clipping isn't enough

- **Simple mode:** A streamlined interface for quick clipping.
- **Advanced mode:** Additional editing and media management tools.
- Unified and separate-window workspace layouts.
- Detachable video preview for multiple monitors.
- Customizable keyboard shortcuts.
- English, Finnish and Japanese. Choose your language before first-time FFmpeg setup.
- Interactive onboarding and offline quick-start instructions.

**No cloud nonsense.** Editing and encoding happen on your PC. Exports are new files; your recordings stay untouched.

## Screenshots

![JVT clip management and export settings](https://github.com/user-attachments/assets/a75c56b1-d3c9-4613-a1d6-4984f8a44a34)

## Getting Started

### Download and installation

Open the [latest release](https://github.com/Janicxz/JVT/releases/latest) and choose a package:

- **Windows installer:** Download [`JVT-Windows-Setup.exe`](https://github.com/Janicxz/JVT/releases/latest/download/JVT-Windows-Setup.exe) and follow the prompts. It installs for your account without administrator rights. Launch JVT from the Start menu.
- **Portable ZIP:** Download [`JVT-Windows-Portable.zip`](https://github.com/Janicxz/JVT/releases/latest/download/JVT-Windows-Portable.zip), extract it into a writable folder, and run `JVTWpf.exe`. No installer is needed.

Both packages include the .NET runtime. Follow the in-app setup to install the required FFmpeg components, then open a recording.

**Upgrade or uninstall:** Close JVT and run the new installer for the same folder, or remove it from **Settings → Apps → Installed apps**. Your clips, projects, settings and downloaded FFmpeg binaries are kept. Installed copies normally export to **Videos → JVT**. For the ZIP, keep its files together and extract upgrades into a new folder. The installer is unsigned and may trigger SmartScreen; download only from the official release and compare the file with its SHA-256 entry in `SHA256SUMS.txt`.

[![Download latest release](https://img.shields.io/badge/Download-Latest_Release-0078D4?style=for-the-badge&logo=github)](https://github.com/Janicxz/JVT/releases/latest)

No compilation or development tools are required.

### System requirements

| Component | Requirement |
| --- | --- |
| Operating system | Windows x64 |
| Architecture | 64-bit |
| .NET runtime | Included in both Windows packages |
| FFmpeg | Available through the built-in setup assistant |
| Graphics card | Optional hardware encoding acceleration |

### Mute or bleep part of a track

In Advanced mode, select a queued clip, open **Audio mixer**, choose a source
track, then select **Timed redactions**. Enter the start and end in seconds
from the trimmed clip's start at normal speed. Choose mute or bleep and apply
the mixer. Redactions stay on the same recorded moment if you trim, split,
duplicate, or change speed. A redacted clip uses accurate encoding, not
stream copy. Check **Preview audio** or **Rendered preview**; ordinary
playback still plays the source audio. This is manual editing, not automatic
detection or a guarantee of anonymity. Listen to the finished export before
sharing it.

### FFmpeg setup

JVT uses FFmpeg for video playback, processing and encoding.

The required native FFmpeg components are not bundled with the
Windows packages. In the setup wizard, select **Install FFmpeg** and
confirm once. JVT downloads and verifies only the components that are missing
or incompatible. If setup is interrupted, retry to install only what is
still needed. When first-launch setup installs the playback libraries,
finish the wizard or skip the optional steps. JVT restarts to load playback
and reopens the recording you launched it with.

Open **Advanced and offline setup** to repair playback or export separately,
inspect an extracted folder, or set up FFmpeg without an internet connection.

Open **Help → FFmpeg setup and repair** to manage or repair
an existing installation.

Manual and offline installation is also supported.
See the [detailed setup guide](https://github.com/Janicxz/JVT/blob/v2.0.1/README.md#ffmpeg-setup)
for the required libraries and folder structure.

## Quick Start

Creating your first clip takes only a few steps:

1. Drag a video into JVT.
2. Find the beginning of the moment you want to keep.
3. Press **I** to mark the start.
4. Press **O** to mark the end.
5. Press **Ctrl + Enter** to export the marked range when
   the clip queue is empty.

To create multiple clips, press **X** after marking each range
to add it to the clip queue.

After a successful quick export, use the latest-export row to copy the files,
open the first output folder, or drag the files into an app that accepts them.
Turn on **Copy exported video to clipboard** near the presets to copy the
published files automatically, including all outputs when the quick export
creates more than one file. It is off by default and does not apply to
background, batch, or unsuccessful exports.

**Need WebM?** Pick **WebM (.webm)** next to the export preset for individual
clips, full recordings, or reels. Batch export can produce WebM alongside
other formats. It uses VP9 and Opus in software and requires FFmpeg with
`libvpx-vp9`, `libopus`, and the WebM muxer. Fast stream copy and size caps
are unavailable for WebM; use MP4 for a size-capped Discord export.

If a reel jumps between whisper-quiet and way too loud, mark its clips for
**Merge** and choose **Normalize reel audio…** next to the export presets.
Analyze, review the estimated levels, then apply the gain if you want it.
The defaults are −16 LUFS and −1 dBTP; silence and very short clips are left
unchanged. Merge expects one audio mix per clip; use **Audio mixer** to mix
separate tracks explicitly. Undo or clear the gain any time before export.

Choose an export preset, arrange your clips and export them
individually or as a combined video.

JVT shows a short notification when a manual export finishes, without opening a results window. If automatic clipboard copying is on, the toast reports whether the copy succeeded. Turn completion notifications off under **Settings → Show export completion notifications**. Finished files stay in export history. JVT uses the Windows notification corner by default. It stays silent and follows Windows notification settings. Turn off **Settings → Use Windows notification corner** to show the toast inside JVT while editing instead. Watch-folder exports do not show completion notices.

### Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| `Space` | Play / Pause |
| `I` | Mark start |
| `O` | Mark end |
| `X` | Add clip to queue |
| `Ctrl + Enter` | Quick export |
| `Alt + H` | Mark highlight |
| `Ctrl + R` | Open newest recording |
| `Ctrl + Z` | Undo |
| `Ctrl + Y` | Redo |

Open **Settings → Keyboard shortcuts** to preview or customize either profile,
then select **Save** to activate it. **JVT** is the default and retains your
existing bindings. **Premiere-style** keeps Space, I/O and Left/Right for
playback, marking and frame stepping. It uses Shift+I/O to jump to the marked
start/end and Ctrl+Shift+Z to redo. One-second seeking, queuing and exporting
still behave like JVT, not Premiere. Each profile keeps its own edits. Choose
**Reset this profile** to restore its factory bindings.

For more information, open the quick-start guide or interactive
tour from the application's **Help** menu.

## Feedback and Support

Found a bug? Have an idea for a feature or an improvement?

- [Report a bug](https://github.com/Janicxz/JVT/issues/new)
- [Request a feature](https://github.com/Janicxz/JVT/issues/new)
- [Browse existing issues](https://github.com/Janicxz/JVT/issues)
- [View release notes](https://github.com/Janicxz/JVT/releases)

When reporting an issue, please include your JVT version,
a description of the problem and steps to reproduce it.

If you find JVT useful, consider giving the repository a star.

---

## For Developers

JVT is built using C# and WPF, with FFmpeg handling media
processing and encoding.

### Under the hood

[![C#](https://img.shields.io/badge/C%23-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://learn.microsoft.com/dotnet/csharp/)
[![.NET](https://img.shields.io/badge/.NET_10-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![WPF](https://img.shields.io/badge/WPF-0078D4?style=for-the-badge)](https://learn.microsoft.com/dotnet/desktop/wpf/)
[![FFmpeg](https://img.shields.io/badge/FFmpeg-007808?style=for-the-badge&logo=ffmpeg&logoColor=white)](https://ffmpeg.org/)

| Technology | Purpose |
| --- | --- |
| C# / .NET 10 | Application logic and runtime |
| WPF / XAML | Windows desktop user interface |
| Flyleaf | Video playback and preview |
| FFmpeg | Media processing and encoding |
| FFprobe | Media analysis and metadata |
| GitHub Actions | Automated builds, tests and packaging |

### Developer resources

| Resource | Description |
| --- | --- |
| [Development Guide](DEVELOPMENT.md) | Building, testing and developing JVT |
| [Source Code](JVTWpf/) | Main desktop application |
| [Tests](tests/) | Automated tests and validation |
| [Packaging](packaging/) | Release packaging resources |
| [Research](research/) | Technical investigations and prototypes |
| [Dependency Catalog](research/DEPENDENCY-CATALOG.md) | Third-party dependencies and notices |
| [GitHub Actions](https://github.com/Janicxz/JVT/actions) | CI/CD workflows |
| [Issues](https://github.com/Janicxz/JVT/issues) | Development roadmap and known issues |

### Contributing

Bug reports, feature suggestions and pull requests are welcome.

For build instructions, development requirements and testing
procedures, see the [Development Guide](DEVELOPMENT.md).

## Third-Party Components

JVT uses several third-party projects:

- [FFmpeg](https://ffmpeg.org/)
- [Flyleaf](https://github.com/SuRGeoNix/Flyleaf)
- [GongSolutions WPF DragDrop](https://github.com/punker76/gong-wpf-dragdrop)

See the [dependency catalog](research/DEPENDENCY-CATALOG.md)
and [third-party license notices](licenses/) for more information.

---

<div align="center">

  <img src="JVTWpf/Assets/JVT.svg" alt="JVT" width="40">

  <p><strong>Less time editing. More time playing.</strong></p>

  <p>Developed by <a href="https://github.com/Janicxz">Janicxz</a></p>

  <a href="https://github.com/Janicxz/JVT/releases/latest">Download</a> ·
  <a href="https://github.com/Janicxz/JVT/issues">Feedback</a> ·
  <a href="https://github.com/Janicxz/JVT">GitHub</a>

</div>

<sub>JVT is an independent project and is not affiliated with or endorsed by Discord Inc. References to Discord and Discord Nitro are for descriptive and compatibility purposes only.</sub>
