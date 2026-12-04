> Historical backend comparison. See [the current developer guide](../DEVELOPMENT.md) for the promoted editor.

# Playback backend and WPF modernization (issue #22)

**Decision:** Keep the working x86 FFME 4.1 playback package for production today. Plan an x64 .NET 10 WPF migration behind a playback adapter, not a rewrite. Keep the standalone FFmpeg encoder separate: moving preview need not change export commands, queue snapshots, or size verification.

## What can be upgraded?

JVT uses FFME.Windows 4.1.310, FFmpeg.AutoGen 4.1.0.5, and the matched 32-bit FFmpeg 4.1 shared library set. The platform architecture, managed binding and native ABI must agree. The current startup test rejects an incompatible codec DLL name and accepts the matched set. A newer standalone 64-bit `ffmpeg.exe` can continue to run as a separate process.

| Candidate | Framework and packaging | Editor fit |
| --- | --- | --- |
| Current FFME 4.1 | .NET Framework 4.7.2, existing x86 ABI and portable setup | The reference for keyboard workflow: paused seek, forward/back frame step, separate source and sequence preview; current Windows suite verifies it. |
| [FFME 4.4.350](https://www.nuget.org/packages/FFME.Windows/4.4.350) | Has a .NET Framework target. Would require matching 4.4 native libraries and bindings even though some DLL major names overlap. | Smaller transition than replacing the control, but still an older FFmpeg generation and not a copy-and-paste upgrade. Not exercised by this probe. |
| [FFME 7.0.361 beta](https://www.nuget.org/packages/FFME.Windows/7.0.361-beta.1) | Targets .NET Framework 4.8 or .NET 8+, requires matching FFmpeg 7.0 shared binaries. Prerelease, not a path to arbitrary FFmpeg 9 DLLs. | A closer API match for stepping. Upstream changed the `Source` property after 4.1.310; use explicit async open/close rather than swapping references under the old view. Not exercised here. |
| [LibVLCSharp WPF](https://docs.videolan.me/libvlcsharp/docs/getting_started.html) + [LibVLC Windows 3.0.24](https://www.nuget.org/packages/VideoLAN.LibVLC.Windows/3.0.24) | The isolated probe runs on [supported .NET 10 LTS](https://learn.microsoft.com/dotnet/core/releases-and-support) with a private x64 LibVLC DLL/plugin directory. Production packaging would need its own redistribution review. | Candidate for modern source playback and track selection. HWND airspace and lack of an equivalent backward-step API are material risks to the current editing experience. |

The candidate uses separate native deployment rather than copying VLC or newer FFmpeg DLLs into the old playback folder. Review [VideoLAN's licensing](https://www.videolan.org/legal.html) and the actual plugin set before redistributing it; this workflow installs packages for testing and uploads metrics, not candidate binaries. The currently checked-in portable package stays unchanged.

## Reproducible Windows measurements

CI builds the standalone WPF probe in `research/playback-backend`. It opens a generated two-AAC-track H.264 MP4, switches to the other track, pauses and seeks within a defined clock tolerance, probes forward-step clock behavior, and switches to a generated AV1 source. It reports native startup, open and seek milliseconds and the installed x64 player/plugin bytes. Run it from a different working directory with correctly quoted absolute paths:

~~~text
dotnet build research/playback-backend/PlaybackProbe.csproj -c Release
dotnet PATH-TO/PlaybackProbe.dll "two tracks.mp4" "modern clip.mkv"
~~~

Measurements are for one Windows CI VM with software decoding and dummy audio output. Position readings are not proof of the displayed frame, audio selection is not proof of audible output, and the packaged legacy app's startup timer covers different initialization steps. Do not compare those timings as an apples-to-apples benchmark. See the workflow JSON and baseline startup log for current observations.

## Implementation status (#59)

The [staged evaluation](playback-platform/STAGED-EVALUATION.md) adds the production FFME playback adapter and keeps the original build/release path. The opt-in SDK project compares x86/.NET Framework with x64/.NET 10 without switching backends. Physical Windows, real-capture frame parity and positive matching x64 playback remain explicit promotion gates.

## Incremental migration plan

1. Keep sessions, clip history, and the encoder/size-verification queue on their existing interfaces. Consolidate playback commands into a small asynchronous adapter with sequence cancellation, UI dispatch, explicit readiness and seek-completion semantics. The probe demonstrates that seam with `IPlaybackProbe`; production view state is untouched.
2. First implement the adapter around existing FFME, then A/B modern candidates against the same fixtures and real OBS/ShadowPlay captures. Require decoded-frame accuracy both directions, synchronized seek/trim, track selection, overlay hosting, close/reopen, and startup from a moved portable folder. Verify on physical Windows as well as CI.
3. Convert to SDK-style WPF and x64 .NET 10 separately from switching the playback default. Keep the current portable playback path until a replacement meets the clipping workflow and its runtime distribution is understood. Do not silently fall back to the wrong native DLL set.
