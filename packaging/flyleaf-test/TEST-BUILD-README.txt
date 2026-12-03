JVT Flyleaf x64 evaluation | PR #109
===================================
Windows x64 only. Self-contained .NET 10; no separate .NET install.
This is not a JVT production release. Keep it in a new writable folder.

1. Extract the entire ZIP into a new folder, not into your existing JVT.
2. Run Setup-Flyleaf.cmd once. It downloads the pinned Flyleaf 3.11.3
   archive from GitHub, checks its SHA-256, and copies only seven matching
   FFmpeg 9 playback DLLs into ffmpeg\playback-flyleaf-x64.
3. Run Start-JVT-Flyleaf.cmd. Accept or close the encoder setup window if
   shown. Use File > Open recording or drop a video into the editor.

Playback does not need the standalone encoder. To test rendered preview,
exports, indexing, or analysis, copy the existing ffmpeg.exe and
ffprobe.exe from the encoder directory of your regular JVT installation
into this build's ffmpeg\encoder folder. Keep them separate from the
playback DLLs. Never copy the legacy x86 playback DLLs into this build.

Manual setup if Windows tar fails:
Download Flyleaf_v3.11.3.7z from
https://github.com/SuRGeoNix/Flyleaf/releases/tag/v3.11.3
Check its SHA-256:
1280cb89c6c5bc6d7d776152274167651c92a0b83fc1507e7106c6cdee3b1d18
Extract only FFmpeg's avcodec-63.dll, avdevice-63.dll, avfilter-12.dll,
avformat-63.dll, avutil-61.dll, swresample-7.dll and swscale-10.dll files
into this build's ffmpeg\playback-flyleaf-x64 folder. Do not copy or run
the upstream Flyleaf application or any plugins.

Evaluation settings and output are kept in evaluation-settings and
evaluation-videos in this folder. No production settings are required.
Delete this evaluation folder to remove it; your normal JVT stays put.
Use copies of sessions when experimenting.

Application source: https://github.com/Janicxz/JVT/pull/109
FlyleafLib 3.11.3 source and LGPL license:
https://github.com/SuRGeoNix/Flyleaf/tree/v3.11.3
The managed player and runtime libraries are separate, replaceable
DLLs. See licenses and JVTWpf.deps.json for included dependencies.
JVT-FLYLEAF-TEST.txt identifies the exact application source commit.
