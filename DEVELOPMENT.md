# Developing JVT

The editor is a C#/XAML WPF app targeting .NET 10 on Windows x64. Flyleaf 3.11.3 handles in-process preview with matching FFmpeg 9 shared libraries; the standalone FFmpeg/FFprobe tools handle encoding and probing. GongSolutions WPF DragDrop is used for the clip list. The separate `JVTCap` capture experiment in the solution keeps its original target.

## Build the editor

On Windows with the .NET 10 SDK and desktop tooling:

```powershell
dotnet publish JVTWpf/JVTWpf.csproj -c Release -r win-x64 --self-contained true -o package
```

Set up the two sets of FFmpeg files beside the executable as in the [user guide](README.md#ffmpeg-setup). Launch `JVTWpf.exe` directly; no evaluation flags are needed. The workflow adds the portable marker, user guides, and component notices before packaging.

## Check a change

- Start the app from a different working directory to catch install-path regressions. Use `JVTWpf.exe --check-ffmpeg` for a non-interactive check of native playback loading and encoder-path resolution: exit code `0` means both passed; `2` means FFmpeg setup failed.
- Open a small local MP4, seek, mark two clips, and export them in software mode. Verify the individual clips and merged output open and have audio.
- Check that a missing or wrong-architecture FFmpeg library produces setup help. Restore the matching x64 FFmpeg 9 set and repeat preview and export.

Windows CI also exercises capped and unlimited exports, exact byte limits, retries, preservation of an existing output, and copying the selected output path.

## Research prototypes

- [Hybrid H.264 trimming study](research/HYBRID-RENDER.md): fixture-only investigation; not part of the app.
- [Playback backend and WPF modernization study](research/PLAYBACK-BACKEND.md): historical prototype and migration notes.

## Playback proxy qualification

The Windows suite uses generated fixed- and variable-frame-rate clips, compares packet timestamps via FFprobe, validates two decoded seeks, then opens the actual proxy and original in Flyleaf. This is not a performance result for real recordings. To qualify performance on a physical Windows system, use copies of a long 4K OBS capture and a 4K ShadowPlay capture. Record the original codec, pixel size, nominal FPS, video timing (constant or variable), audio layout and storage medium. Generate the 360p/540p/720p H.264 proxies on the same drive, noting generation time, output size and any rejection. With playback paused, repeat the same ten short and long seeks in each Original and Proxy mode, under comparable cold and warm cache conditions; record median and slowest seek to the correct displayed frame and compare resulting in/out timestamps. Verify separately that exporting those marks still reads the original. Do not compare positions alone or infer a speedup from proxy size.

## Windows installer and release packaging

The portable ZIP and the optional per-user installer use the same validated, self-contained Windows x64 publish output. An installer release also needs a pinned NSIS toolchain. See [the installer build instructions](packaging/installer/README.md).

1. Set `packaging/installer/VERSION` to the intended stable release version before merging release changes.
2. Use the exact master push run of **JVT Windows build and smoke tests**. Both the Windows application test and the `installer` job must pass. Use only its `JVT-Windows-Portable` and `JVT-Windows-Installer` artifacts.
3. On `release/publish-vX.Y.Z`, call the reusable `publish-verified-windows.yml` workflow with that commit, workflow run, both artifact IDs and SHA-256 digests, and the release notes. The workflow verifies the package identities and checksums, publishes both artifacts in one stable release, and adds a shared `SHA256SUMS.txt`.

The portable ZIP remains the in-app updater's package. The unsigned installer creates a separate per-user copy and does not bundle native FFmpeg. Use isolated Windows profiles or CI to test install, upgrade, and uninstall.
