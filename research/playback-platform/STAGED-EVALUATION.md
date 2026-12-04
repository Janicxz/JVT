> Historical evaluation. The old comparison projects and flags described below are no longer part of the editor. See [the current developer guide](../../DEVELOPMENT.md).

# Staged player and platform evaluation (#59)

**Production remains .NET Framework 4.7.2, x86, FFME 4.1.** The original solution, packager, layout defaults, session schema, export queue and standalone encoder remain the release path. The adapter owns legacy native command dispatch, clock/state reads, sequence readiness/seek confirmation and open/close/dispose. WPF still hosts the legacy FFME visual. This is intentionally a seam, not a claim that two playback controls are already interchangeable or that the underlying FFmpeg ABI was upgraded.

## Compare project system and runtime independently

From the repository root on Windows, first build and populate the normal legacy test output (see the Windows build workflow). Install the .NET 10 SDK and Windows Desktop Runtime. Then run:

~~~powershell
powershell -NoProfile -File research/playback-platform/Test-Platform.ps1
~~~

The script uses private directories with spaces and a different working directory. It compares an SDK-style x86/.NET Framework build of the same editor source with the existing release build, and independently builds and launches the isolated x64/.NET 10 editor. It expects the x86 DLLs to be rejected by the x64 process. CI uploads measurements only, never the evaluation host or DLLs. If you have an independently verified, complete x64 build of the **matching FFmpeg 4.1 ABI**, pass its directory as **-EvaluationDlls** to measure a positive dependency check. That option is never used with binaries of unknown provenance. PE architecture and versioned filenames are necessary conditions only; FFME must also load the native bindings successfully.

For interactive evaluation, build with **-p:EvaluateX64=true**, install the matching libraries in **ffmpeg/playback-x64-evaluation** beside the output, and start **JVTWpf.exe --evaluate-playback**. The host rejects accidental normal launches, writes its own **evaluation-settings** and **evaluation-videos** next to itself, and disables the production Explorer registration. Keep the two installs in different folders. Open a copy of a saved session from production; never choose the original as the evaluation save destination. Roll back by closing the experimental host and reopening the unchanged portable package. The standalone **ffmpeg/encoder** directory is separate in both installs.

## Editor gates, not just package build gates

| Gate | Automation / evidence | Before promotion |
| --- | --- | --- |
| Native compatibility, moved install, startup and size | Legacy Windows smoke loads matched x86 DLLs and tests the moved ZIP. Evaluation script tests both project builds, x64 Windows host startup, and rejection of the x86 PE files. The reported managed size excludes the .NET runtime and separate tools. | Verify a matched x64 native distribution, positive startup on a clean Windows install, exact contents/license obligations and comparable cold/warm startup measurements. |
| Source seek, paused step, sequence and lifetime | Legacy Windows WPF integration checks exercise the production adapter in both layouts and assert source/sequence clocks on fixtures. Existing support for editing, state and exports is an independent check. | Replay OBS/ShadowPlay captures in both candidates; compare displayed frames against independently decoded frames, in both step directions, at a scene cut, keyframe and VFR boundary. Seek clocks alone do not prove frame accuracy. |
| Candidate backend, tracks and decoded image | The independent LibVLC probe verifies two selectable tracks, AV1, reopen and seek/step clocks. Pass optional golden seek and forward-step PNGs to compare real snapshot pixels, not just the clocks; **false** is a gate failure, not a fallback. | Test audible track choice on a physical system, stepped frames both directions (the current LibVLCSharp candidate lacks an equivalent backward-step API), visual overlays and mouse/keyboard interaction. |
| Persistence and portability | The production suite continues to exercise settings, independent encoder output, sessions, the queue, and both layouts. The evaluation build keeps paths and shell registration isolated. | Perform clean install, upgrade, session round-trip, physical capture tests, and rollback from both layouts with matching x64 libraries. The x64 startup preflight is not a migration or release acceptance. |

Record the application build, Windows version, machine architecture, native package checksum, media codec/container/FPS, commands, observed frame IDs and timing for each comparison. Test normal H.264/AAC MP4, multitrack MKV, a VFR capture, AV1 and HEVC before comparing package size or choosing a portable native payload. Keep the optional backend probe and its [licensing caveats](../PLAYBACK-BACKEND.md) separate from the SDK and ABI evaluation.
