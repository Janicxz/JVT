# Flyleaf preview on the isolated x64 host

This is an experimental .NET 10/x64 build of the existing JVT editor, not a change to the portable release. Source, sequence, and rendered previews select Flyleaf through the playback adapter only when explicitly built with both properties below. The default x86 editor and its FFME 4.1 DLLs still use their original release path. The earlier x64 FFME comparison remains available without the Flyleaf property.

On Windows with the .NET 10 SDK and Windows Desktop Runtime:

```powershell
dotnet build research/playback-platform/JVTWpf.PlatformEvaluation.csproj -c Release -o "evaluation-flyleaf" -p:EvaluateX64=true -p:EvaluateFlyleaf=true
```

Copy the seven versioned x64 FFmpeg DLLs from the `FFmpeg` folder of [the upstream Flyleaf 3.11.3 release](https://github.com/SuRGeoNix/Flyleaf/releases/tag/v3.11.3) into `evaluation-flyleaf/ffmpeg/playback-flyleaf-x64`. The archive SHA-256 is `1280cb89c6c5bc6d7d776152274167651c92a0b83fc1507e7106c6cdee3b1d18`. Do not copy the upstream application, plugins, or FFME 4.1 libraries. JVT loads the matched FFmpeg 9 playback set for Flyleaf and keeps `ffmpeg.exe` and `ffprobe.exe` separate under `ffmpeg/encoder`. Start `JVTWpf.exe --evaluate-playback "C:\Recordings\clip.mp4"`. Evaluation settings and export folders are isolated from production.

Use `Test-Flyleaf.ps1` after populating the normal legacy smoke DLL and encoder folders. It checks the actual x64 host, missing and wrong-architecture DLL behavior, and editor playback on a generated recording with distinct decoded frames. It uses software decoding and WARP, with audio output disabled in CI, not as the normal app default. Logs, the decoded frame, and the optional visible screenshot are uploaded separately, not packaged as a portable release.

Still required before promotion: real OBS/ShadowPlay H.264 and HEVC/AV1 recordings, variable-frame-rate decoded parity, audio output and track behavior on actual hardware, 4K/GPU performance, video overlay z-order, undocking/redocking on two physical monitors, clean install and session round-trip. Flyleaf uses a native video window, so do not assume WPF visual overlays behave like FFME. Its native detach moves the video; use the main editor controls to operate it while detached.

[Flyleaf](https://github.com/SuRGeoNix/Flyleaf) is LGPL-3.0-or-later. The test only downloads a checksum-pinned dependency, does not redistribute its binaries, and does not change shipping packages. Review the exact shared DLL source and license obligations before any release decision.
